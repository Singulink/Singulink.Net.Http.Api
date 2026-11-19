<div class="article">

# Testing Your Service and Client

This guide gathers the toolkit's helpers for tests. Most are in the `Singulink.Net.Http.Api.Service.Testing` package, and the rest are in the client:

| Helper | Tests | Package |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Service.Testing.TestSessionContext`1> | Endpoints that take a session context. | `Singulink.Net.Http.Api.Service.Testing` |
| <xref:Singulink.Net.Http.Api.Service.Testing.SoftwareAuthenticator> | Passkey ceremonies. | `Singulink.Net.Http.Api.Service.Testing` |
| <xref:Singulink.Net.Http.Api.Service.Testing.TestUploadedFile> | Upload handlers. | `Singulink.Net.Http.Api.Service.Testing` |
| <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler> | Clients against a failing service. | `Singulink.Net.Http.Api.Service.Testing` |
| <xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract> | Upload stores of the app's own. | `Singulink.Net.Http.Api.Service.Testing` |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.HttpHandler> and <xref:Singulink.Net.Http.Api.Client.ApiErrorResponse.Create*?displayProperty=nameWithType> | Clients against a fake service. | `Singulink.Net.Http.Api.Client` |

## Endpoints That Take a Session

<xref:Singulink.Net.Http.Api.Service.Testing.TestSessionContext`1> is a session context without a request or a session store. It holds the token of a session, or none. It checks the origin and the user ID precondition as session handling does, and its sign-in calls the function with a <xref:Singulink.Net.Http.Api.Service.SignInInfo> for the configured expiries:

```csharp
// A request without a session. A context created with a token is a request of that session.
var sessionContext = new TestSessionContext<SessionToken>();

// The sign-in endpoint of Implementing Sessions, called directly.
var session = await SessionEndpoints.SignInAsync(command, sessionContext, db);

// The token that the function returned, and the SignInInfo that it received.
var token = sessionContext.Token;
var signIn = sessionContext.LastSignIn;
```

<xref:Singulink.Net.Http.Api.Service.SignInInfo> has a public constructor, so a session creation function can also be called with one in a test.

## Passkey Ceremonies

<xref:Singulink.Net.Http.Api.Service.Testing.SoftwareAuthenticator> answers ceremonies as a browser with one passkey would: <xref:Singulink.Net.Http.Api.Service.Testing.SoftwareAuthenticator.Create*> takes the options JSON of a registration and returns the credential JSON, and <xref:Singulink.Net.Http.Api.Service.Testing.SoftwareAuthenticator.Get*> does the same for a sign-in or a verification:

```csharp
// The origin of the page that the browser would run the ceremony on.
using var authenticator = new SoftwareAuthenticator("https://app.example.com");

var ceremony = await passkeys.BeginRegistrationAsync(new PasskeyUser("42", "alex@example.com", "Alex Smith"));
var registered = await passkeys.FinishRegistrationAsync("42", ceremony.Id, authenticator.Create(ceremony.OptionsJson));
```

Its properties set what the passkey reports, such as its signature counter, its backup flags and whether the user was verified. <xref:Singulink.Net.Http.Api.Service.Passkeys.VerifiedPasskey> and <xref:Singulink.Net.Http.Api.Service.Passkeys.RegisteredPasskey> have public constructors, so code that takes them can also be called without a ceremony.

## Upload Handlers

<xref:Singulink.Net.Http.Api.Service.Testing.TestUploadedFile> is an uploaded file with its content in a temporary file, so a handler can be called directly. <xref:Singulink.Net.Http.Api.Service.Testing.TestUploadedFile.Create*?displayProperty=nameWithType> creates one, with a command or without:

```csharp
// The temporary file is deleted when the file is disposed, unless the handler moved it.
using var file = TestUploadedFile.Create(File.ReadAllBytes("sample.pdf"), "sample.pdf", "application/pdf");

await foreach (var result in FileEndpoints.UploadFileAsync(5, file, token, db, store, CancellationToken.None))
    results.Add(result);
```

<xref:Singulink.Net.Http.Api.Service.Uploads.UploadRequest> has a public constructor, so a validator can be called in a test with one.

## Clients Against a Fake or Failing Service

#### Fake service

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.HttpHandler> sends a client's requests through a handler of its own (see [Client's own handler](api-clients.md#clients-own-handler)). <xref:Singulink.Net.Http.Api.Client.ApiErrorResponse.Create*?displayProperty=nameWithType> creates a response in the toolkit's error format, which the client throws as the exception it was created from:

```csharp
public sealed class MyApiClient : ApiClientBase
{
    // ...

    internal MyApiClient(HttpMessageHandler handler) : base(AppSerializerContext.Default) => HttpHandler = handler;
}

// A handler of the test's own, which answers each request with a function.
sealed class DelegateHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
{
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        Task.FromResult(respond(request));
}
```

```csharp
// A handler that answers every request with a 404 in the toolkit's format: the client's requests throw NotFoundApiException.
var client = new MyApiClient(new DelegateHandler(request => ApiErrorResponse.Create(new NotFoundApiException("The document does not exist."))));
```

#### Failing service

<xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler> is a message handler that does any of these to chosen requests:

| Method | Does |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler.FailBeforeSending*> | Fails the request before it reaches the service. |
| <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler.FailAfterSending*> | Fails the request after it reached the service. |
| <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler.Respond*> | Answers the request with a response of the test's own. |
| <xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler.CutResponseAfter*> | Cuts off a streaming response after a number of records. |

It records the method, URI and content range of each request it receives (<xref:Singulink.Net.Http.Api.Service.Testing.FaultInjectionHandler.Requests>). When a client's handler is a fault injection handler that wraps a test server's handler, the client runs the upload protocol against the app's endpoints, with its retries and the recovery of completion streams, without a network.

## Turning Rate Limits Off

To turn the limits off for automated tests that make many requests from one address, set `RateLimits:Enabled` to `false`, for example with the environment variable `RateLimits__Enabled=false`, when the limits are bound from that section (see [Settings from configuration](rate-limiting.md#settings-from-configuration)).

## Upload Stores

<xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract> checks that an upload store of the app's own keeps the guarantees that the service requires of a store (see [Checking a Store](upload-stores.md#checking-a-store)).

</div>
