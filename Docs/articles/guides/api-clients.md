<div class="article">

# Building API Clients

<xref:Singulink.Net.Http.Api.Client.ApiClientBase> is the base class for clients of services built with the toolkit. This guide covers constructing a client, defining request methods, request paths, session persistence, child clients with user ID preconditions, signing in and restoring a session, and platform behavior.

### What the base class handles

Every request created through the base class carries the user ID precondition, if the client has one. On non-browser platforms it also carries the session cookie and the user agent; browsers send their own. The base class checks every response for a refreshed session cookie and for error status codes, and rethrows errors as <xref:Singulink.Net.Http.Api.ApiException> types. Derived classes only write the request methods.

## Constructing a Client

Derive from <xref:Singulink.Net.Http.Api.Client.ApiClientBase>, implement <xref:Singulink.Net.Http.Api.Client.ApiClientBase.GetBaseAddress*>, and choose a constructor based on how JSON should be serialized:

```csharp
public sealed class MyApiClient : ApiClientBase
{
    public static Uri BaseAddress { get; } = new("https://api.example.com/v1/");

    // A source-generated serializer context: trimming and AOT compatible, with the toolkit's null handling.
    public MyApiClient(string? sessionToken = null, Action<string?>? sessionTokenChanged = null)
        : base(AppSerializerContext.Default, sessionToken, sessionTokenChanged) { }

    protected override Uri GetBaseAddress() => BaseAddress;
}
```

Request paths are resolved against the base address. A base address whose path has no trailing slash, such as `https://api.example.com/v1`, is used as if it had one.

| Constructor takes | Serialization | JSON options |
| --- | --- | --- |
| An <xref:System.Text.Json.Serialization.Metadata.IJsonTypeInfoResolver>, typically a source-generated <xref:System.Text.Json.Serialization.JsonSerializerContext> | Compatible with trimming and native AOT. | Web defaults (camel case, case-insensitive) and the toolkit's null handling, which <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiJson*> applies on the service. The configuration callback runs after the null handling is applied, so the settings it makes take precedence. |
| No resolver and no options | Reflection-based, marked as incompatible with trimming. | Web defaults without the null handling. |
| <xref:System.Text.Json.JsonSerializerOptions> | Reflection-based, marked as incompatible with trimming. | The options as they are. |

With the null handling, two cases throw a <xref:System.Text.Json.JsonException> (see [JSON Serialization](json-serialization.md)):

- A response with a missing or `null` value where the contract does not allow one.
- A command with a `null` in a property that does not allow one, when the request is sent.

#### Names and the user agent

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.UserAgent> is sent with every request and hub connection handshake on non-browser platforms; the service uses it to describe the device a session belongs to. By default it is the name and version of the app's entry assembly followed by the operating system, such as `MyApp/1.2.0.0 (Microsoft Windows 10.0.26100)`. In an app without an entry assembly, such as a .NET for Android app, it is the name and version of the client library instead. <xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateUserAgent*> creates a user agent of the same form with another product name and version:

```csharp
// "MyApp/2.1.0 (Android 15)" on Android 15.
protected override string UserAgent { get; } = CreateUserAgent("MyApp", "2.1.0");
```

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.SessionCookieName> (`__Host-session-token` by default) and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UserIdPreconditionQueryName> (`if-userId` by default) must match the service's <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions>, and can be overridden if the service changed them.

#### Request timeout

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.RequestTimeout> limits how long a request can take, 100 seconds by default. The time runs until the response is read, or, for a streaming response or a request that returns the <xref:System.Net.Http.HttpResponseMessage>, until the response starts. A request that times out throws a <xref:System.Threading.Tasks.TaskCanceledException> whose inner exception is a <xref:System.TimeoutException>.

| Value | Means |
| --- | --- |
| <xref:System.Threading.Timeout.InfiniteTimeSpan?displayProperty=nameWithType> | No timeout. |
| Longer than about 24.8 days (<xref:System.Int32.MaxValue?displayProperty=nameWithType> milliseconds) | No timeout. |
| Zero, or negative other than <xref:System.Threading.Timeout.InfiniteTimeSpan?displayProperty=nameWithType> | Requests throw an <xref:System.InvalidOperationException>. |

A request can have a timeout of its own (see [Creating a request first](#creating-a-request-first)).

#### Idempotency keys

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys>, `true` by default, makes the client send an `Idempotency-Key` header on its write requests, so that a service with idempotency keys answers a request that arrives again with the first one's answer (see [Making Requests Safe to Repeat](idempotency-keys.md)).

## Request Methods

The request helpers send a request with one call. <xref:Singulink.Net.Http.Api.Client.ApiClientBase.GetAsync*>, <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PostAsync*>, <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PutAsync*>, <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PatchAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.DeleteAsync*> take a path relative to the base address, content for the methods that send it, query string parameters and a cancellation token. Each has a form that returns the response as a type argument, and one that returns nothing:

```csharp
public Task<DocumentInfo> GetDocumentAsync(long id) => GetAsync<DocumentInfo>($"documents/{id}");

// Query string parameters are name/value tuples in a collection expression.
public Task<List<DocumentInfo>> GetDocumentsAsync(long folderId, bool includeDeleted, CancellationToken cancellationToken) =>
    GetAsync<List<DocumentInfo>>("documents", [("folderId", folderId), ("includeDeleted", includeDeleted)], cancellationToken);

public Task<DocumentInfo> CreateDocumentAsync(CreateDocumentCommand command) => PostAsync<DocumentInfo>("documents", command);

public Task<DocumentInfo> RenameDocumentAsync(long id, RenameDocumentCommand command) => PutAsync<DocumentInfo>($"documents/{id}", command);

public Task ArchiveDocumentAsync(long id, CancellationToken cancellationToken) => PostAsync($"documents/{id}/archive", cancellationToken);

public Task DeleteDocumentAsync(long id) => DeleteAsync($"documents/{id}");
```

The query string parameter of <xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*>, <xref:Singulink.Net.Http.Api.Client.ApiClientBase.GetApiUrl*> and <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase.CreateHubConnection*> takes the same tuples. Values are formatted with the invariant culture; dates use the round-trip format, byte arrays are base64 encoded, and parameters with a `null` value are left out.

#### Content

The content argument is sent as follows:

| Content | Sent as |
| --- | --- |
| An <xref:System.Net.Http.HttpContent> | It is. |
| A string | Text (`text/plain`). |
| Anything else | JSON. |

Minimal API endpoints read a `[FromBody] string` parameter as JSON, so they answer a string with a `415` (<xref:Singulink.Net.Http.Api.UnsupportedMediaTypeApiException>). <xref:System.Net.Http.Json.JsonContent.Create*?displayProperty=nameWithType> sends a string as JSON, with the type info of <xref:System.String> from a serializer context that lists it, as a trimmed app needs:

```csharp
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(DocumentInfo))]
internal sealed partial class AppSerializerContext : JsonSerializerContext;

// Sent as JSON, which a [FromBody] string parameter reads.
public Task SetDocumentNoteAsync(long id, string note) => PutAsync($"documents/{id}/note", JsonContent.Create(note, AppSerializerContext.Default.String));
```

#### Responses

The response type argument selects how the response is read:

| Type argument | Result |
| --- | --- |
| Any JSON-serializable type | The deserialized body. |
| <xref:System.String> | The body as text. |
| <xref:System.Net.Http.HttpResponseMessage> | The response itself once its headers are read, without reading the body. The caller disposes it. |
| None (the forms without a response type) | The body is ignored. |

#### Creating a request first

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendAsync*> are the two steps the helpers combine. Creating the request separately gives access to it before it is sent, for example to add headers:

```csharp
public Task<ReportInfo> GetReportAsync(long id, string language)
{
    var request = CreateRequest(HttpMethod.Get, $"reports/{id}");
    request.Headers.AcceptLanguage.ParseAdd(language);

    return SendAsync<ReportInfo>(request);
}
```

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.SetRequestTimeout*> gives a request a timeout of its own, which <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendStreamingAsync*> use instead of <xref:Singulink.Net.Http.Api.Client.ApiClientBase.RequestTimeout>, with the same values. Here an upload has no timeout, so it takes as long as the connection needs, and the caller's token cancels it:

```csharp
public Task<FileInfo> UploadFileAsync(Stream file, string name, CancellationToken cancellationToken)
{
    var request = CreateRequest(HttpMethod.Post, "files", [("name", name)]);
    SetRequestTimeout(request, Timeout.InfiniteTimeSpan);

    return SendAsync<FileInfo>(request, new StreamContent(file), cancellationToken);
}
```

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*> is virtual, so a client can also change every request it creates.

#### Streams and uploads

| Methods | Do |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.GetStreamingAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PostStreamingAsync*> | Send a request to a streaming endpoint and return its items. <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendStreamingAsync*> sends one created with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*> (see [Streaming Responses](streaming-responses.md)). |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> | Upload a file to an upload endpoint in chunks instead, each in a request of its own, and send again the chunks whose requests fail (see [Uploading From Client Apps](uploads-client.md)). |

### Paths

The compiler builds interpolated paths with <xref:Singulink.Net.Http.Api.Client.InternalServices.InterpolatedApiPathHandler>: the literal parts are used as written, and each value is formatted with the invariant culture, like a query string value, and then escaped. So characters such as `/`, `?` and `#` in a value don't start a new segment, a query or a fragment. The `raw` format skips the escaping:

```csharp
// A name of "a/b c" becomes "a%2Fb%20c".
public Task<FileInfo> GetFileAsync(long folderId, string name) => GetAsync<FileInfo>($"folders/{folderId}/files/{name}");

// The value is used as it is, so it can hold several segments.
public Task<FileInfo> GetFileByPathAsync(string relativePath) => GetAsync<FileInfo>($"files/{relativePath:raw}");
```

In a path, byte arrays are base64url encoded without padding, unlike in query strings. The reason is that ASP.NET Core unescapes route values except for `%2F`, so a `/` in a value reaches the endpoint as `%2F`. A string converts to a path as is, without escaping.

Escaping leaves dots as they are, so some paths throw an <xref:System.ArgumentException>:

| Path | Result |
| --- | --- |
| A value, other than a `raw` one, that is `.` or `..` | Throws. |
| `../x`, `//host/x`, an absolute URI of another address, or `/x` when the base address has a path | Throws: the path leads outside the base address. |
| `items:batch` or `a:b`, whose first segment has a colon | Throws: the path is read as an absolute URI. |
| `./items:batch` | Relative. |

## Session Persistence

The session lives in a cookie that the base class stores as a string in <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SessionToken> and sends with each request. The service refreshes it periodically, and the base class picks the new value up from the response. Only responses from the host of the base address can set or clear it.

To keep a user signed in across app restarts, pass the previously saved token to the constructor and supply a callback that saves changes:

```csharp
// Reads the token of a persistent session at startup, and writes it whenever it changes.
var tokens = new SessionTokenStore(errorHandler: ex => logger.LogWarning(ex, "The session token could not be read or stored."));
var client = new MyApiClient(tokens.Read(), tokens.Write);
```

#### Session token store

In WinUI 3 and Uno Platform apps, <xref:Singulink.Net.Http.Api.Client.SessionTokenStore> in `Singulink.Net.Http.Api.Client.WinUI` keeps the token. That package supports Uno Platform 7 (see [Which Packages You Need](../start/what-it-does.md#which-packages-you-need)).

Where the store keeps the token depends on the platform:

| Platform | Where the token is kept |
| --- | --- |
| Android | In the app's password vault. Before Android 6.0 the password vault can't be used, so no token is stored. |
| iOS | In a keychain item that only the device can read, once it has been unlocked since it was turned on. |
| Uno Platform desktop | In the app's local settings, encrypted with DPAPI on Windows. |
| Windows App SDK | In a file encrypted with DPAPI, by default in a folder named after the app's entry assembly in the user's local application data folder (see <xref:Singulink.Net.Http.Api.Client.SessionTokenStore.FolderPath>). |
| WebAssembly | Nowhere: the browser holds the session cookie. |

Its reads and writes are best effort:

- A failure, such as a keychain that can't be read or written before the device is first unlocked after it is turned on, goes to the error handler instead of failing the request that changed the token, and the session goes on in memory.
- A stored token that can't be decrypted, such as one that a backup carried to another device, reads as `null`. On Android it stays stored until the next write.
- A write that fails leaves the token that was stored before it. If the service refreshed the session in the meantime, the stored token is of an older generation, so when the app presents it at its next launch, the service ends the session as one whose cookie was stolen, unless a later write succeeded first (see [Generations and Theft Detection](../concepts/session-token-model.md#generations-and-theft-detection)).
- On iOS and Android, a token that an earlier version kept in the app's local settings under the store's name is moved into the keychain or the password vault, and removed from the settings.

On iOS, the token can be read while the device is locked, as long as the device has been unlocked since it was turned on, where before version 7.0 of `Singulink.Net.Http.Api.Client.Native` it was protected whenever the device was locked; both keep it off backups and other devices.

#### Session token callback

The service decides whether a session is persistent when it signs the user in: it issues the cookie of a persistent session with an expiry (`Max-Age`), and the cookie of any other session without one. <xref:Singulink.Net.Http.Api.Client.ApiClientBase.IsPersistentSession> tells which applies. The client treats a token passed to the constructor as a persistent session's. The callback is called as follows:

| When | With |
| --- | --- |
| A persistent session starts, or its token changes | The token. |
| The session ends | `null`, so that the stored token is deleted. |
| A session that isn't persistent replaces a persistent one | `null`. |

The callback runs as part of the request or call that changed the token, such as the request whose response set the cookie. An exception that the callback throws propagates to that request or call.

#### When the session ends

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> is called when the session ends on the device, such as when a response clears the cookie (see [Sessions on the Device](../concepts/client-sessions.md)). It is called on the client without a parent (whose child clients share its session), after the session token changed callback:

```csharp
public event EventHandler? SessionEnded;

protected override void OnSessionEnded()
{
    UserClient = null;
    SessionEnded?.Invoke(this, EventArgs.Empty);
}
```

#### Signing out

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.ClearSessionToken*> drops the token and calls the callback with `null` without a request to the service, so a sign-out can end the session on the device whether or not its request succeeded. The service checks the user ID precondition of a sign-out only when the request has one, so the root client, which has none, can sign out:

```csharp
public async Task SignOutAsync()
{
    try
    {
        await PostAsync("sessions/sign-out");
    }
    finally
    {
        // Ends the session on the device even if the request failed.
        ClearSessionToken();
    }
}
```

> [!NOTE]
> In the browser, which holds the session cookie itself, the client never sees the token: <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SessionToken> is `null` and the callback is never called (see [In the Browser](../concepts/client-sessions.md#in-the-browser)).

## Child Clients

A child client is created with the constructor that takes a parent. It shares the parent's session and serializer options, and by default its base address, request timeout, user agent, session cookie name, user ID precondition query name, user ID precondition and HTTP handler (see [Platform Behavior](#platform-behavior)). A child can add a path to the parent's base address, and values in it are escaped like values in request paths:

```csharp
public sealed class RepositoryClient : ApiClientBase
{
    // Requests of this client go to {parent's base address}/repos/{repositoryId}/.
    internal RepositoryClient(ApiClientBase parent, long repositoryId) : base(parent, $"repos/{repositoryId}/") { }

    public Task<List<IssueInfo>> GetIssuesAsync() => GetAsync<List<IssueInfo>>("issues");
}
```

A trailing slash is added to the path if it has none. Child clients can be nested, and each adds its path to its parent's base address. A path that leads outside the parent's base address makes the child throw an <xref:System.InvalidOperationException> when it builds a URL.

### User ID Preconditions

Services expect each request to state which user the client believes is signed in, and reject the request with <xref:Singulink.Net.Http.Api.UserChangedApiException> or <xref:Singulink.Net.Http.Api.UserRequiredApiException> when that does not match the session. This protects against a client acting for the wrong user after the session changed underneath it, for example on a shared device where a different user signed in.

A child client created with a user ID adds the precondition to the query string of every request and hub connection URL, and so do its own children:

```csharp
public sealed class UserApiClient : ApiClientBase
{
    // Every request of this client, and of its children, carries ?if-userId={userId}.
    internal UserApiClient(MyApiClient parent, int userId) : base(parent, userIdPrecondition: userId) { }

    public Task<List<DocumentInfo>> GetDocumentsAsync() => GetAsync<List<DocumentInfo>>("documents");

    public RepositoryClient GetRepository(long repositoryId) => new(this, repositoryId);
}
```

The user ID is formatted like a query string value, with the invariant culture, and the service compares it with the string form of its <xref:Singulink.Net.Http.Api.Service.ISessionToken.UserId?displayProperty=nameWithType>. A string is used as it is. A query string parameter of the same name in a request replaces the precondition, and one with a `null` value leaves it out.

Requests from a client without a user ID carry no precondition. The service accepts them on endpoints declared with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.OptionalUserIdPrecondition?displayProperty=nameWithType>, such as sign-in or "get current session", which are called before the user is known.

A request, streaming response, upload or hub connection that the service refuses because the session is another user's fails with a <xref:Singulink.Net.Http.Api.UserChangedApiException>. Its <xref:Singulink.Net.Http.Api.UserChangedApiException.ExpectedUserId> is the precondition as the client sent it, or `null` if there was none. The error that the service sends doesn't carry it, and doesn't say whose session the service found.

## Signing In and Restoring a Session

A client signs the user in through the app's sign-in endpoint, and creates the child client for the user with the user ID from its response. At startup, a client that was constructed with a stored session token restores the session, and so does a client in the browser, which holds the session cookie. It asks the service for the current session through an endpoint declared with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.OptionalUserIdPrecondition?displayProperty=nameWithType>, and creates the child client the same way:

```csharp
public sealed class MyApiClient : ApiClientBase
{
    // ...

    public UserApiClient? UserClient { get; private set; }

    public async Task SignInAsync(SignInCommand command)
    {
        var session = await PostAsync<CurrentSessionInfo>("sessions", command);
        UserClient = new UserApiClient(this, session.UserId);
        NotifySessionStarted();
    }

    public async Task RedeemSignInCodeAsync(RedeemSignInCodeCommand command, CancellationToken cancellationToken = default)
    {
        var session = await PostAsync<CurrentSessionInfo>("sessions/sign-in-code", command, cancellationToken);
        UserClient = new UserApiClient(this, session.UserId);
        NotifySessionStarted();
    }

    public async Task<bool> RestoreSessionAsync()
    {
        // Nothing to restore without a stored token, except in the browser, which holds the cookie.
        if (SessionToken is null && !OperatingSystem.IsBrowser())
            return false;

        try
        {
            var session = await GetAsync<CurrentSessionInfo>("sessions/current");
            UserClient = new UserApiClient(this, session.UserId);

            return true;
        }
        catch (UnauthorizedApiException ex) when (ex.ErrorCode == ApiErrorCodes.SignInRequired)
        {
            return false;
        }
    }

    protected override void OnSessionEnded() => UserClient = null;
}
```

Only an <xref:Singulink.Net.Http.Api.UnauthorizedApiException> with the `sign-in-required` error code (<xref:Singulink.Net.Http.Api.ApiErrorCodes.SignInRequired>) says that the request has no session. Other `401` errors, such as a rejected sign-in credential, leave the session as it is (see [Catching Errors on the Client](exception-handling.md#catching-errors-on-the-client)).

A sign-in that ends with a sign-in code, such as a passkey sign-in (see [Passkeys in Client Apps](passkeys-client.md#signing-in)) or a device link (see [Device Linking](sign-in-codes.md#device-linking)), redeems it with the standard <xref:Singulink.Net.Http.Api.DataContracts.RedeemSignInCodeCommand>. It creates the child client from the response, as `RedeemSignInCodeAsync` above does.

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> reports the new session to the hub connections that wait for one (see [Reporting a new session](../concepts/client-sessions.md#reporting-a-new-session)).

## Platform Behavior

The API client library supports .NET 10 and later, and .NET Framework 4.6.2 and later (through its .NET Standard 2.0 build). The same client class runs in desktop, mobile and browser apps on .NET 10, and in .NET Framework apps. Browser (WebAssembly) apps must target .NET 10 or later. The SignalR client library supports .NET 10 and later only.

> [!NOTE]
> Other runtimes that can load .NET Standard 2.0 libraries, such as .NET 8 and 9, get a build warning: they are not supported or tested.

All requests share one <xref:System.Net.Http.HttpClient> whose connections are periodically replaced so that DNS changes are picked up. How requests are sent depends on the platform:

| | Non-browser platforms | Browser platforms |
| --- | --- | --- |
| Cookie and user agent headers | Applied by the base class. | Left to the browser, and credentials are sent with each request. |
| Redirects | Not followed: a `3xx` response throws an <xref:Singulink.Net.Http.Api.ApiException> (see [Catching Errors on the Client](exception-handling.md#catching-errors-on-the-client)). | Followed by the browser. |

#### Reading responses to the end

The client reads the body of a response to the end before it disposes the response, for up to 5 seconds. It does this even for a request without a result, and for a streaming response after its end record or an error record. In the browser, disposing a response whose body wasn't read aborts its request, which the browser reports as a failed request.

In the browser, the client also reads the rest of a streaming response whose enumeration ends at an item, in the background (see [Streaming Responses](streaming-responses.md)). Chrome reports a response without a body, such as a `204`, as cancelled (`net::ERR_ABORTED`) in its network log unless the body is read in the task that receives the response, which the client can't do. Such a request succeeds, and Chrome writes no error for it to the console.

#### Client's own handler

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.HttpHandler> sends a client's requests through a handler of its own instead of the shared one. A derived client sets it in a constructor, and its child clients use it too. The handler receives each request with the session cookie and user agent headers that the client set, and its response is handled like the shared handler's, which doesn't follow redirects or handle cookies.

Hub connections don't use it. A test can answer the client's requests through it (see [Testing Your Service and Client](testing.md#clients-against-a-fake-or-failing-service)).

#### Runtime and compiler

A few details depend on the runtime or the compiler:

| Detail | Behavior |
| --- | --- |
| Interpolated paths | Built with <xref:Singulink.Net.Http.Api.Client.InternalServices.InterpolatedApiPathHandler>, which escapes their values, in C# 10 and later. Older compilers format them as strings first, with the current culture and without escaping. |
| `DateOnly` and `TimeOnly` values | Use the round-trip format. .NET Framework does not have these types. |
| A streaming response that ends without its terminal record | Throws <xref:System.Net.Http.HttpIOException> on .NET 10 and later, and <xref:System.IO.IOException> (its base class) on .NET Framework. Catch <xref:System.IO.IOException> to handle both. |

## Upgrading to 4.0

See [Upgrading to 4.0](../upgrading/upgrading-to-4.md#clients) for the changes to API clients.

## Next Steps

Continue with these related articles:

- [Reporting and Catching Errors](exception-handling.md) - Catching the typed exceptions thrown by requests.
- [Streaming Responses](streaming-responses.md) - Consuming streamed results.
- [SignalR Hubs](signalr-hubs.md) - Adding hub connections to a client.
- [Sessions on the Device](../concepts/client-sessions.md) - When the client takes a cookie and ends the session on the device.

</div>
