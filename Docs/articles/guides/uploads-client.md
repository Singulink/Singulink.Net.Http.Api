<div class="article">

# Uploading From Client Apps

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> upload a file in chunks to an upload endpoint of the service, send again the chunks whose requests fail, and return what the endpoint's handler produces. This guide covers the upload methods, upload sources, the options, progress, failures and cancellation.

### How it works

An upload takes three steps, each with requests that the client makes again when they fail for a reason that may not last:

| Step | Request | What it does |
| --- | --- | --- |
| 1. Create | `POST {path}/uploads` | Creates the upload, with the app's query string and command, and the upload's ID. The ID is a random GUID that the client chooses and keeps the same each time the request is made, so a creation made again after its response was lost gets the upload it created. The endpoint's validator runs, before any bytes are sent. The service chooses the chunk size within its bounds: 5 MiB to 64 MiB, and 5 MiB by default. |
| 2. Send chunks | `PUT {path}/uploads/{id}` | Sends each chunk, with its byte range in a `Content-Range` header. Chunks are sent in order, one at a time by default. |
| 3. Complete | `POST {path}/uploads/{id}/complete` | With the app's query string, runs the endpoint's handler and streams its items or its result, with keep-alive pings while it works. |

A file that fits in one chunk, that is, of up to the chunk size that the options ask for (5 MiB by default), is uploaded directly instead, in one request. That request is a `POST` to `{path}/uploads/direct`, with the file as its body, the app's query string, and the upload's ID, file name, content type and command in a header. It runs the validator, then the handler, and streams the handler's result.

A file with a command of more than about 6 KiB of JSON takes the three requests, and so does a direct upload that can't work, such as with a service without direct uploads (see [When a Direct Upload Falls Back to Chunks](../concepts/upload-client-recovery.md#when-a-direct-upload-falls-back-to-chunks)).

The service side, which maps the upload endpoints and runs their validators and handlers, is covered in [Receiving Uploads](uploads.md), and the requests and responses of the protocol in [Upload Format](../concepts/upload-format.md).

## Uploading a File

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadAsync*> returns the result of a handler that returns one, and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> returns the items of a handler that streams them, as <xref:Singulink.Net.Http.Api.Client.ApiClientBase.PostStreamingAsync*> does:

```csharp
// The handler's result.
public Task<FileInfo> UploadFileAsync(long folderId, UploadSource file, IProgress<UploadProgress>? progress, CancellationToken cancellationToken) =>
    UploadAsync<FileInfo>($"folders/{folderId}/files", file, options: new() { Progress = progress }, cancellationToken: cancellationToken);

// The handler's items, with a query string and a command that the validator and the handler bind.
public IAsyncEnumerable<ImportProgress> ImportAsync(UploadSource file, ImportCommand command, CancellationToken cancellationToken) =>
    UploadStreamingAsync<ImportProgress>("imports", file, [("mode", "merge")], command, cancellationToken: cancellationToken);
```

The path is the path of the upload endpoint, relative to the base address, and can't have a query string. The method throws an <xref:System.ArgumentException> when it is called with a path that has a `?` or a `#`, is not valid, or leads outside the base address. The query string parameters go with the requests that create and complete the upload, so the validator and the handler bind the same values.

The command goes in the body of the request that creates the upload, serialized with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SerializerOptions>. The result or items are read with the same options, so the app's serializer context lists their types, as for any request. The toolkit's own contracts of the protocol use type info of their own.

The requests are created with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*> and sent with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendStreamingAsync*>, so the session cookie, the user ID precondition, the user agent, <xref:Singulink.Net.Http.Api.Client.ApiClientBase.HttpHandler> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> apply to them as to any request.

| Method | Behavior |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadAsync*> | Throws a <xref:System.FormatException> if the completion streams no result, or more than one item, and a <xref:System.Text.Json.JsonException> if the result is `null`. |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> | Starts the upload when the enumeration starts, and again for each enumeration. Ending the enumeration early stops reading the items without aborting the upload, and the handler runs on. |

## Upload Sources

An <xref:Singulink.Net.Http.Api.Client.UploadSource> has the file's name, length and content type, which the service receives. It can read any byte range of the content. Its factories create sources for files, streams and functions:

| Factory | Reads |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Client.UploadSource.FromFile*> | A file, by its path, or in the .NET build of the client by an `IAbsoluteFilePath` of [Singulink.IO.FileSystem](https://github.com/Singulink/Singulink.IO.FileSystem), which each read opens. A read throws an <xref:System.IO.IOException> if the file's length or last write time has changed since the source was created. |
| <xref:Singulink.Net.Http.Api.Client.UploadSource.FromStream*> | A readable and seekable stream, by setting its position, one read at a time. The stream is not disposed. A stream that can't seek throws an <xref:System.ArgumentException>. |
| <xref:Singulink.Net.Http.Api.Client.UploadSource.FromStreamFactory*> | Streams that a function opens, one read at a time. It keeps a stream open between reads and reads it forward, setting its position if it is seekable. It opens a new stream to go back in one that is not seekable, after a read fails, and after <xref:Singulink.Net.Http.Api.Client.UploadSource.ReleaseAsync*>. It disposes the streams. |
| <xref:Singulink.Net.Http.Api.Client.UploadSource.Create*> | The ranges that a function reads. |

#### How a source is read

An upload reads one range at a time, in order, into the buffer of a chunk. When a chunk's request fails, it sends the chunk again from that buffer, so a retry never reads the source again. It reads a range again only for a chunk that the service still lacks when the upload completes.

It calls <xref:Singulink.Net.Http.Api.Client.UploadSource.ReleaseAsync*> once the chunks are sent, and when the upload fails. For a source of <xref:Singulink.Net.Http.Api.Client.UploadSource.FromStreamFactory*>, that closes its stream. A read that throws ends the upload: the client aborts the upload on the service and throws the read's exception. An exception of <xref:Singulink.Net.Http.Api.Client.UploadSource.ReleaseAsync*> doesn't change how the upload goes on, and is traced as a warning with <xref:System.Diagnostics.Trace>.

A class derived from <xref:Singulink.Net.Http.Api.Client.UploadSource> implements <xref:Singulink.Net.Http.Api.Client.UploadSource.ReadAsync*>, which reads at an absolute offset and returns the number of bytes that it read. It also implements <xref:Singulink.Net.Http.Api.Client.UploadSource.ReleaseAsync*> if it keeps something open between reads. <xref:Singulink.Net.Http.Api.Client.UploadSource.ReadAsync*> and <xref:Singulink.Net.Http.Api.Client.UploadSource.ReleaseAsync*> are both public, so a source can read and release another source.

#### WebAssembly

The toolkit has no source for browser files. A source made with <xref:Singulink.Net.Http.Api.Client.UploadSource.Create*> reads ranges of a `File` that the app's JavaScript holds, such as one that a file picker returned. Here the JavaScript is in a module that the app imported as `files`:

```js
export async function readRangeAsync(fileId, start, length) {
    const file = openFiles.get(fileId);
    if (!file) throw new Error("The file is no longer open.");

    // slice reads a range without moving a cursor.
    return { data: new Uint8Array(await file.slice(start, start + length).arrayBuffer()) };
}
```

```csharp
[JSImport("readRangeAsync", "files")]
private static partial Task<JSObject> ReadRangeAsync(int fileId, [JSMarshalAs<JSType.Number>] long start, int length);

private static UploadSource CreateSource(int fileId, string name, long size, string? type) =>
    UploadSource.Create(name, size, async (offset, buffer, cancellationToken) => {
        using var range = await ReadRangeAsync(fileId, offset, buffer.Length).WaitAsync(cancellationToken);
        byte[] bytes = range.GetPropertyAsByteArray("data")!;
        bytes.CopyTo(buffer);
        return bytes.Length;
    }, type);
```

> [!NOTE]
> Chrome rejects reads of a picked file that has changed since, even one whose modification time alone has changed, with a `NotReadableError`, which fails the upload.

## Options

<xref:Singulink.Net.Http.Api.Client.UploadOptions> sets how an upload runs. The first upload that uses the options freezes them, and setting a value after that throws (see <xref:Singulink.Net.Http.Api.Client.UploadOptions.IsFrozen>):

| Option | Default | Meaning |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.ChunkSize> | The service's | Two sizes: the chunk size to ask the service for, which the service keeps within its bounds, and the largest file that is uploaded directly. The second is kept within 5 MiB to 64 MiB, or is 5 MiB when the option is `null`. |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.MaxConcurrency> | 1 | How many chunks are sent at the same time, from 1 to 4. |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.ChunkTimeout> | 5 minutes | How long the request of a chunk can go without sending any of the chunk's bytes, or, after the last of them, without its response. In the browser and on Android and iOS, it is in effect how long the whole request can take: the browser sends the content of a request at once, and the HTTP handlers of Android and iOS read the content of a request into memory before they send it. The default is how long a 5 MiB chunk takes at about 140 kbit/s. A chunk whose request times out is sent again. |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.RetryTimeout> | 5 minutes | How long the client keeps making again the requests that fail for a reason that may not last, counted from the last request of the upload that succeeded. |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.CompletionIdleTimeout> | 60 seconds | How long the completion can send nothing, not even a ping, before it is made again. The service pings every 10 seconds by default. |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.Progress> | None | The progress that the upload reports to (see [Progress](#progress)). |
| <xref:Singulink.Net.Http.Api.Client.UploadOptions.TimeProvider> | <xref:System.TimeProvider.System?displayProperty=nameWithType> | The time provider that measures the retry timeout, the waits before retries, the chunk timeout and the completion idle timeout. |

Each chunk that is being sent, and the file of a direct upload, is held in a buffer of its size from the shared array pool. In the browser, a chunk also passes through a few copies of about its size on its way to `fetch`, so the memory that an upload needs there is a few times the chunk size times <xref:Singulink.Net.Http.Api.Client.UploadOptions.MaxConcurrency>, whatever the size of the file.

## Progress

The upload reports an <xref:Singulink.Net.Http.Api.Client.UploadProgress> to <xref:Singulink.Net.Http.Api.Client.UploadOptions.Progress> whenever its progress changes:

| Property | Meaning |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Client.UploadProgress.BytesUploaded> | The bytes of the chunks that the service has acknowledged, and, on some platforms, of the chunks being sent (see below). |
| <xref:Singulink.Net.Http.Api.Client.UploadProgress.Length> | The length of the file. |
| <xref:Singulink.Net.Http.Api.Client.UploadProgress.IsProcessing> | `true` once the service has every chunk and the upload is being completed, while the handler runs. |
| <xref:Singulink.Net.Http.Api.Client.UploadProgress.IsWaitingForResponse> | `true` while a request that carries no file content is waiting for its response (see below). |

These requests carry no file content: creating an upload in chunks, reading its status, completing it (until the response starts) and cancelling its handler.

- While such a request is retried after a failure, <xref:Singulink.Net.Http.Api.Client.UploadProgress.IsWaitingForResponse> stays `true` through the pauses between attempts, until an attempt is answered or the request fails for good.
- While a completion is retried, the status reads between its attempts also count as waiting.
- The value is `false` while chunks or a direct upload are being sent, including when a completion finds missing chunks and sends them again.

What <xref:Singulink.Net.Http.Api.Client.UploadProgress.BytesUploaded> counts depends on the platform:

| Platform | Counts |
| --- | --- |
| Other than the browser, Android and iOS | Acknowledged chunks, and the bytes that the requests of the chunks being sent have written to the connection so far, in steps of 64 KiB, so it moves within a chunk. |
| Browser | Only acknowledged chunks, since the browser reads the content of a request into memory before it sends any of it. |
| Android and iOS | A chunk in full once the HTTP handler has read it, before its bytes go out, since the handlers read the content of a request into memory before they send it. |

A direct upload counts the bytes of its request as those of a chunk, and reports the processing once the service has the whole file. The bytes of a request that fails are no longer counted, so <xref:Singulink.Net.Http.Api.Client.UploadProgress.BytesUploaded> goes back when a chunk is sent again, and when the service reports chunks missing that it had acknowledged.

#### How progress is reported

A report is made whenever a property of <xref:Singulink.Net.Http.Api.Client.UploadProgress> changes, so two reports in a row can differ only in <xref:Singulink.Net.Http.Api.Client.UploadProgress.IsWaitingForResponse>.

The upload reports from the threads that send its requests and read their responses, one report at a time. A report that takes long holds up only the thread that makes it. If the progress changes meanwhile, the latest progress is reported next. A <xref:System.Progress`1> reports on the synchronization context of the thread that created it.

> [!CAUTION]
> A report that throws fails the upload: nothing more is reported, the upload is aborted on the service, and the upload throws the report's exception.

The handler's own progress, such as how far a conversion has come, arrives as items of <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*>.

## Failures, Retries and Recovery

The client makes a request again when it fails for a reason that may not last, such as a dropped connection, a timeout or a `503`, until no request of the upload has succeeded for <xref:Singulink.Net.Http.Api.Client.UploadOptions.RetryTimeout>. A direct upload that can't work falls back to the three requests, and a completion that breaks off or goes silent is made again and attaches to the handler that is running. The exact rules are in [Client Retries and Recovery](../concepts/upload-client-recovery.md).

#### Errors

Other failures are thrown as the exception types of any request (see [Reporting and Catching Errors](exception-handling.md)), with the error codes of <xref:Singulink.Net.Http.Api.UploadErrorCodes> for the errors of the protocol:

| Failure | Thrown |
| --- | --- |
| The validator's errors | By the request that creates the upload. |
| The handler's errors | By the completion, whether the stream had started or not. |
| A file that is too large for the endpoint | A <xref:Singulink.Net.Http.Api.ContentTooLargeApiException> with <xref:Singulink.Net.Http.Api.UploadErrorCodes.TooLarge>. |
| A file larger than a user's open uploads can be together | A <xref:Singulink.Net.Http.Api.ContentTooLargeApiException> with <xref:Singulink.Net.Http.Api.UploadErrorCodes.ExceedsSizeLimit>. |
| An upload that the service no longer has, such as one that expired | A <xref:Singulink.Net.Http.Api.NotFoundApiException> with <xref:Singulink.Net.Http.Api.UploadErrorCodes.NotFound>. |
| A source that fails to read | Its exception, such as an <xref:System.IO.IOException> for a file that changed, or ended before its length. |

## Cancellation and Aborting

Cancelling an upload's token asks for the upload to be cancelled. If it was cancelled, the upload throws an <xref:System.OperationCanceledException>. If the handler finished first, the upload returns the handler's result instead: a handler that has returned has done its work, and a cancellation doesn't undo it.

```csharp
try
{
    var info = await client.UploadFileAsync(folderId, file, progress, cancellationToken);
}
catch (OperationCanceledException)
{
    // The upload was cancelled, and its handler didn't finish.
}
catch (Exception ex) when (ApiFailures.IsTransient(ex))
{
    ShowMessage("The upload could not reach the service. Try again later.");
}
```

When an upload fails for good, such as when its source fails to read, the client in most cases aborts it on the service, which deletes what it has received. How the client cancels an upload whose handler may have started, and how it aborts an upload, is described in [Client Retries and Recovery](../concepts/upload-client-recovery.md#cancelling-after-the-handler-may-have-started).

## Next Steps

Continue with these related articles:

- [Receiving Uploads](uploads.md) - The service side: upload endpoints, validators, handlers and the storage of uploads.
- [Client Retries and Recovery](../concepts/upload-client-recovery.md) - What the client retries, and how it cancels and aborts.
- [Upload Format](../concepts/upload-format.md) - The requests and responses of the protocol.
- [Building API Clients](api-clients.md) - Request methods, sessions and child clients.

</div>
