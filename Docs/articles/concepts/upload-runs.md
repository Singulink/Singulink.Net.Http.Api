<div class="article">

# How an Upload Runs

This article states how the handler of an upload runs: how it is started, cancelled and timed out, what its completions get, how errors and pings are sent, and the exact rules of direct uploads. [Receiving Uploads](../guides/uploads.md) shows how to write the handler.

## Running the Handler

The first completion request runs the handler. If the application is stopping, the request fails instead with `503` (`upload-server-stopping`) and a `Retry-After` of a second, so that the client completes the upload on another server or once the application has restarted.

#### Run's token

The handler's `CancellationToken` parameter and the request's `HttpContext.RequestAborted` are the run's token, which is not cancelled when the client disconnects. The completion request stays open until the handler has finished, so the handler's scoped services stay alive and its outcome is kept. The run's token is cancelled:

- when the upload is cancelled with `DELETE` (see [Cancelling an Upload](#cancelling-an-upload));
- when the handler has run for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout?displayProperty=nameWithType>;
- when the server loses the run's claim, such as when the store fails to renew it before its lease runs out;
- when the application stops.

#### Time limit

A handler that is still running a minute after its time limit is left to finish on its own, and its upload ends as interrupted. The completion requests get that outcome, and the request that runs the handler stays open until the handler has finished, so the handler's scoped services and its `HttpContext` stay alive.

## Cancelling an Upload

`DELETE {pattern}/uploads/{id}` answers as [Cancelling an upload](../guides/uploads.md#cancelling-an-upload) shows. This section states how the cancellation reaches the run.

#### Cancellation and run

The cancellation is written to the short-lived store before the upload's state is read, under this key, where `scope` is a hash of the endpoint and route values:

```text
httpapi:upload-cancel:{id}:{scope}:{userId}
```

A run reads it after it has claimed the upload and before it starts the handler. So either the cancellation finds the run and leaves the upload to it, or the run finds the cancellation and ends the upload without starting the handler.

That holds even for an upload that doesn't exist yet. The cancellation is written all the same. A request that creates the upload later, such as a direct upload that a proxy held until it had the whole body, still creates it, and its run then finds the cancellation.

#### How long a cancellation is kept

| Cancellation | Kept for |
| --- | --- |
| Of an upload that exists when it is made | <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout> and a minute. |
| Of an upload that doesn't exist when it is made | 2 minutes. A request that a proxy held arrives within seconds of the client's abort, and the short time bounds how much the cancellations of uploads that don't exist can fill the short-lived store. |

Two things remove a cancellation:

- The run that found the cancellation and ended the upload.
- A cancellation that deleted an upload whose handler wasn't running, unless the upload is no longer than the largest chunk. A direct upload of such an upload can still arrive, so its cancellation stays until it expires.

#### Failures of the short-lived store

When the short-lived store fails to write a cancellation, such as when the store can't be reached for a moment, the cancellation is answered with `503` (`upload-cancellation-unavailable`) and a `Retry-After` of 2 seconds. The toolkit's client retries it.

When a run's check for the cancellation fails before the handler starts, the handler is not started and the upload keeps all its chunks. The run's completion fails with the same error, and the client makes the completion again.

#### Reaching a running handler

| Store | The handler's token |
| --- | --- |
| Any | Cancelled at once on the server that answers the cancellation. |
| Shared (see [Directory Upload Store](directory-upload-store.md)) | The server that runs the handler reads the cancellation every <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CancelCheckInterval> (1 second by default) while the handler runs. A check that fails is logged and made again at the next interval. |
| Process-local | Every request for an upload reaches the process that keeps it, so no check is made. |

#### How a cancelled run ends

| Run whose token the cancellation cancelled | Ends |
| --- | --- |
| A handler that returned its result, or failed with an error that is its outcome | Finished: its outcome is stored and stands, and the completion requests get it. |
| Any of these: a handler that threw after its token was cancelled; a run that ended without an outcome after its token was cancelled, such as one whose handler's parameters couldn't be bound or whose handler failed with a `503`; a run that found the cancellation before the handler started | Cancelled: the upload is deleted, and the completion requests attached to the run end with `409` (`upload-cancelled`). A completion that waits for the run on another server finds the upload gone, and ends with `404` (`upload-not-found`), as later requests for the upload do. |
| A run whose upload another server deleted while the handler ran, such as for a cancellation that found its claim lapsed | Cancelled in the same way, once its next renewal of the claim finds the upload gone. |

If a handler hasn't stopped or finished 10 seconds after the cancellation cancelled its token, a warning is logged with the upload's ID, user and endpoint. No warning is logged for a handler whose upload another server deleted.

## Outcomes

The handler's outcome is its last item, or its single result, or its error. It is kept for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention> after the handler has finished, and the file is removed. The upload is then no longer open: it doesn't count toward the limits of open uploads, and the store keeps only its record and outcome.

Completion requests get the run as follows:

| Completion request | Gets |
| --- | --- |
| While the handler runs on the same server | The latest item, then the items that follow. A request whose client reads more than 16 items behind the handler skips the oldest of them. |
| While the handler runs on another server that shares the uploads | Ping records until the run has ended, and then its outcome. If its own server stops meanwhile, it fails with `503` (`upload-server-stopping`) and a `Retry-After` of a second. |
| After the run has ended | Its outcome: the last item and the end record, or the error. |

#### Interrupted runs and 503 runs

The handler runs at most once:

| Run | The upload |
| --- | --- |
| Stops before it finishes, because the application stopped, the server failed, or the handler ran past <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout> | Ends with a `500` with the error code `upload-interrupted` (<xref:Singulink.Net.Http.Api.UploadErrorCodes.Interrupted?displayProperty=nameWithType>), which is its outcome: the handler does not run again, and the client uploads the file again to retry. |
| The handler fails with a `503`, by throwing a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> or an exception that the app's <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> maps to a `503` | Keeps all its chunks instead, so the client's next completion request runs the handler again. |

## Errors

The handler reports errors by throwing an <xref:Singulink.Net.Http.Api.ApiException>, and they follow the streaming rules. Either way the client throws the same exception type:

| Error | Sent as |
| --- | --- |
| Before the stream's first record, such as from a handler that throws within the first ping interval | A regular error response. |
| After the first record | An error record. |

Other exceptions are mapped by the registered <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> once, as for any endpoint. An exception that the exception handler does not map, or fails to map, is logged once with a new reference ID. It becomes a `500` with that reference ID, which every completion request for the upload gets.

A request whose parameters cannot be bound, such as a header value of the wrong type, fails without running the handler and leaves the upload with all its chunks.

## Pings

While the handler produces nothing, the completion stream sends a ping record every <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CompletionPingInterval> (10 seconds by default), or at the interval of a <xref:Singulink.Net.Http.Api.Service.KeepAlivePingAttribute> on the handler. The first ping starts the response. Proxies that end a response that sends nothing for a while, such as Cloudflare after 125 seconds, therefore leave a completion open for as long as the handler runs.

> [!CAUTION]
> The toolkit's client repeats a completion that sends nothing for the client's completion idle timeout, 60 seconds by default, so a longer ping interval makes it repeat completions while the handler runs.

## Direct Uploads

`POST {pattern}/uploads/direct` uploads a file directly, in one request, with the file as the body. It takes the same values as a creation, but in an `Upload-Creation` header instead of a JSON body. It also takes the app's query string, which the validator and the handler bind. So a direct upload and a creation of the same file with the same ID are the same upload. The `Content-Type` of the request isn't read, and the `chunkSize` of the creation isn't used:

| Header | What it holds |
| --- | --- |
| `Upload-Creation` | The JSON of a creation, as the body of `POST {pattern}/uploads` has it, in UTF-8, base64url-encoded with or without padding, of up to 8 KiB. A longer one fails with `431` (`upload-creation-header-too-large`). |
| `Content-Length` | The file's length, if the request has one, which must be the `length` of the creation. A body sent with chunked transfer encoding has none. |

#### What the request does

1. It creates the upload, with the checks, the validator and the limits of a creation, before it stores the body. So a rejected upload is answered without storing the file, after its body has arrived (see [Request Size Limits](upload-limits.md#request-size-limits)).
2. It stores the body as the upload's one chunk.
3. It completes the upload. The response is the completion's [streaming response](streaming-format.md). Its status is `201 Created`, or `200 OK` for a request made again that got the upload of an earlier one, and its `Location` header has the upload's path, `{pattern}/uploads/{id}`. It starts with a ping record.

From then on the upload is one in chunks: a client whose response breaks off makes the completion request at that path, which attaches to the run or gets its outcome, and the status, chunk and abort requests work as for any upload.

#### Too large

| File | Fails with |
| --- | --- |
| Longer than the largest chunk size of the service (<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkSize>, within the store's) | `413` (`upload-direct-too-large`), and is uploaded in chunks. |
| Longer than the endpoint allows | `413` (`upload-too-large`), as its creation does. |

#### Requests made again

| Request with the ID of | Does |
| --- | --- |
| An upload that receives its file | Stores its own body as the chunk again. |
| An upload whose handler runs | Reads its body without storing it, and attaches to the run. |
| An upload whose handler has finished | Gets the outcome. |
| An upload in chunks, which the toolkit's client doesn't make | Reads its body without storing it, and its response ends with `409` (`upload-incomplete`) while chunks are missing. |

Two failures leave the upload as a chunk that fails does: a body that fails, such as that of a client that disconnects, and a client that is gone before the run starts. The upload then goes on as any other:

- A request made again with the ID joins it.
- A client completes it at its path.
- The toolkit's client cancels it by its ID when the upload is cancelled.
- Otherwise it expires like any other upload.

The request timeouts middleware gives the request no timeout, as it gives the chunk and completion requests none.

## Further Reading

These articles cover the related topics in more depth:

- [Receiving Uploads](../guides/uploads.md) - Upload endpoints, validators and handlers.
- [Upload Format](upload-format.md) - The requests and responses of the protocol.

</div>
