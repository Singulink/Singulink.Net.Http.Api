<div class="article">

# Reporting and Catching Errors

Errors travel between service and client as typed exceptions. This guide covers throwing them on the service, mapping unexpected exceptions with a handler, and catching them on the client.

### Exception hierarchy

<xref:Singulink.Net.Http.Api.ApiException> carries an HTTP status code, a message intended for the user, and an optional <xref:Singulink.Net.Http.Api.ApiException.ErrorCode> for clients that need to react to specific conditions programmatically. Derived types exist for the statuses the conventions use:

| Exception | Status | Meaning |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.BadRequestApiException> | 400 | Malformed request. |
| <xref:Singulink.Net.Http.Api.UnauthorizedApiException> | 401 | Not signed in, or credentials rejected. |
| <xref:Singulink.Net.Http.Api.ForbiddenApiException> | 403 | Signed in but not permitted, or blocked cross-origin request. |
| <xref:Singulink.Net.Http.Api.NotFoundApiException> | 404 | The resource does not exist (or is hidden from the user). |
| <xref:Singulink.Net.Http.Api.ConflictApiException> | 409 | The request conflicts with the current state of the resource. |
| <xref:Singulink.Net.Http.Api.UserChangedApiException> | 412 | The user ID precondition does not match the session user. |
| <xref:Singulink.Net.Http.Api.ContentTooLargeApiException> | 413 | The request content is larger than the service accepts. |
| <xref:Singulink.Net.Http.Api.UnsupportedMediaTypeApiException> | 415 | The request content type is not supported. |
| <xref:Singulink.Net.Http.Api.ValidationApiException> | 422 | Input failed validation. |
| <xref:Singulink.Net.Http.Api.UserRequiredApiException> | 428 | The user ID precondition is missing. |
| <xref:Singulink.Net.Http.Api.TooManyRequestsApiException> | 429 | The client sent too many requests or attempts. |
| <xref:Singulink.Net.Http.Api.HeadersTooLargeApiException> | 431 | A request header, or the headers together, are larger than the service accepts. |
| <xref:Singulink.Net.Http.Api.ServerErrorApiException> | 500 | Unexpected failure, reported with a reference ID. |
| <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> | 503 | The service cannot handle requests at the moment. |

Any other status is reported as the base <xref:Singulink.Net.Http.Api.ApiException> with the status code set. The wire format is described in [Error Response Format](../concepts/error-format.md).

## Throwing Errors on the Service

An endpoint reports an error by throwing the exception for its status. The message is sent to the client verbatim:

```csharp
if (!await HasPermissionAsync(token.UserId, document))
    throw new ForbiddenApiException("You do not have permission to edit this document.");
```

<xref:Singulink.Net.Http.Api.ApiException.ErrorCode> tells apart cases with the same status. Error codes consist of ASCII letters, digits, hyphens and underscores:

```csharp
throw new UnauthorizedApiException("Please confirm your email address before signing in.") {
    ErrorCode = "email-confirmation-required",
};
```

<xref:Singulink.Net.Http.Api.ApiException.RetryAfter> tells the client how long to wait before making the request again. It is sent in whole seconds, rounded up, in two places: the `Retry-After` header, and the errors of streaming responses and hubs (see [Error Response Format](../concepts/error-format.md)):

```csharp
// Sent as "Retry-After: 300".
throw new TooManyRequestsApiException("Too many attempts. Please try again in a few minutes.") {
    RetryAfter = TimeSpan.FromMinutes(5),
};
```

#### Where exceptions are caught

<xref:Singulink.Net.Http.Api.Service.ApiExceptionMiddleware>, installed by <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseApiResponseHandling*>, catches exceptions from endpoints and writes the error response. Exceptions thrown after a streaming response has started are reported inside the stream instead; see [Streaming Responses](streaming-responses.md).

When the client has aborted the request before the response started, nobody can receive a response:

| Exception | What happens |
| --- | --- |
| An <xref:System.OperationCanceledException> or <xref:System.IO.IOException> (which includes <xref:Microsoft.AspNetCore.Http.BadHttpRequestException>) | It propagates as it is, without the <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> being called, and the server doesn't log it as an error. |
| Any other exception that resolves to an API error, through the handler if one is registered: an <xref:Singulink.Net.Http.Api.ApiException>, or one that the handler or the built-in mappings map to one | It ends the request without a response, and neither the middleware nor the server logs it. The handler itself can, as the default handler does for an unexpected exception. |
| The rest | They propagate to the server, which logs them. |

<xref:Singulink.Net.Http.Api.Service.HttpResponseExtensions.WriteApiErrorAsync*> writes an <xref:Singulink.Net.Http.Api.ApiException> to a response in the same format, `Retry-After` header included, without throwing it. The toolkit's [rate limit](rate-limiting.md) rejections and its [Cloudflare](cloudflare.md) middleware write their errors with it.

## Mapping Exceptions with a Handler

An <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> decides how every exception is reported. The middleware, streaming responses and the SignalR hub filter all consult it, so one implementation gives consistent behavior everywhere. With no handler registered:

- <xref:Singulink.Net.Http.Api.ApiException> instances are reported as-is.
- Requests that could not be read are reported as described in [Requests That Cannot Be Read](#requests-that-cannot-be-read).
- Anything else propagates through the pipeline.

<xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler> is a handler with this behavior:

| Exception | Reported |
| --- | --- |
| An <xref:Singulink.Net.Http.Api.ApiException> | As <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.MapApiExceptionAsync*> returns it, unchanged by default. |
| Another exception | As <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.MapAsync*> maps it, so an application can map its own types. |
| A `BadHttpRequestException`, thrown for a request that could not be read | With its status code (see [Requests That Cannot Be Read](#requests-that-cannot-be-read)). |
| Anything still unmapped | As unexpected: a reference ID is generated, the exception is logged through <xref:Microsoft.Extensions.Logging.ILogger> with the request method, path and reference ID as structured properties, and a <xref:Singulink.Net.Http.Api.ServerErrorApiException> whose message includes the reference ID is reported. The original exception is attached as the inner exception. |
| Anything still unmapped, in the Development environment | Not reported: unexpected exceptions propagate instead, so the developer exception page can display them. |

Register the default behavior with <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiExceptionHandler*>, or derive from the base class to add mappings:

```csharp
public sealed class AppExceptionHandler(ILogger<AppExceptionHandler> logger, IHostEnvironment environment)
    : ApiExceptionHandler(logger, environment)
{
    // The app's own validation exception becomes a 422.
    protected override ValueTask<ApiException?> MapAsync(HttpContext httpContext, Exception exception)
    {
        return new(exception is ValidationException ex ? new ValidationApiException(string.Join("\n", ex.Errors)) : null);
    }

    protected override string CreateServerErrorMessage(Guid referenceId) =>
        $"Something went wrong on our end. Please contact support and quote reference {referenceId}.";
}
```

```csharp
services.AddApiExceptionHandler<AppExceptionHandler>();
```

#### Rewording errors

An override of <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.MapApiExceptionAsync*> rewords an <xref:Singulink.Net.Http.Api.ApiException> by its error code and returns any other as it is. <xref:Singulink.Net.Http.Api.ApiException.WithMessage*> copies an exception with another message:

```csharp
protected override ValueTask<ApiException> MapApiExceptionAsync(HttpContext httpContext, ApiException exception) => new(exception.ErrorCode switch {
    "document-locked" => exception.WithMessage("Someone else is editing this document."),
    _ => exception,
});
```

| The copy of <xref:Singulink.Net.Http.Api.ApiException.WithMessage*> | |
| --- | --- |
| Keeps | The status code, the error code, the `Retry-After`, the reference ID, the error content, the location, the data and the inner exception. |
| Is of | The toolkit's exception type for the status code, even when the exception is of a type derived from it. The members of the derived type are not kept. |
| Doesn't keep | The stack trace (it has none), `HResult`, `HelpLink` or `Source`. |

The toolkit's client acts on the status code, the error code and the `Retry-After` of the toolkit's errors. For example, when the completion of an upload fails with `upload-incomplete`, the client sends the missing chunks. When an exception is reported without them, the client handles it as one without a code.

<xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.HandleUnexpectedAsync*>, <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.LogUnexpected*> and <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.PropagateUnexpectedExceptions> are virtual too. An app can also implement <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> itself.

## Requests That Cannot Be Read

ASP.NET Core rejects requests that a minimal API endpoint cannot read: a malformed JSON body, a value of the wrong type, a missing or unreadable route or query value, or an unsupported content type. By default it answers such a request with an empty `400` or `415` response in production and shows the developer exception page in development, so a client would get an error without a message.

Which properties a body must have and which can be `null` is up to the app's JSON options:

| Missing or `null` value | Rejected |
| --- | --- |
| A missing `required` property | Always. |
| A missing constructor parameter | Only with `RespectRequiredConstructorParameters`. |
| A `null` for a property that is not nullable | Only with `RespectNullableAnnotations`. |

<xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiJson*> turns both on, and makes required members that are nullable optional (see [JSON Serialization](json-serialization.md)).

#### Reporting them as API errors

<xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiExceptionHandler*> configures `RouteHandlerOptions.ThrowOnBadRequest` to be `true`. Endpoints then throw a `BadHttpRequestException` for these requests in every environment, and the middleware reports it with its status code and a message:

```text
HTTP/1.1 400 Bad Request
Content-Type: text/plain

The request is not valid. Path: $.count | LineNumber: 0 | BytePositionInLine: 42.
```

ASP.NET Core's and System.Text.Json's messages name the service's types, so the message depends on the environment:

| Environment | Message |
| --- | --- |
| Outside Development | A general one for the status: "The request is not valid.", "The request is too large." or "The request was not received in time.". For an error in JSON it is followed by the location that System.Text.Json gives, as above. A `415` names the request's content type instead, as in `The request content type "text/plain" is not supported.`, or says that the request has none. |
| Development | ASP.NET Core's, followed by System.Text.Json's for an error in JSON. |

A <xref:Singulink.Net.Http.Api.BadRequestApiException> that an endpoint throws keeps its message. The original exception is kept as the inner exception. The messages are written for developers: <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.MapAsync*> can map `BadHttpRequestException` to other wording.

#### On the client

The client throws such an error as the exception type for its status:

| Status | Exception |
| --- | --- |
| `400` | <xref:Singulink.Net.Http.Api.BadRequestApiException>. |
| `413` | <xref:Singulink.Net.Http.Api.ContentTooLargeApiException>. |
| `415` | <xref:Singulink.Net.Http.Api.UnsupportedMediaTypeApiException>. |
| Other statuses that ASP.NET Core reports, such as `408` for a request body that arrives too slowly | Passed through and thrown as the base <xref:Singulink.Net.Http.Api.ApiException>. |

Two requests that ASP.NET Core rejects with an empty response rather than an exception are reported in the same format: a body over the request size limit (`413`) and a content type that the endpoint does not accept (`415`).

#### Order of the options

Options configurations run in the order they are registered. So when the service configures the option itself after <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiExceptionHandler*>, its setting applies, and when it does so before the call, the call overrides it. A service that sets it to `false` after the call keeps ASP.NET Core's empty responses. A service without a handler gets the same reports by setting it to `true` itself:

```csharp
services.Configure<RouteHandlerOptions>(options => options.ThrowOnBadRequest = true);
```

## Catching Errors on the Client

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendAsync*?displayProperty=nameWithType> throws the exception type that matches the response status, with the message and error code from the response. On any error response that has them, it sets:

| Property | From |
| --- | --- |
| <xref:Singulink.Net.Http.Api.ApiException.RetryAfter> | The response's `Retry-After` header, as a number of seconds or an HTTP date. |
| <xref:Singulink.Net.Http.Api.ApiException.ReferenceId> | Its `Reference-Id` header, such as the ID that the service's exception handler logged an unexpected exception with (see [Error Response Format](../concepts/error-format.md)). |

Calling code can catch the types it acts on, such as here for a sign-in:

```csharp
try
{
    await client.SignInAsync(command);
}
catch (UnauthorizedApiException ex) when (ex.ErrorCode == ErrorCodes.EmailConfirmationRequired)
{
    OfferToResendConfirmation();
}
catch (UnauthorizedApiException ex)
{
    ShowError(ex.Message);
}
catch (ServerErrorApiException ex)
{
    ShowError(ex.Message, ex.ReferenceId);
}
```

#### Errors that concern the session

These errors concern the session rather than the request:

| Error | Means |
| --- | --- |
| <xref:Singulink.Net.Http.Api.UnauthorizedApiException> with the `sign-in-required` error code (<xref:Singulink.Net.Http.Api.ApiErrorCodes.SignInRequired>) | The request has no session: it ended (expired, signed out elsewhere, or invalidated), or there was none. By the time the exception is thrown, the client has already ended the session on the device. That holds for requests, streaming responses and hub connections alike, unless the token has changed since the request or connection used it (see [Sessions on the Device](../concepts/client-sessions.md#when-the-session-ends-on-the-device)). |
| Other `401` errors, such as a rejected sign-in credential | The session stays as it is. The exception is a `401` that the session store throws to end a session (see [Ending Sessions](session-handling.md#ending-sessions)): its response clears the cookie, which ends the session on the device. |
| <xref:Singulink.Net.Http.Api.UserChangedApiException> | The user the client made the request for is not the session's user. Its <xref:Singulink.Net.Http.Api.UserChangedApiException.ExpectedUserId> is the user ID precondition of the request or hub connection, that is, the user it was made for. The client sets it from what it sent, since the error doesn't say whose session the service found. |
| <xref:Singulink.Net.Http.Api.UserRequiredApiException> | The request didn't say which user it was made for. |

A hub connection or a streaming response that has started can't clear the cookie. And an error that the store throws there has the store's error code, if any, rather than `sign-in-required`. So in that case the session stays on the device until a later request finds it ended.

#### Transient failures

<xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*?displayProperty=nameWithType> tells whether a request or hub connection failed because the service could not be reached or could not answer for the moment, so that making it again may work:

```csharp
try
{
    await client.SaveDocumentAsync(document);
}
catch (Exception ex) when (ApiFailures.IsTransient(ex))
{
    if (await AskToRetryAsync("The service could not be reached."))
        await client.SaveDocumentAsync(document);
}
```

| Transient | Not transient |
| --- | --- |
| The request could not be sent, or its response could not be read in full. | A `408` (Request Timeout), which ASP.NET Core sends for a request body that arrives too slowly. |
| It timed out. | A `429` (Too Many Requests), whose <xref:Singulink.Net.Http.Api.ApiException.RetryAfter> says how long to wait. |
| A hub connection's WebSocket could not connect. | Any other error. |
| The service answered with a `503`. | |
| A gateway in front of it, such as a reverse proxy or Cloudflare, answered with a `502`, `504` or `520` to `524` without an error code. | |

In the browser, a request that cannot reach the service throws an <xref:System.Net.Http.HttpRequestException> whose message is the browser's, such as "TypeError: Failed to fetch".

#### Responses not in the toolkit's format

Error responses that are not in the toolkit's format (for example a proxy error page) surface as the exception type for their status, such as a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> for a `503`. Their message names the status, here "The service returned an error (503 Service Unavailable).", and the raw body is available through <xref:Singulink.Net.Http.Api.ApiException.ErrorContent>.

Clients don't follow redirects, except on browser platforms, so a `3xx` response is thrown the same way, as an <xref:Singulink.Net.Http.Api.ApiException>. The message of a redirect names the scheme, host, port and path of the address it leads to, and <xref:Singulink.Net.Http.Api.ApiException.Location> has the whole address, query included.

## Error Codes

The errors that the toolkit reports itself carry an error code, from the constants of <xref:Singulink.Net.Http.Api.ApiErrorCodes>, <xref:Singulink.Net.Http.Api.SignInErrorCodes>, <xref:Singulink.Net.Http.Api.PasskeyErrorCodes> and <xref:Singulink.Net.Http.Api.UploadErrorCodes>. [Error Codes](../concepts/error-codes.md) lists every code, its status and when it is reported.

## Next Steps

Continue with these related articles:

- [Error Codes](../concepts/error-codes.md) - Every error code of the toolkit.
- [Error Response Format](../concepts/error-format.md) - The wire format for regular, streaming and hub errors.
- [Streaming Responses](streaming-responses.md) - How errors are reported after a stream has started.

</div>
