<div class="article">

# Making Requests Safe to Repeat

This guide covers idempotency keys: how a service gives a write request that arrives again the answer of the first one instead of running it twice, and how a client app runs an operation again so that its requests are recognized.

### How it works

A connection can drop after the service has saved a change but before its answer reaches the client. The client can't tell whether the change was made, and sending the request again could make it twice. With idempotency keys, the request that arrives again gets the first one's answer, and the endpoint doesn't run again.

By default, a toolkit client sends an `Idempotency-Key` header with a new random key on every `POST`, `PUT`, `PATCH` and `DELETE` to the host of its base address:

```http
POST /notes?if-userId=42 HTTP/1.1
Content-Type: application/json; charset=utf-8
Idempotency-Key: "8e0f6f3c-6b55-4b0e-9a3e-2f7d0c1b9a47"

{"text":"Call the plumber"}
```

The service runs the first request with a key and remembers its answer for an hour, for the user who made it. A request with the same user and key after it gets that answer. One that arrives while the first is still running waits for its answer.

The header is the one of the IETF draft [The Idempotency-Key HTTP Header Field](https://datatracker.ietf.org/doc/draft-ietf-httpapi-idempotency-key-header/). The toolkit differs from it in three ways:

| The draft | The toolkit |
| --- | --- |
| A request whose first request is still running gets a `409` at once. | The request waits for the first one's answer, and gets the `409` only if it waits longer than a minute (see [Copies and Mismatches](#copies-and-mismatches)). |
| The key is a structured field string, in double quotes. | A key without quotes is read as the same key. |
| A key is unique on its own. | A key belongs to the user who sent it: the same key from two users is two keys. |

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

The middleware answers requests that arrive again itself, so whatever runs before it applies to every request and whatever runs after it only to the requests that run. A request that arrives again gets the CORS headers only when CORS comes first. The app fails to start if <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseIdempotencyKeys*> isn't called.

The middleware reads the request's endpoint to tell whether it is left out (see [What Is Left Out](#what-is-left-out)), so it goes after `UseRouting()` in an app that calls it. Before it, the middleware finds no endpoint, runs every request without protection, and logs a warning once.

Response compression (`UseResponseCompression()`) can come before or after the middleware. Before it, an answer is remembered as the endpoint wrote it, and an answer given again is compressed for the request that gets it as any answer is. After it, an answer is remembered compressed, and a request that gets it again gets the first request's encoding, whatever encodings it accepts.

Requests without the header run exactly as they would without idempotency keys.

The toolkit's clients send keys by default. A client sends none once its <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys> is `false`, and its child clients send none either unless they say otherwise:

```csharp
public sealed class NotesApiClient : ApiClientBase
{
    protected override bool SendsIdempotencyKeys => false;

    // ...
}
```

A service whose browser clients are on another origin needs its CORS policy to allow the header (see [CORS](#cors)).

#### Who a request is made for

A key belongs to the requester: by default, the user of the request's session, read with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.OptionalUserIdPrecondition>. A request without a session, such as a sign-in, has no protection and runs every time.

<xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.RequesterResolver> gets the requester from the request instead, such as for callers that sign their requests in a way of their own:

```csharp
builder.Services.AddIdempotencyKeys<SessionToken>(options => {
    options.RequesterResolver = context => ValueTask.FromResult<string?>(context.Request.Headers["Api-Client"].ToString() is { Length: > 0 } client
        ? "client:" + client
        : null); // No protection.
});
```

A request for which the function returns `null` or an empty string has no protection. One for which it throws runs without protection too: an <xref:Singulink.Net.Http.Api.ApiException> is left for the endpoint to report as its own error, and any other exception is logged as when the store fails (see [When the store fails](#when-the-store-fails)).

## Running an Operation Again From the Client

A request that the client sends again on its own, outside an operation, gets a new key and runs again. A client that doesn't send keys sends none within an operation either, which then runs as it would without <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys>. An app that offers to run an operation again, such as with a **Retry** button, runs each attempt through the same <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys>:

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

In each run, the first write request with a method and URL gets the key that the first such request of the earlier runs got, the second the second's, and so on:

```csharp
await keys.RunAsync(async () => {
    await client.Notes.AddAsync(note);         // POST /notes: key A, in every run.
    await client.Notes.AddAsync(otherNote);    // POST /notes: key B, in every run.
    await client.Folders.UpdateAsync(folder);  // PUT /folders/7: key C, in every run.
});
```

A request that the operation sends again within a run gets a new key, since it is the next request with its method and URL. A request that has the header already keeps it, and the requests of uploads have none: they are safe to repeat by the upload's ID.

An operation that runs directly within a run through the same <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys> is part of that run, and its requests are counted with the run's. One that runs through another instance gets that instance's keys. Only a run started directly within a run of the same instance continues it: one started within a run of another instance, which itself runs within a run of the first, starts a run of its own.

A retry loop therefore goes outside the instance's run, with each attempt one call of <xref:Singulink.Net.Http.Api.Client.IdempotencyKeys.RunAsync*>: within a run of the same instance, `RunAsync` continues that run, and the requests of the attempt get new keys.

<xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*> is `true` for a `409` with `idempotency-key-in-progress`: the first request was still running, and running the operation again gets its answer once it has one.

## What Is Remembered

An answer about the request is remembered, and an answer about the caller's or the server's situation at the time is not, so that a request sent again isn't stuck with it:

| First request's answer | Remembered |
| --- | --- |
| `2xx` and `3xx` | Yes. |
| `4xx` | Yes, except the ones below. |
| `401`, `403`, `407`, `408`, `412`, `421`, `425`, `428`, `429` and `431` | No: the request runs again. |
| `5xx`, and an exception that the app's exception handling leaves unhandled | No: the request runs again. |
| The answer of a sign-in or a sign-out (see [Session-Change Header](../concepts/client-sessions.md#session-change-header)) | No: the request runs again. |

A request that gets the remembered answer gets its status, its body, and its `Content-Type`, `Content-Encoding` (the encoding of the body as remembered), `Content-Language`, `Content-Disposition`, `Location`, `ETag` and `Last-Modified` headers. It gets no `Set-Cookie` of the first request: its own session is handled as any request's.

The first request's answer is not remembered either when its client is gone before the endpoint finishes and the endpoint then fails, or when the answer it wrote is shorter than its `Content-Length`. The request runs again when it is sent again.

> [!WARNING]
> An endpoint that passes the request's cancellation token (`HttpContext.RequestAborted`) to work it does after it has made its change loses the protection in exactly the case it is for. When the connection drops after the change is made, that work is cancelled, the request fails, its answer is not remembered, and the request sent again runs again and makes the change twice.
>
> An endpoint that returns early when it sees the cancellation has its early answer remembered, and the request sent again gets that answer instead of running.

#### Answers larger than the limit

The first request with an answer body larger than <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxAnswerSize> (64 KiB by default) gets its answer as usual. The requests with its key after it fail with `409` (`idempotency-key-answer-too-large`) and don't run, since running them again could make the change twice.

## Copies and Mismatches

What a request with a key gets depends on what the service holds for its requester and key:

| The service holds | The request |
| --- | --- |
| Nothing, or an answer that expired | Runs. |
| The answer of the same request | Gets the answer. |
| The claim of the same request, which is still running | Waits, checking every 100 milliseconds. It gets the answer once there is one, and runs if the first one fails with an answer that isn't remembered. After <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.WaitTimeout> (a minute by default), it fails with `409` (`idempotency-key-in-progress`) and a `Retry-After` of a second. A proxy whose timeout is shorter than the wait ends the wait first, with an error of its own. |
| An answer that was too large to remember | Fails with `409` (`idempotency-key-answer-too-large`). |
| The claim or answer of another request: another method, path, query or body | Fails with `422` (`idempotency-key-mismatch`). |

A request whose header holds more than one key, an empty key, or a key of more than 255 characters or with characters other than printable ASCII, fails with `400` (`idempotency-key-invalid`).

## Options

<xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions> has these settings:

| Option | Default | Purpose |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.Lifetime> | 1 hour | How long an answer is remembered, and a claim kept while its request runs. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.WaitTimeout> | 1 minute | How long a request waits for the first request with its key while that one runs. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxAnswerSize> | 64 KiB | Largest answer body that is remembered. |
| <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.RequesterResolver> | `null` | Who a request is made for, instead of the session's user. |

```csharp
builder.Services.AddIdempotencyKeys<SessionToken>(options => {
    options.Lifetime = TimeSpan.FromHours(6);
    options.MaxAnswerSize = 256 * 1024;
});
```

## What Is Left Out

These requests run as they would without idempotency keys, whatever header they have:

| Request | Why |
| --- | --- |
| A `GET`, `HEAD` or other request that isn't a `POST`, `PUT`, `PATCH` or `DELETE` | It doesn't change anything. |
| A request to an endpoint of [chunked uploads](uploads.md) | Each request of an upload is safe to repeat by the upload's ID. |
| A request to an endpoint that answers with a stream of records (see [Streaming Responses](streaming-responses.md)) | A stream is not an answer that can be given again. |
| A request without a requester (see [Who a request is made for](#who-a-request-is-made-for)) | Its answer would be given to whoever sends the key. |
| A request to an endpoint that is left out | See below. |

An endpoint or a group is left out with <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyEndpointConventionBuilderExtensions.DisableIdempotencyKeys*>, or with <xref:Singulink.Net.Http.Api.Service.DisableIdempotencyKeysAttribute> on its handler:

```csharp
app.MapPost("/notes/search", SearchNotes).DisableIdempotencyKeys();

app.MapPost("/notes/preview", [DisableIdempotencyKeys] (NoteDraft draft) => Preview(draft));
```

Endpoints that return a stream of records are left out already. An endpoint that writes a stream of its own is left out with <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyEndpointConventionBuilderExtensions.DisableIdempotencyKeys*>.

An endpoint that is left out runs every time its request is sent. One that isn't left out and answers with more than <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxAnswerSize> gives the requests sent again after it `idempotency-key-answer-too-large` rather than its answer.

Leaving out an endpoint that takes large bodies or gives large answers saves what a request with a key costs it: its whole body is buffered, in memory up to 30 KB and in a temporary file beyond that, and read once more for its hash, and its answer is copied in memory up to <xref:Singulink.Net.Http.Api.Service.IdempotencyKeyOptions.MaxAnswerSize> while it is written.

## Store and Costs

Claims and answers are kept in the short-lived store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.IdempotencyKeys>. With the default memory store, that key has a memory store of its own of 64 MiB which removes its oldest entries when it is full, rather than refusing new ones (see [When a memory store is full](short-lived-store.md#when-a-memory-store-is-full)). An answer takes about 3 bytes of it for each byte of its body.

A request with a key costs one extra read of its body, which ASP.NET Core buffers in memory up to 30 KB and in a temporary file beyond that, a SHA-256 of its method, path, query and body, and two operations of the store. A request without the header costs a check of its method and headers.

#### When the store fails

A request runs without protection when the store can't claim its key, such as a store that can't be reached or a memory store that refuses writes when it is full. A request whose answer can't be stored releases its claim, so the requests with its key after it run again. Both are logged as a warning, at most once a minute, and counted in the `httpapi.idempotency.unprotected` metric (see [Health Checks and Metrics](diagnostics.md#metrics)).

## Several Servers

With a short-lived store that the servers share (see [Running Multiple Servers](multiple-servers.md#short-lived-store)), a request gets the answer of the first one whichever server ran it. With the default memory store, each server remembers its own answers, so a request that reaches another server than the first one runs again.

A server that stops while it runs a request leaves the claim in a shared store until its lifetime ends. Until then, the requests with its key fail with `409` (`idempotency-key-in-progress`) after their wait.

## CORS

The client's `Idempotency-Key` header is not one that browsers send without asking, so a page on another origin needs the service's CORS policy to allow it. <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> allows every request header. An app with a CORS policy of its own allows the `Idempotency-Key` request header.

## Further Reading

These articles cover the related topics in more depth:

- [Reporting and Catching Errors](exception-handling.md) - How the client reports the errors of a request, and which are transient.
- [Keeping State Between Requests](short-lived-store.md) - The short-lived store and the sizes of its memory stores.
- [Running Multiple Servers](multiple-servers.md) - Sharing the store between servers.
- [Error Codes](../concepts/error-codes.md#idempotency-key-codes) - The error codes of idempotency keys.

</div>
