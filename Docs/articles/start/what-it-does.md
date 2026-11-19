<div class="article">

# What the Toolkit Does

The toolkit is a service library for ASP.NET Core and a client library for any .NET app that agree on how sessions, errors, streamed results and SignalR hubs work. Application code deals with typed exceptions, typed hub contracts and plain `IAsyncEnumerable<T>` results instead of HTTP plumbing.

## One Request, Both Sides

On the service, an endpoint takes the session token as a parameter, throws an exception for an error, and can stream its results:

```csharp
// A non-nullable token parameter requires a signed-in user. The token comes from the encrypted session cookie.
static DocumentInfo GetDocument(long id, SessionToken token, DocumentStore documents)
{
    // Sent as a 404 whose body is the message.
    var document = documents.Find(id) ?? throw new NotFoundApiException("The document does not exist.");
    return new DocumentInfo(document.Id, document.Name);
}

// Written as JSON Lines, one record per item, with keep-alive pings while the next item takes long.
static async IAsyncEnumerable<DocumentInfo> SearchAsync(string query, SessionToken token, DocumentStore documents)
{
    await foreach (var document in documents.SearchAsync(token.UserId, query))
        yield return new DocumentInfo(document.Id, document.Name);
}
```

On the client, the same calls are one line each, and the error arrives as the same exception type:

```csharp
// The request carries the session cookie and the user ID precondition of the signed-in user.
public Task<DocumentInfo> GetDocumentAsync(long id) => GetAsync<DocumentInfo>($"documents/{id}");

// The items arrive as they are produced.
public IAsyncEnumerable<DocumentInfo> SearchAsync(string query) => GetStreamingAsync<DocumentInfo>("search", [("query", query)]);
```

```csharp
try
{
    var document = await client.GetDocumentAsync(42);
}
catch (NotFoundApiException ex)
{
    // The message that the service threw.
    Console.WriteLine(ex.Message);
}
```

## Conventions

| Convention | What you write | What goes on the wire | Guide |
| --- | --- | --- | --- |
| **Sessions** | A session token type and a session store. Endpoints take the token as a parameter. | An encrypted, self-contained cookie that the service validates without a store lookup on most requests, refreshes periodically, and rotates to detect theft. | [Implementing Sessions](../guides/session-handling.md) |
| **Errors** | Throw an <xref:Singulink.Net.Http.Api.ApiException> type on the service, catch the same type on the client, with optional machine-readable error codes. | The status code and a plain text body with the message. | [Reporting and Catching Errors](../guides/exception-handling.md) |
| **Streamed results** | Return an <xref:System.Collections.Generic.IAsyncEnumerable`1> from an endpoint, and enumerate one on the client. | Newline-delimited JSON records with keep-alive pings and in-band error propagation. | [Streaming Responses](../guides/streaming-responses.md) |
| **SignalR hubs** | Shared contract definitions. | SignalR, with hub errors surfaced as the same typed exceptions. Both sides get compile-time checked message names and argument types. | [SignalR Hubs](../guides/signalr-hubs.md) |
| **The user ID precondition** | A child client created with the signed-in user's ID. | The user ID in the query string of every request, which the service compares with the session's user. | [Building API Clients](../guides/api-clients.md#user-id-preconditions) |

On top of these, the service package has sign-in codes, device links, passkeys, chunked uploads, per-client rate limits and health checks, and the client package uploads files and runs passkey ceremonies.

## Which Packages You Need

| Package | Referenced by | Contents |
| --- | --- | --- |
| `Singulink.Net.Http.Api` | Both sides, and data contract assemblies | <xref:Singulink.Net.Http.Api.ApiException> hierarchy, the error codes of the toolkit's own errors, <xref:Singulink.Net.Http.Api.StreamingResponse>, hub contract definitions, the JSON null handling (<xref:Singulink.Net.Http.Api.ApiNullHandlingExtensions>), and the data contracts that apps take from and return to their clients as-is, such as <xref:Singulink.Net.Http.Api.DataContracts.PasskeyCeremony>, <xref:Singulink.Net.Http.Api.DataContracts.SignInCode> and <xref:Singulink.Net.Http.Api.DataContracts.DeviceLinkStatus> (see [Data contracts](../guides/sign-in-codes.md#data-contracts)). Installed automatically as a dependency of the packages below. |
| `Singulink.Net.Http.Api.Service` | ASP.NET Core services | Session handling (including the <xref:Singulink.Net.Http.Api.Service.ISessionToken> contract), <xref:Singulink.Net.Http.Api.Service.ApiExceptionMiddleware> and <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler>, streaming response conversion, origin validation, per-client rate limiting, sign-in codes and device linking, the short-lived store (<xref:Singulink.Net.Http.Api.Service.IShortLivedStore>) that keeps their short-lived state, chunked uploads and their store (<xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore>), hub filter and hub extensions. |
| `Singulink.Net.Http.Api.Service.Cloudflare` | ASP.NET Core services behind Cloudflare | Middleware that applies the client address and scheme forwarded by Cloudflare (see <xref:Singulink.Net.Http.Api.Service.CloudflareServiceCollectionExtensions.AddCloudflareForwarding*>), with Cloudflare's IP ranges kept up to date. |
| `Singulink.Net.Http.Api.Service.Testing` | Test projects of services | <xref:Singulink.Net.Http.Api.Service.Testing.TestSessionContext`1>, a session context without a request or a session store, <xref:Singulink.Net.Http.Api.Service.Testing.SoftwareAuthenticator>, which answers passkey ceremonies as a browser with a passkey would, <xref:Singulink.Net.Http.Api.Service.Testing.TestUploadedFile>, an uploaded file for calling upload handlers, and <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler>, which makes chosen requests fail (see [Testing Your Service and Client](../guides/testing.md)). |
| `Singulink.Net.Http.Api.Service.Passkeys` | ASP.NET Core services with passkey sign-in | <xref:Singulink.Net.Http.Api.Service.Passkeys.PasskeyService> for WebAuthn sign-in, verification and registration ceremonies over the app's own passkey storage (<xref:Singulink.Net.Http.Api.Service.Passkeys.IPasskeyStore>), and the passkey page for native apps. See [Passkeys on the Service](../guides/passkeys.md). |
| `Singulink.Net.Http.Api.Client` | Client apps | <xref:Singulink.Net.Http.Api.Client.ApiClientBase>, <xref:Singulink.Net.Http.Api.Client.Pkce>, and the passkey authenticator interface (<xref:Singulink.Net.Http.Api.Client.Passkeys.IPasskeyAuthenticator>) with its credential and error types. |
| `Singulink.Net.Http.Api.Client.SignalR` | Client apps using hubs | <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase> and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection>. |
| `Singulink.Net.Http.Api.Client.WinUI` | WinUI 3 and Uno Platform client apps using passkeys or the session token store | <xref:Singulink.Net.Http.Api.Client.Passkeys.PasskeyAuthenticator>, <xref:Singulink.Net.Http.Api.Client.SessionTokenStore>, and <xref:Singulink.Net.Http.Api.Client.LoopbackWebAuthenticationBrokerProvider> for Uno Platform desktop apps. Versioned apart from the others: its major version follows Uno Platform's, so 6.x supports Uno Platform 7 and 5.x supports Uno Platform 6.5+. Both work with the 5.x versions of the other packages. |
| `Singulink.Net.Http.Api.Client.Native` | iOS apps using `Singulink.Net.Http.Api.Client.WinUI`, which references it | No public API: the iOS keychain storage and web authentication session of `Singulink.Net.Http.Api.Client.WinUI`. It doesn't reference Uno.UI, so its iOS build also runs in Uno Platform apps with the Skia renderer, for which the Uno SDK swaps packages that reference Uno.UI for their plain .NET build. |

A data contracts assembly that both sides share references the shared package when it declares hub contracts or uses the toolkit's data contracts, such as those of the sign-in steps.

| Package | Runtimes |
| --- | --- |
| The shared and API client packages | .NET 10.0+ and .NET Framework 4.6.2+. Browser (WebAssembly) apps require .NET 10.0+. |
| All other packages | .NET 10.0+. |

> [!NOTE]
> Other runtimes that can load .NET Standard 2.0 libraries, such as .NET 8 and 9, get a build warning: they are not supported or tested.

## What It Decides for You

> [!IMPORTANT]
> The toolkit chooses cookies over bearer tokens, plain-text errors over a JSON envelope, and sessions that are checked against the store every 10 minutes rather than on every request. [Architecture and Conventions](../concepts/architecture.md) gives the reasons.

| Decision | What it means for your app |
| --- | --- |
| Sessions live in a cookie | Browsers manage the cookie safely (HttpOnly, Secure), and native clients treat it as an opaque string. The service must protect against cross-site request forgery, which the toolkit does by checking origins. |
| The cookie is self-contained | Most requests are authenticated by decrypting the cookie alone. A change to a session, such as a sign-out on another device, is seen by requests within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> (10 minutes by default), unless the endpoint forces validation (see [How Sessions Work](how-sessions-work.md)). |
| Errors are plain text | The status code and the message, readable in any HTTP tool, with an optional error code in brackets (see [Error Response Format](../concepts/error-format.md)). |
| Every request says which user it is for | A client acting for a user who is no longer the session's user is refused before the request does anything. |

## What It Protects Against

| Threat | Protection |
| --- | --- |
| Cross-site request forgery | The service refuses a request whose `Origin` header is not an allowed origin when the request retrieves the session or signs a user in (see [Allowing all origins](../guides/session-handling.md#allowing-all-origins)). |
| A forged or read cookie | The cookie is encrypted with ASP.NET Core data protection, so it cannot be read or forged by clients. |
| A stolen cookie | Every refresh rotates the session's generation. Once the legitimate client refreshes, the copy stops working, and if the thief refreshes first, the legitimate client's next validation ends the session for both. A stolen cookie is detected within one refresh interval (see [Generations and Theft Detection](../concepts/session-token-model.md#generations-and-theft-detection)). |
| A client acting for the wrong user | The user ID precondition, such as after a different user signed in on a shared device (see [User ID Preconditions](../guides/api-clients.md#user-id-preconditions)). |
| An intercepted sign-in | Sign-in codes and passkey sign-ins are bound to a PKCE code challenge, so only the client that holds the matching code verifier can redeem them (see [Sign-In Codes](../guides/sign-in-codes.md#sign-in-codes)). |
| Guessed device link codes | Wrong codes count against the user typing them, and the user sees the new device's details before approving it (see [Device Linking](../guides/sign-in-codes.md#device-linking)). |

#### What it doesn't protect against

| Limit | What to do |
| --- | --- |
| A session that ended elsewhere is accepted by requests until its cookie is due for a refresh. | Force validation on endpoints for sensitive actions (see [Forced validation](../guides/session-handling.md#forced-validation)). |
| Another app on a phone can register the same custom scheme and begin a passkey sign-in of its own. It can then receive the credential through the passkey page, which cannot tell which app opened it. | This is a limit of custom schemes for native apps that [RFC 8252](https://www.rfc-editor.org/rfc/rfc8252#section-8.6) describes (see [Binding Sign-Ins With PKCE](../concepts/passkey-page-protocol.md#binding-sign-ins-with-pkce)). |
| A short code that users type is far easier to guess than a random key, and anyone with a copy of the database could recover a code from its plain hash in minutes. | Store a keyed hash of it (see [Short Codes](../guides/sign-in-codes.md#short-codes)). |
| Behind a proxy whose forwarded address is not applied, all clients share one rate limit. | Apply the forwarded address before rate limiting (see [Rate Limiting](../guides/rate-limiting.md)). |

## Next Steps

Continue with these related articles:

- [Getting Started](getting-started.md) - A minimal service and client that sign a user in.
- [How Sessions Work](how-sessions-work.md) - The cookie, the store, and when a change is seen.
- [Architecture and Conventions](../concepts/architecture.md) - How a request flows, and why the conventions look the way they do.

</div>
