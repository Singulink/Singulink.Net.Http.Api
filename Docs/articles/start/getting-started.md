<div class="article">

# Getting Started

This guide builds a minimal service and a minimal client with the toolkit: a user signs in, and the client reads a document that only that user may see.

### Packages

| Project | Install |
| --- | --- |
| The service (ASP.NET Core) | `dotnet add package Singulink.Net.Http.Api.Service` |
| The client | `dotnet add package Singulink.Net.Http.Api.Client` |

Both pull in the shared `Singulink.Net.Http.Api` package, which has the exception types and the data contracts that both sides use. [What the Toolkit Does](what-it-does.md#which-packages-you-need) lists the other packages.

## Contracts Both Sides Share

The service and the client exchange the same types. Here they are in a file that both projects include; a data contracts project that both reference works as well. The serializer context lists them, so that both sides serialize them without reflection:

```csharp
using System.Text.Json.Serialization;

public record SignInCommand(string Email, string Password, bool RememberMe);
public record CurrentSessionInfo(int UserId);
public record DocumentInfo(long Id, string Name);

[JsonSerializable(typeof(SignInCommand))]
[JsonSerializable(typeof(CurrentSessionInfo))]
[JsonSerializable(typeof(DocumentInfo))]
public sealed partial class AppSerializerContext : JsonSerializerContext;
```

## Setting Up a Service

The service needs a session token type, a session store, six registrations and two pipeline calls. This `Program.cs` builds as it is:

```csharp
using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.AspNetCore.DataProtection;
using Singulink.Net.Http.Api;
using Singulink.Net.Http.Api.Service;

var builder = WebApplication.CreateBuilder(args);
var services = builder.Services;

// The hosts allowed to make credentialed cross-origin requests, also used to block CSRF. A host matches its https origins on any port, and a
// loopback host such as localhost also matches http, so localhost is only allowed in development.
string[] allowedOrigins = builder.Environment.IsDevelopment() ? ["example.com", "*.example.com", "localhost"] : ["example.com", "*.example.com"];
services.AddAllowedOrigins(allowedOrigins);

// Session cookies are encrypted with data protection. This keeps its keys in a folder that survives restarts and redeployments.
services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo("/srv/example-api/keys"));

// Sessions, with the token type and the session store below. Requests are checked against the allowed origins.
services.AddHttpSessionHandling<SessionToken, SessionStore>();

// Maps exceptions to error responses, logs unexpected ones with a reference ID, and reports requests that endpoints cannot read,
// such as a malformed body, as API errors.
services.AddApiExceptionHandler();

// The services of UseApiResponseHandling. The app fails to start if it registers them without calling it.
services.AddApiResponseHandling();

// The JSON of requests, responses and hub payloads: the app's serializer context, with the toolkit's null handling.
services.AddApiJson(AppSerializerContext.Default);

var app = builder.Build();

// Reports the exceptions of the endpoints and of the middleware after it as API errors, and converts the streaming endpoints.
app.UseApiResponseHandling();

// Configures CORS from the allowed origins.
app.UseAllowedOrigins();

app.MapPost("/sessions", Endpoints.SignInAsync);
app.MapGet("/documents/{id}", Endpoints.GetDocument);

await app.RunAsync();

// The data that every request needs, kept in the encrypted session cookie.
public record SessionToken(Guid SessionId, int UserId) : ISessionToken<SessionToken>
{
    string ISessionToken.UserId => UserId.ToString(CultureInfo.InvariantCulture);
}

// The session records. This one keeps them in memory, on one server: a real service keeps them in its database (see Implementing Sessions).
public sealed class SessionStore : ISessionStore<SessionToken>
{
    private static readonly ConcurrentDictionary<Guid, SessionRecord> Sessions = new();

    public static void Add(Guid sessionId, SessionRecord record) => Sessions[sessionId] = record;

    // The record of the token's session, or null if the session has ended.
    public Task<SessionLookupResult<SessionToken>?> GetSessionAsync(SessionToken token, CancellationToken cancellationToken) =>
        Task.FromResult(Sessions.TryGetValue(token.SessionId, out var record) ? new SessionLookupResult<SessionToken>(record) : null);

    // Writes the refreshed values only if the stored generation is still the one the library validated, in one atomic step.
    public Task<bool> TryRefreshSessionAsync(SessionToken token, SessionRecord refreshed, int expectedGeneration, CancellationToken cancellationToken)
    {
        bool updated = Sessions.TryGetValue(token.SessionId, out var current) && current.Generation == expectedGeneration &&
            Sessions.TryUpdate(token.SessionId, refreshed, current);

        return Task.FromResult(updated);
    }

    public Task InvalidateSessionAsync(SessionToken token, CancellationToken cancellationToken)
    {
        Sessions.TryRemove(token.SessionId, out _);
        return Task.CompletedTask;
    }
}

public static class Endpoints
{
    private static readonly Dictionary<long, (int OwnerId, string Name)> Documents = new() { [42] = (1, "Plans.docx") };

    public static async Task<CurrentSessionInfo> SignInAsync(SignInCommand command, SessionContext<SessionToken> sessionContext)
    {
        var token = await sessionContext.SignInAsync(command.RememberMe, info => {
            // A real service checks the password against a hash in its database.
            if (command.Email != "alex@example.com" || command.Password != "demo")
                throw new UnauthorizedApiException("The email address or password is not correct.");

            // The SignInInfo is the new session's record, with its starting values.
            var token = new SessionToken(Guid.NewGuid(), UserId: 1);
            SessionStore.Add(token.SessionId, info);

            return Task.FromResult(token);
        });

        return new CurrentSessionInfo(token.UserId);
    }

    // A non-nullable token parameter requires a signed-in user.
    public static DocumentInfo GetDocument(long id, SessionToken token)
    {
        if (!Documents.TryGetValue(id, out var document))
            throw new NotFoundApiException("The document does not exist.");

        if (document.OwnerId != token.UserId)
            throw new ForbiddenApiException("You do not have access to this document.");

        return new DocumentInfo(id, document.Name);
    }
}
```

Endpoints are ordinary minimal API handlers. The session token is bound as a parameter, and failures are thrown as exceptions: throwing <xref:Singulink.Net.Http.Api.NotFoundApiException> produces a 404 response whose body is the message, and a client built with the toolkit rethrows it as the same exception type. See [Reporting and Catching Errors](../guides/exception-handling.md) for the full hierarchy, error codes and logging.

> [!IMPORTANT]
> A session that ends elsewhere, such as with a sign-out on another device or a record that the store deletes, is still accepted for up to 10 minutes by default, until the cookie is due for a check against the store. [How Sessions Work](how-sessions-work.md) explains why, and how an endpoint sees a change at once.

#### Allowed origins

<xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddAllowedOrigins*> takes host patterns:

| Pattern | Matches |
| --- | --- |
| `example.com` | `https://example.com` on any port. |
| `*.example.com` | The `https` origins of the subdomains of `example.com`, on any port. |
| `localhost`, and other loopback hosts | `https` and `http`. Outside the Development environment, <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> logs a warning for allowed origins that match a loopback host. |
| `http://intranet.example.com`, or a pattern with a port | Only that scheme or port (see <xref:Singulink.Net.Http.Api.Service.OriginValidator>). |

Session handling registers ASP.NET Core data protection if the app has not, and `PersistKeysToFileSystem` chooses where its keys are kept (see [Keeping the keys of the cookie](../guides/session-handling.md#keeping-the-keys-of-the-cookie)).

#### Pipeline order

Middleware runs in the order it is added. With the toolkit's middleware and the ASP.NET Core middleware that services usually add, the order is:

```csharp
app.UseCloudflareForwarding();  // 1. Behind Cloudflare, or UseForwardedHeaders behind another proxy: the middleware after it sees the client's
                                //    address and scheme rather than the proxy's.
app.UseApiResponseHandling();   // 2. Reports the exceptions of the middleware after it and of the endpoints as API errors.
app.UseHttpsRedirection();      // 3. If the service redirects requests to HTTPS.
app.UseAllowedOrigins();        // 4. Adds the CORS headers that let browser pages on other origins read the responses of the middleware after it,
                                //    such as a rate limit rejection.
app.UseRateLimiter();           // 5. For rate limits.
```

<xref:Singulink.Net.Http.Api.Service.CloudflareWebApplicationExtensions.UseCloudflareForwarding*> is in the `Singulink.Net.Http.Api.Service.Cloudflare` package (see [Running Behind Cloudflare](../guides/cloudflare.md)), and the rate limits are described in [Rate Limiting](../guides/rate-limiting.md). <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseApiResponseHandling*> installs <xref:Singulink.Net.Http.Api.Service.ApiExceptionMiddleware>, and converts the streaming endpoints whether they are mapped before or after it. Endpoints are not middleware, so they can be mapped before or after any of these calls.

## Building a Client

A client derives from <xref:Singulink.Net.Http.Api.Client.ApiClientBase>, provides the base address, and exposes methods that send requests. Once the user is signed in, a child client created with the user's ID adds the user ID precondition to its requests:

```csharp
using Singulink.Net.Http.Api.Client;

public sealed class MyApiClient : ApiClientBase
{
    // The session token and the callback let the app keep a persistent session across restarts.
    public MyApiClient(string? sessionToken = null, Action<string?>? sessionTokenChanged = null)
        : base(AppSerializerContext.Default, sessionToken, sessionTokenChanged) { }

    protected override Uri GetBaseAddress() => new("https://api.example.com/");

    public async Task<UserApiClient> SignInAsync(SignInCommand command)
    {
        // The response sets the session cookie, which the client sends with its requests from then on.
        var session = await PostAsync<CurrentSessionInfo>("sessions", command);
        return new UserApiClient(this, session.UserId);
    }
}

public sealed class UserApiClient : ApiClientBase
{
    // Every request of this client says which user it is made for.
    internal UserApiClient(MyApiClient parent, int userId) : base(parent, userIdPrecondition: userId) { }

    public Task<DocumentInfo> GetDocumentAsync(long id) => GetAsync<DocumentInfo>($"documents/{id}");
}
```

The request helpers, such as <xref:Singulink.Net.Http.Api.Client.ApiClientBase.GetAsync*?displayProperty=nameWithType> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PostAsync*?displayProperty=nameWithType>, send a request to a path relative to the base address with the session cookie, capture a refreshed cookie from the response, and throw the appropriate <xref:Singulink.Net.Http.Api.ApiException> for error responses:

```csharp
var client = new MyApiClient();

try
{
    var user = await client.SignInAsync(new SignInCommand("alex@example.com", "demo", RememberMe: false));
    var document = await user.GetDocumentAsync(42);

    Console.WriteLine(document.Name);
}
catch (NotFoundApiException ex)
{
    Console.WriteLine(ex.Message);   // "The document does not exist."
}
catch (UnauthorizedApiException ex) when (ex.ErrorCode == ApiErrorCodes.SignInRequired)
{
    Console.WriteLine("The session has ended. Please sign in again.");
}
catch (Exception ex) when (ApiFailures.IsTransient(ex))
{
    Console.WriteLine("The service could not be reached. Please try again.");
}
```

A `401` with the `sign-in-required` error code (<xref:Singulink.Net.Http.Api.ApiErrorCodes.SignInRequired>) means that the request has no session. Other `401` errors, such as a rejected sign-in credential, don't. A client constructed with a serializer context has the same null handling as the service (see [JSON Serialization](../guides/json-serialization.md)).

## Next Steps

Continue with these related articles:

- [How Sessions Work](how-sessions-work.md) - The cookie, the store, and when a change is seen.
- [Implementing Sessions](../guides/session-handling.md) - A session store over a database, signing out and the session options.
- [Building API Clients](../guides/api-clients.md) - Request paths, session persistence, child clients and restoring a session at startup.
- [Reporting and Catching Errors](../guides/exception-handling.md) - The exception hierarchy, error codes, and mapping unexpected exceptions.

</div>
