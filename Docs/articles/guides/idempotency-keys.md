<div class="article">

# Making Requests Safe to Repeat

This guide covers idempotency keys, which make write requests safe to repeat, and how a client app retries an operation so that the service recognizes its requests as repeats.

### How it works

A connection can drop after the service has saved a change but before its response reaches the client. The client can't tell whether the change was made, and sending the request again could make it twice. With idempotency keys, the request that arrives again gets the first one's response, and the endpoint doesn't run again.

By default, a toolkit client sends an `Idempotency-Key` header with a new random key on every `POST`, `PUT`, `PATCH` and `DELETE` to the host of its base address:

```http
POST /notes HTTP/1.1
Content-Type: application/json; charset=utf-8
Idempotency-Key: "8e0f6f3c-6b55-4b0e-9a3e-2f7d0c1b9a47"

{"text":"Call the plumber"}
```

The endpoint runs for the first request with a key, and the service remembers its response for an hour, for the user who made it (the request's *requester*, see [Who a request is made for](#who-a-request-is-made-for)). A later request with the same requester and key is a *repeat*: it gets the remembered response. A repeat that arrives while the first request is still running waits for its response. Requests without the header reach the endpoint exactly as they would without idempotency keys.

When the first request with a key starts, the service stores a *claim* on the key. When the request finishes, the service replaces the claim with its response, or removes the claim if the response is not one it remembers (see [What Is Remembered](#what-is-remembered)).

The header is the one of the IETF draft [The Idempotency-Key HTTP Header Field](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/), with three differences (see [Differences From the Draft](#differences-from-the-draft)).

## Turning It On

Register idempotency keys with the session token type of your session handling, and place their middleware after CORS, authentication and rate limiting:

```csharp
builder.Services.AddIdempotencyKeys<SessionToken>();

var app = builder.Build();

app.UseApiResponseHandling();
app.UseAllowedOrigins();
app.UseRateLimiter();
app.UseIdempotencyKeys();
```

An app that calls <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddIdempotencyKeys*> but not <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseIdempotencyKeys*> fails to start.

The middleware answers repeats itself, without passing them on. Middleware placed before it sees every request; middleware placed after it sees only the requests that it passes on. So place CORS before it, or repeats get no CORS headers.

If the app calls `UseRouting()`, call `UseIdempotencyKeys()` after it: the middleware needs the request's endpoint to tell whether the request is left out (see [What Is Left Out](#what-is-left-out)). Placed before routing, it finds no endpoint, passes every request on without protection and logs a warning once.

Response compression (`UseResponseCompression()`) can come before or after the middleware:

| Order | What is remembered | What a repeat gets |
| --- | --- | --- |
| `UseResponseCompression()` before `UseIdempotencyKeys()` | The response as the endpoint wrote it | The response compressed for the repeat's own `Accept-Encoding`, as any response is |
| `UseResponseCompression()` after `UseIdempotencyKeys()` | The compressed response | The body in the first request's encoding, even if the repeat's `Accept-Encoding` doesn't include it |

A service whose browser clients are on another origin needs its CORS policy to allow the header (see [CORS](#cors)).

#### Who a request is made for

A key belongs to the requester: by default, the user ID of the request's session (as <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.OptionalUserIdPrecondition> reads it). A request without a session, such as a sign-in, has no protection: it reaches the endpoint every time.

<xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.RequesterResolver> gets the requester from the request instead, such as for callers that sign their requests in a way of their own:

```csharp
builder.Services.AddIdempotencyKeys<SessionToken>(options => {
    options.RequesterResolver = context => {
        string client = context.Request.Headers["Api-Client"].ToString();
        return ValueTask.FromResult<string?>(client.Length > 0 ? "client:" + client : null); // null: no protection.
    };
});
```

If the function returns `null` or an empty string, or throws, the request reaches the endpoint without protection. The exception isn't sent to the client. An <xref:Singulink.Net.Http.Api.ApiException> isn't logged, because the endpoint is expected to hit the same error and report it in its response, such as a session whose origin is blocked. Any other exception is logged and counted as a store failure is (see [When the store fails](#when-the-store-fails)).

#### Turning keys off in a client

To stop a client from sending keys, override <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys> to return `false`. Child clients (clients created with this one as their parent, see [Child Clients](api-clients.md#child-clients)) use their parent's value unless they override it too:

```csharp
public sealed class NotesApiClient : ApiClientBase
{
    protected override bool SendsIdempotencyKeys => false;

    // ...
}
```

## Running an Operation Again From the Client

To retry an operation so that the service recognizes its requests as repeats, run each attempt, such as each press of a **Retry** button, through the same <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys> instance. Each call of <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys.RunAsync*> is a *run*:

```csharp
var keys = new IdempotencyKeys();

while (true)
{
    try
    {
        return await keys.RunAsync(() => client.Notes.AddAsync(note));
    }
    catch (Exception ex) when (ApiFailures.IsTransient(ex) && await AskToRetryAsync(ex))
    {
        // The next attempt's requests get the keys of this one's.
    }
}
```

Calling the same client method again outside `RunAsync` sends a new key, so the request reaches the endpoint again. A client whose <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys> is `false` sends no keys inside `RunAsync` either.

Write requests are matched across runs by method, URL and order. In every run, the first `POST /notes` gets the same key, the second `POST /notes` another key of its own, and so on:

```csharp
await keys.RunAsync(async () => {
    await client.Notes.AddAsync(note);         // POST /notes: key A, in every run.
    await client.Notes.AddAsync(otherNote);    // POST /notes: key B, in every run.
    await client.Folders.UpdateAsync(folder);  // PUT /folders/7: key C, in every run.
});
```

Requests with the same method and URL that the operation sends at the same time can swap keys between runs. With the same body, they get each other's responses, which is harmless. With different bodies, a request fails with `422` (`idempotency-key-mismatch`), or reaches the endpoint again and can make its change twice. So send such requests one after another.

A request that the operation sends a second time within one run gets a new key, since it is the next request with its method and URL. So put the retry loop outside `RunAsync`, with each attempt one call of it, as in the loop above. A `RunAsync` call inside a run of the same instance doesn't start a new run: it continues the current one, so the attempt's requests count as further requests of that run and get new keys:

```csharp
// Wrong: each attempt continues the outer run, so its requests get new keys.
await keys.RunAsync(async () => {
    while (true)
    {
        try
        {
            await keys.RunAsync(() => client.Notes.AddAsync(note));
            return;
        }
        catch (Exception ex) when (ApiFailures.IsTransient(ex) && await AskToRetryAsync(ex))
        {
        }
    }
});
```

A `RunAsync` call of another <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys> instance inside a run starts a run of that instance, whose requests get that instance's keys.

Two kinds of request don't get a key from the run: a request that already has an `Idempotency-Key` header keeps its own, and the requests of uploads get none, since they are safe to repeat by the upload's ID.

<xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*> is `true` for a `409` with `idempotency-key-in-progress`: the first request was still running, and running the operation again gets its response once it has one.

## What Is Remembered

Responses that depend only on the request are remembered. Responses that depend on the moment, such as an expired session, a rate limit or a server error, are not, so a repeat isn't stuck with them:

| First request's response | Remembered |
| --- | --- |
| `2xx` and `3xx` | Yes. |
| `4xx` | Yes, except the ones below. |
| `401`, `403`, `407`, `408`, `412`, `421`, `425`, `428`, `429` and `431` | No: the endpoint runs again for the repeat. |
| `5xx`, and an exception that the app's exception handling leaves unhandled | No: the endpoint runs again for the repeat. |
| The response of a sign-in or a sign-out (see [Session-Change Header](../concepts/client-sessions.md#session-change-header)) | No: the endpoint runs again for the repeat. |

A response is also not remembered when:

- the client disconnects before the endpoint finishes, and the endpoint then fails;
- the response is shorter than its `Content-Length`.

The endpoint then runs again for the repeat.

A repeat that gets the remembered response gets its status, its body, and these headers:

- `Content-Type`
- `Content-Encoding`: the encoding of the body as remembered
- `Content-Language`
- `Content-Disposition`
- `Location`
- `ETag`
- `Last-Modified`

It gets no `Set-Cookie` of the first request: its own session is handled as any request's.

#### Endpoints and cancellation

If the connection drops, the request's cancellation token (`HttpContext.RequestAborted`) is cancelled. What the endpoint does then decides what the repeat gets:

```csharp
app.MapPost("/notes", async (Note note, AppDbContext db, CancellationToken cancellationToken) => {
    // Before the change: let the cancellation throw. The request fails, its response
    // isn't remembered, and the endpoint runs again for the repeat.
    await CheckQuotaAsync(db, cancellationToken);

    // From the change on: don't pass the token. The endpoint finishes its work and its
    // response even if the client is gone, so the response is remembered for the repeat.
    db.Notes.Add(note);
    await db.SaveChangesAsync(CancellationToken.None);

    return Results.Created($"/notes/{note.Id}", note.Id);
});
```

> [!WARNING]
> Don't return a response early when the endpoint sees the cancellation. That response is remembered, and the repeat gets it instead of reaching the endpoint, so a change that wasn't made yet is never made.

#### Responses larger than the limit

The first request with a response body larger than <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxResponseSize> (64 KiB by default) gets its response as usual. Its repeats fail with `409` (`idempotency-key-response-too-large`) and don't reach the endpoint, since that could make the change twice.

## Repeats and Mismatches

What a request with a key gets depends on what the service holds for its requester and key:

| The service holds | The request |
| --- | --- |
| Nothing, or a response that expired | Reaches the endpoint. |
| The response of the same request | Gets that response. |
| The claim of the same request, which is still running | Waits for the first request's response (see below). |
| A response that was too large to remember | Fails with `409` (`idempotency-key-response-too-large`). |
| The claim or response of another request: another method, path, query or body | Fails with `422` (`idempotency-key-mismatch`). |

A repeat that waits checks every 100 milliseconds. It gets the response once there is one, and reaches the endpoint if the first request fails or ends with a response that isn't remembered. After <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.WaitTimeout> (a minute by default), it fails with `409` (`idempotency-key-in-progress`) and a `Retry-After` of one second.

A proxy whose timeout is shorter than the wait ends the wait first, with an error of its own.

A request whose header holds more than one key, an empty key, or a key of more than 255 characters or with characters other than printable ASCII, fails with `400` (`idempotency-key-invalid`).

## Options

<xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions> has these settings:

| Option | Default | Purpose |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.Lifetime> | 1 hour | How long a response is remembered, and a claim kept while the endpoint runs. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.WaitTimeout> | 1 minute | How long a repeat waits for the first request while its endpoint runs. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxResponseSize> | 64 KiB | Largest response body that is remembered. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.RequesterResolver> | `null` | Who a request is made for, instead of the session's user. |

```csharp
builder.Services.AddIdempotencyKeys<SessionToken>(options => {
    options.Lifetime = TimeSpan.FromHours(6);
    options.MaxResponseSize = 256 * 1024;
});
```

## What Is Left Out

These requests reach the endpoint as they would without idempotency keys, whatever header they have:

| Request | Why |
| --- | --- |
| A `GET`, `HEAD` or other request that isn't a `POST`, `PUT`, `PATCH` or `DELETE` | It doesn't change anything. |
| A request to an endpoint of [chunked uploads](uploads.md) | Each request of an upload is safe to repeat by the upload's ID. |
| A request to an endpoint that answers with a stream of records (see [Streaming Responses](streaming-responses.md)) | A stream is not a response that can be given again. |
| A request without a requester (see [Who a request is made for](#who-a-request-is-made-for)) | Its response would be given to whoever sends the key. |
| A request to an endpoint that is left out | See below. |

An endpoint or a group is left out with <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyEndpointConventionBuilderExtensions.DisableIdempotencyKeys*>, or with <xref:Singulink.Net.Http.Api.Service.DisableIdempotencyKeysAttribute> on its handler:

```csharp
app.MapPost("/notes/search", SearchNotes).DisableIdempotencyKeys();

app.MapPost("/notes/preview", [DisableIdempotencyKeys] (NoteDraft draft) => Preview(draft));
```

> [!IMPORTANT]
> An endpoint that streams its response by writing to the response body itself, such as one that sends events for as long as the client listens, must be left out. With a key, its writes don't fail once the client is gone, and a repeat can get only the part of the stream that was written, or a `409` if that part was larger than the limit.

Leaving out an endpoint that takes large bodies or gives large responses saves the cost of a request with a key (see [Store and Costs](#store-and-costs)).

## Store and Costs

Claims and responses are kept in the short-lived store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.IdempotencyKeys>. With the default memory store, that key has its own memory store of 64 MiB. When it is full, it removes its oldest entries rather than refusing new ones (see [When a memory store is full](short-lived-store.md#when-a-memory-store-is-full)). A repeat whose response was removed reaches the endpoint again, as it does once the response has expired. A remembered response takes about 3 bytes of the store for each byte of its body.

A request with a key costs:

- one extra read of its body, which ASP.NET Core buffers in memory up to 30 KB and in a temporary file beyond that;
- a SHA-256 hash of its method, path, query and body;
- a copy of its response body in memory, up to <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxResponseSize>, while the endpoint writes it;
- two store operations.

A request without the header costs only a check of its method and headers.

#### When the store fails

A request reaches the endpoint without protection when the service can't store its claim on the key, such as when the store can't be reached. The memory store of idempotency keys removes its oldest entries when it is full, so it refuses a claim only if the app sets it to refuse writes (see [When a memory store is full](short-lived-store.md#when-a-memory-store-is-full)).

A request whose response can't be stored, such as a response larger than the whole memory store, releases its claim, so the endpoint runs again for its repeats. A claim and a response that can't be stored are both logged as a warning, at most once a minute, and counted in the `httpapi.idempotency.unprotected` metric (see [Health Checks and Metrics](diagnostics.md#metrics)).

## Several Servers

With a short-lived store that the servers share (see [Running Multiple Servers](multiple-servers.md#short-lived-store)), a repeat gets the first request's response whichever server it reaches. With the default memory store, each server remembers its own responses, so the endpoint runs again for a repeat that reaches a different server from the first request.

A server that stops while a request's endpoint runs on it leaves the claim in a shared store until the claim expires (see <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.Lifetime>). Until then, the repeats fail with `409` (`idempotency-key-in-progress`) after their wait.

## CORS

Browsers send a custom header such as `Idempotency-Key` to another origin only if the CORS preflight allows it. <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> allows every request header. An app with a CORS policy of its own must add `Idempotency-Key` to the policy's allowed headers. Otherwise browsers block the write requests that pages on other origins send to it.

## Differences From the Draft

The toolkit differs from the IETF draft [The Idempotency-Key HTTP Header Field](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/) in three ways:

| The draft | The toolkit |
| --- | --- |
| A repeat that arrives while the first request is still running gets a `409` at once. | The repeat waits for the first request's response, and gets the `409` only if it waits longer than <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.WaitTimeout> (a minute by default; see [Repeats and Mismatches](#repeats-and-mismatches)). |
| The key is a structured field string, in double quotes. | A key without quotes is read as the same key. |
| A key is unique on its own. | A key belongs to the requester who sent it: the same key from two requesters is two keys. |

## Further Reading

These articles cover the related topics in more depth:

- [Reporting and Catching Errors](exception-handling.md) - How the client reports the errors of a request, and which are transient.
- [Keeping State Between Requests](short-lived-store.md) - The short-lived store and the sizes of its memory stores.
- [Running Multiple Servers](multiple-servers.md) - Sharing the store between servers.
- [Error Codes](../concepts/error-codes.md#idempotency-key-codes) - The error codes of idempotency keys.

</div>
