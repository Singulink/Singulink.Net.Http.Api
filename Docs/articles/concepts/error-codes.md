<div class="article">

# Error Codes

This article lists the error codes of the errors that the toolkit reports itself, on the service and in the client. [Reporting and Catching Errors](../guides/exception-handling.md) shows how to throw and catch errors.

## Reading a Code

The errors that the toolkit reports itself carry an error code. The codes are constants of these classes in the shared `Singulink.Net.Http.Api` package, which clients reference too:

| Class | Codes |
| --- | --- |
| <xref:Singulink.Net.Http.Api.ApiErrorCodes> | Sessions, origins, rate limits, the short-lived store and Cloudflare forwarding (see [Session and Request Codes](#session-and-request-codes)), and idempotency keys (see [Idempotency Key Codes](#idempotency-key-codes)). |
| <xref:Singulink.Net.Http.Api.SignInErrorCodes> | Sign-in codes, PKCE and device links (see [Sign-In Codes](#sign-in-codes)). |
| <xref:Singulink.Net.Http.Api.PasskeyErrorCodes> | Passkey ceremonies (see [Passkey Codes](#passkey-codes)). |
| <xref:Singulink.Net.Http.Api.UploadErrorCodes> | Chunked uploads (see [Upload Codes](#upload-codes)). |

Where the code is on the wire depends on the response:

| Response | Code |
| --- | --- |
| A regular error response | In brackets before the message, with `format=error-code` in the content type. |
| An error record of a streaming response | In the `code` property. |
| A hub error | In brackets after the status. |

[Error Response Format](error-format.md) has the details. The client sets <xref:Singulink.Net.Http.Api.ApiException.ErrorCode> from it.

```csharp
try
{
    await client.GetDocumentAsync(42);
}
catch (UnauthorizedApiException ex) when (ex.ErrorCode == ApiErrorCodes.SignInRequired)
{
    // The request has no session.
}
```

## Session and Request Codes

| Error code | Constant | Status | Reported when |
| --- | --- | --- | --- |
| `sign-in-required` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.SignInRequired> | 401 | A required session token is read, for example for a session token parameter that is not nullable, and the request has no valid session. |
| `origin-blocked` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.OriginBlocked> | 403 | The session is accessed from an origin that is not allowed. |
| `user-agent-required` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.UserAgentRequired> | 400 | The session needs the device, to sign in or to validate the session, and the request has no `User-Agent` header or an empty one. |
| `rate-limited` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.RateLimited> | 429 | A rate limit rejected the request (see [Rate Limiting](../guides/rate-limiting.md#rejection-responses)). |
| `short-lived-store-full` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.ShortLivedStoreFull> | 503 | The memory short-lived store has no room for the state the request needs (see [Memory store's size](../guides/short-lived-store.md#memory-stores-size)). |
| `cloudflare-ranges-unavailable` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.CloudflareRangesUnavailable> | 503 | The Cloudflare forwarding middleware refuses the request because Cloudflare's IP ranges are not loaded yet (see [Requests before the ranges are available](../guides/cloudflare.md#requests-before-the-ranges-are-available)). |

## Idempotency Key Codes

The codes of [idempotency keys](../guides/idempotency-keys.md), in <xref:Singulink.Net.Http.Api.ApiErrorCodes>:

| Error code | Constant | Status | Reported when |
| --- | --- | --- | --- |
| `idempotency-key-invalid` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.IdempotencyKeyInvalid> | 400 | The request's `Idempotency-Key` header holds more than one key, an empty key, or a key of more than 255 characters or with characters other than printable ASCII. |
| `idempotency-key-mismatch` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.IdempotencyKeyMismatch> | 422 | The key was used for another request of the same requester: one with another method, path, query or body. |
| `idempotency-key-in-progress` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.IdempotencyKeyInProgress> | 409 | The first request with the key was still running when the request stopped waiting for it. It has a `Retry-After` of a second, and <xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*?displayProperty=nameWithType> is `true` for it. |
| `idempotency-key-response-too-large` | <xref:Singulink.Net.Http.Api.ApiErrorCodes.IdempotencyKeyResponseTooLarge> | 409 | The first request with the key finished, but its response was larger than the service remembers, so it can't be given again. |

## Sign-In Codes

| Error code | Constant | Status | Reported when |
| --- | --- | --- | --- |
| `sign-in-code-invalid` | <xref:Singulink.Net.Http.Api.SignInErrorCodes.SignInCodeInvalid> | 401 | A sign-in code is unknown, expired or used up, or its verifier is wrong (see [Sign-In Codes](../guides/sign-in-codes.md#sign-in-codes)). |
| `code-challenge-invalid` | <xref:Singulink.Net.Http.Api.SignInErrorCodes.CodeChallengeInvalid> | 400 | A PKCE code challenge is missing or malformed, or a passkey sign-in begins without one while one is required. |
| `device-link-too-many-wrong-codes` | <xref:Singulink.Net.Http.Api.SignInErrorCodes.DeviceLinkTooManyWrongCodes> | 429 | A user entered too many wrong device link codes (see [Device Linking](../guides/sign-in-codes.md#device-linking)). |
| `device-link-expired` | <xref:Singulink.Net.Http.Api.SignInErrorCodes.DeviceLinkExpired> | 401 | A new device checks the status of a device link that is unknown or expired, or with a wrong poll secret (see [Device Linking](../guides/sign-in-codes.md#device-linking)). |

## Passkey Codes

| Error code | Constant | Status | Reported when |
| --- | --- | --- | --- |
| `passkey-ceremony-expired` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.CeremonyExpired> | 401 or 422 | A passkey ceremony is unknown, expired, already finished or for someone else (see [Errors](../guides/passkeys.md#errors)). |
| `passkey-code-verifier-mismatch` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.CodeVerifierMismatch> | 401 | A passkey sign-in finishes without the code verifier that matches its code challenge. |
| `passkey-none` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.NoPasskeys> | 401 or 409 | A passkey sign-in or verification begins for a user who has no passkeys. |
| `passkey-not-registered` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.NotRegistered> | 401 or 422 | The passkey is not registered. |
| `passkey-wrong-account` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.WrongAccount> | 401 or 422 | The passkey is registered to a different user than the one a sign-in or verification is for. |
| `passkey-verification-failed` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.VerificationFailed> | 401 or 422 | A credential fails verification. |
| `passkey-already-registered` | <xref:Singulink.Net.Http.Api.PasskeyErrorCodes.AlreadyRegistered> | 409 | A new passkey is already registered. |

#### Status by ceremony

| Ceremony | Status of a passkey error |
| --- | --- |
| A sign-in | `401`. |
| A verification or registration, which runs in a signed-in session | `422`. |
| A verification for a user without passkeys, and a passkey that is already registered | `409`. |

## Upload Codes

[Upload Format](upload-format.md#errors) lists the requests that each of these is reported for.

| Error code | Constant | Status | Reported when |
| --- | --- | --- | --- |
| `upload-invalid` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Invalid> | 400 | The ID, file name, length, content type, chunk size, idempotency key or command of an upload's creation or direct upload is not valid, or the command is missing where the endpoint requires one (see [Receiving Uploads](../guides/uploads.md)). |
| `upload-creation-unreadable` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CreationUnreadable> | 400 | The body of an upload's creation, or the `Upload-Creation` header of a direct upload, cannot be read as a creation: it is missing or not valid JSON, it is `null`, or it lacks a value that a creation requires or has one of the wrong type. |
| `upload-creation-not-json` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CreationNotJson> | 415 | The body of an upload's creation is not JSON, by its content type. |
| `upload-creation-too-large` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CreationTooLarge> | 413 | The body of an upload's creation is larger than 64 KiB, or than a smaller request size limit of the server. |
| `upload-creation-header-too-large` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CreationHeaderTooLarge> | 431 | The `Upload-Creation` header of a direct upload is larger than 8 KiB. |
| `upload-too-large` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.TooLarge> | 413 | An upload is larger than its endpoint's largest upload or <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> allows, or would need more chunks than the service allows at its largest chunk size. |
| `upload-exceeds-size-limit` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.ExceedsSizeLimit> | 413 | An upload is larger than the open uploads of a user can be together, so it can never be created. |
| `upload-direct-too-large` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.DirectTooLarge> | 413 | A direct upload, which uploads a file in one request, is larger than the largest chunk of the service, which is the most that one request can carry. The file can still be uploaded in chunks. |
| `upload-limit-reached` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.LimitReached> | 429 | A user who creates an upload already has the most open uploads that the service allows. With a `Retry-After` of a second. |
| `upload-size-limit-reached` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.SizeLimitReached> | 429 | The open uploads of a user who creates an upload would together be longer than the service allows for a user. With a `Retry-After` of a second. |
| `upload-storage-full` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.StorageFull> | 503 | The open uploads have reached their total size limit, or the upload store has no room for a new upload. With a `Retry-After` header. |
| `upload-id-conflict` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.IdConflict> | 409 | The ID of an upload's creation is the ID of another upload of the user. |
| `upload-key-conflict` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.KeyConflict> | 409 | The idempotency key of a 4.x client's creation is the key of another upload of the user. |
| `upload-creation-pending` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CreationPending> | 503 | An upload of the user with the ID of a creation is still being removed. With a `Retry-After` of a second. |
| `upload-not-found` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.NotFound> | 404 | An upload is unknown, expired or cancelled, or belongs to another user, endpoint or route values. |
| `upload-chunk-invalid` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.ChunkInvalid> | 400 | A chunk's `Content-Range` is missing or does not cover exactly one chunk of its upload, or the chunk's body has another length than its `Content-Range`. Or the length of a direct upload's body differs from the length in its creation. |
| `upload-closed` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Closed> | 409 | A chunk arrives for an upload whose handler is running or has finished. |
| `upload-incomplete` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Incomplete> | 409 | An upload is completed while chunks of it are missing. The status lists them. |
| `upload-query-mismatch` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.QueryMismatch> | 409 | The completion of an upload has another query string than its creation, other than the user ID precondition. |
| `upload-server-stopping` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.ServerStopping> | 503 | The server that a completion reached is stopping, either while the completion waits for a handler that runs on another server, or before the completion starts the handler. With a `Retry-After` header. |
| `upload-store-unavailable` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.StoreUnavailable> | 503 | The upload store failed, such as a share that the service could not reach for a moment. With a `Retry-After` header. |
| `upload-cancelled` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Cancelled> | 409 | An upload was cancelled while its handler ran, or before it started, and the handler didn't finish. Ends the completions attached to the run. The upload is removed. |
| `upload-finished` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Finished> | 409 | A cancellation is for an upload that has already finished, and whose outcome is kept. |
| `upload-cancellation-unavailable` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.CancellationUnavailable> | 503 | The cancellation of an upload could not be written or read in the uploads short-lived store, such as one that could not be reached for a moment. A completion's handler is not started. With a `Retry-After` of 2 seconds. |
| `upload-interrupted` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.Interrupted> | 500 | An upload's handler stopped before it finished, because the service stopped or failed, its server lost the claim of its run, or it ran past its time limit. This is the upload's final outcome. |
| `upload-outcome-unreadable` | <xref:Singulink.Net.Http.Api.UploadErrorCodes.OutcomeUnreadable> | 500 | An upload's stored outcome cannot be read, such as one that a server left partly written when it stopped while it stored it. This is the upload's final outcome. |

An interrupted upload is a `500`, which is not a transient failure (see <xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*?displayProperty=nameWithType>), since the upload's handler does not run again.

## Errors Without a Code

Other errors that the toolkit reports, such as a request that cannot be read or a user ID precondition that does not match, are told apart by their status and have no error code.

## Further Reading

These articles cover the related topics in more depth:

- [Reporting and Catching Errors](../guides/exception-handling.md) - Throwing, mapping and catching errors.
- [Error Response Format](error-format.md) - Where the code is on the wire.

</div>
