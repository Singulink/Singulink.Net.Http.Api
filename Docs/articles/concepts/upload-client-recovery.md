<div class="article">

# Client Retries and Recovery

This article states which failures the toolkit's client retries during an upload, how long it waits, when a direct upload falls back to chunks, how a completion is recovered, and how the client cancels and aborts an upload. [Uploading From Client Apps](../guides/uploads-client.md) shows how to upload a file.

## Which Failures Are Retried

A request that fails for one of these reasons is made again after a wait:

| Failure | Example |
| --- | --- |
| One that <xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*?displayProperty=nameWithType> counts as transient | A connection that failed, a timeout, a `503` or a gateway's `502`, `504` or `520` to `524`. |
| A `408` (Request Timeout) | The service sends it for a chunk that arrives too slowly. |
| A `429` (Too Many Requests) with a <xref:Singulink.Net.Http.Api.ApiException.RetryAfter>, to any request but a direct upload's | One from a rate limit, or a creation while the user has the most open uploads that the service allows (<xref:Singulink.Net.Http.Api.UploadErrorCodes.LimitReached>) or the largest total of their lengths (<xref:Singulink.Net.Http.Api.UploadErrorCodes.SizeLimitReached>). The service answers those with a `Retry-After` of a second, so the creation is made again once another upload of the user has ended. |

A `429` without a <xref:Singulink.Net.Http.Api.ApiException.RetryAfter> is thrown without a retry, except for a direct upload's (see [When a Direct Upload Falls Back to Chunks](#when-a-direct-upload-falls-back-to-chunks)).

## How Long the Client Waits

| Failure | Wait |
| --- | --- |
| With a <xref:Singulink.Net.Http.Api.ApiException.RetryAfter> | The retry time, raised by up to half at random. |
| Without one | 1 second after the first failure of the request, doubling up to 30 seconds, each reduced by up to half at random, so that clients that failed together don't come back together. |

Failures are retried until no request of the upload has succeeded for <xref:Singulink.Net.Http.Api.Client.UploadOptions.RetryTimeout>. A failure whose wait would end after that is thrown right away. The failure's retry time decides that, and the random part of the wait ends at the retry timeout.

#### Uploads that expire meanwhile

The service keeps an upload for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.IdleExpiry?displayProperty=nameWithType> after its last chunk, and for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.UnstartedExpiry?displayProperty=nameWithType> after its creation until it has a chunk, 15 minutes each by default. Reading the source isn't a request, so a source that takes longer than that to produce the next chunk finds its upload gone.

With a longer <xref:Singulink.Net.Http.Api.Client.UploadOptions.RetryTimeout> or <xref:System.Threading.Timeout.InfiniteTimeSpan?displayProperty=nameWithType>, a request made after the upload has expired fails with a `404` (`upload-not-found`), which is thrown.

## When a Direct Upload Falls Back to Chunks

While the service hasn't answered the request of a direct upload, the client makes it again with the same ID. So a request made again after its response was lost gets the upload that the first one created, and the handler runs once. Its body is sent again from the buffer it was read into. The chunk timeout (<xref:Singulink.Net.Http.Api.Client.UploadOptions.ChunkTimeout>) applies to the request until its response starts.

These answers make the client use the three requests instead, with the same ID:

| Answer | Example |
| --- | --- |
| A `4xx` that is not in the toolkit's error format, other than a `408`, which is retried | From a service without direct uploads, or from a server or a proxy in front of the service. |
| A `429` in any format, with or without a `Retry-After` | From a rate limit, or at a limit of the user's open uploads (`upload-limit-reached` or `upload-size-limit-reached`). |
| A `503` (`upload-storage-full`) | From a service at its limit of open uploads. |
| A `431` (Request Header Fields Too Large) in any format | |
| A success that is not the upload's stream | The page of a fallback route. |
| A `413` (`upload-direct-too-large`) | From a service whose largest chunk is smaller than the file. |
| A second failure without a response | A server closes the connection while the body is still being sent, after it has answered. |

After a `429` or a `503` (`upload-storage-full`), the file isn't sent again with each attempt. Instead the creation waits for a `Retry-After` that it gets, within the retry timeout, and the file is sent once the creation has got through. A rejection that holds for the three requests too is thrown from them, and here as well the creation waits for a `Retry-After` that it gets.

The client takes any other `4xx` in plain text to be in the toolkit's format, as a validator's message is, and throws it, even when a proxy answered with it.

#### After the fallback

The three requests have the same ID, so a creation can get the upload of an earlier attempt whose handler runs or has finished. The client then sends no more chunks once the service answers one with `409` (`upload-closed`), and the completion attaches to the run or gets its outcome.

The response of a direct upload starts with the upload's path, after which the upload goes on as one in chunks. When the response breaks off, or sends nothing for the completion idle timeout, the client makes the completion request at the upload's path. It sends the file as a chunk again if the service reports it missing.

## Recovering a Completion

The handler keeps running when the connection drops. When the completion's stream ends early, or sends nothing for <xref:Singulink.Net.Http.Api.Client.UploadOptions.CompletionIdleTimeout>, the completion is made again. It waits for the handler that is running instead of starting another, or returns its outcome if it has finished.

Its items then start again with the latest one that the handler produced, so <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> can yield the last item again. The time that the app takes with an item doesn't count as silence, and an item that arrives just as the stream is found silent is left to the completion that is made again. An override of <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendStreamingAsync*> that sends another request in place of the completion's doesn't change this.

#### Answers to a completion

| Answer | The client |
| --- | --- |
| `409` with <xref:Singulink.Net.Http.Api.UploadErrorCodes.Incomplete> | Reads the upload's status, reads and sends the chunks that it lists as missing, and completes the upload again, up to five times. |
| A handler that fails with a `503` (<xref:Singulink.Net.Http.Api.ServiceUnavailableApiException>) | Retries it like any other request, which runs the handler again. |
| `upload-server-stopping`, `upload-store-unavailable` or `upload-cancellation-unavailable` | Makes the completion again, even past the retry timeout, after a completion that waited with pings for a handler on another server. These errors say nothing about the handler. |
| <xref:Singulink.Net.Http.Api.UploadErrorCodes.Interrupted>, for a handler that was interrupted, such as by a restart of the service | Fails the upload for good. |

#### What counts as a success

When a completion's stream delivers items or pings and then breaks off, the completion counts as a success of the upload's requests, for the retry timeout and the waits, since the handler runs. A stream that ends with an error of the service, such as the handler's `503`, doesn't count, items or not, since the handler that runs again starts over. The exceptions are `upload-server-stopping`, `upload-store-unavailable` and `upload-cancellation-unavailable`, as above.

## Cancelling After the Handler May Have Started

How the client cancels an upload depends on whether a request that can start the handler was sent. That request is the direct upload's request or the completion's:

| When the upload is cancelled | The client |
| --- | --- |
| Before such a request was sent | No handler can run. The upload throws an <xref:System.OperationCanceledException> at once, while it is aborted in the background (see [Aborting](#aborting)). |
| After one was sent | Stops the request in progress at once, on every platform, such as a direct upload whose body is still being sent. Then sends `DELETE {path}/uploads/{id}` with the upload's ID, even when the service hasn't answered with the upload's path. |

Once a request that can start the handler was sent, a cancellation always takes the `DELETE`'s round trip, even after a direct upload that the service rejected or a completion that it answered with <xref:Singulink.Net.Http.Api.UploadErrorCodes.Incomplete>.

While the `DELETE` fails for a reason that may not last, the client makes it again after a wait, each time with a timeout of 10 seconds. It does so until the service answers it, for up to the retry timeout from the cancellation. After that it throws the `DELETE`'s failure.

#### Answers to the cancellation

| Answer | The upload |
| --- | --- |
| `204`: the service deleted the upload, or has none | No handler runs on it, and the upload throws an <xref:System.OperationCanceledException> at once. |
| `202`: the handler runs | The client makes the completion, as it would without the cancellation, until it ends (see below). |
| `409` (<xref:Singulink.Net.Http.Api.UploadErrorCodes.Finished>): the handler has finished | The same. |

The completion after a `202` or a `409` ends in one of these ways:

| Completion ends with | The upload |
| --- | --- |
| The handler's result | Returns it. |
| <xref:Singulink.Net.Http.Api.UploadErrorCodes.Cancelled>, <xref:Singulink.Net.Http.Api.UploadErrorCodes.NotFound> or <xref:Singulink.Net.Http.Api.UploadErrorCodes.Incomplete> | Throws an <xref:System.OperationCanceledException> whose inner exception is the service's error. |
| An error that the handler finished with | Throws that error, as without the cancellation. |
| A failure of the upload's requests | Throws that failure, as without the cancellation. |

A streaming upload yields the items of that completion, which can start with an item it yielded before.

> [!NOTE]
> The client sets no limit on the time the completion takes: a handler that keeps running after its token is cancelled holds the upload until it ends.

## Aborting

The client aborts an upload with a `DELETE` to `{path}/uploads/{id}`, with the upload's ID. The `DELETE` has a timeout of 10 seconds of its own:

| When | The upload throws |
| --- | --- |
| The upload's source fails to read, a progress report throws, or a request fails for good or for longer than the retry timeout | Once the abort has ended. |
| The upload is cancelled before a request that can start the handler was sent | Right away, while the abort goes on. It throws an <xref:System.OperationCanceledException>, even when a request failed at the same time: that request's exception is then the inner exception. |

A failure of the `DELETE` ends the abort, without a retry. Aborting deletes what the service has received, cancels the handler if it is running, and leaves the outcome of an upload whose handler has finished.

#### Uploads that aren't aborted

The client doesn't abort an upload in these cases. An upload that isn't aborted is removed by the service when it expires:

- the service can't have created it, because no request that creates it was sent or the service rejected the ones that were;
- its failure is a `401`, `412` or `428`, which the `DELETE` would get too;
- its failure is a `404` with <xref:Singulink.Net.Http.Api.UploadErrorCodes.NotFound>.

An upload whose creation got no response is aborted by its ID like any other.

## Further Reading

These articles cover the related topics in more depth:

- [Uploading From Client Apps](../guides/uploads-client.md) - The upload methods, sources and options.
- [Upload Format](upload-format.md) - The requests and responses of the protocol.

</div>
