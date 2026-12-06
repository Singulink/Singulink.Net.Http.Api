<div class="article">

# Receiving Uploads

This guide covers receiving files in chunks on the service: mapping an upload endpoint with a validator and a handler, how the handler runs and reports its result, the limits of uploads, and where uploads are kept.

### How chunked uploads work

A client creates an upload, sends the file in chunks of a few megabytes, and then completes the upload, which runs the app's handler with the complete file:

| Step | What happens |
| --- | --- |
| Create | The app's validator runs, before any chunk is sent. |
| Send chunks | Each chunk is a request of its own that can be sent again, in any order and in parallel, so a dropped connection costs at most a chunk. No request carries more than 64 MiB, which keeps every request well under the request body limits of proxies such as Cloudflare. |
| Complete | The handler runs with the complete file. The completion streams the handler's result, or the items it reports its progress with, in the toolkit's [streaming format](../concepts/streaming-format.md), with ping records while the handler works. |

The handler runs at most once for an upload, and keeps running when the client disconnects. A client that comes back with the completion again gets the run's items, or its outcome once it has ended, so a long run of the handler is never lost to a dropped connection.

A file that fits in one chunk can be uploaded directly instead, in one request whose body is the file. A direct upload creates the upload, stores the file as its chunk and completes the upload, with the same validator, handler, limits and outcomes (see [Direct Uploads](#direct-uploads)). The toolkit's client uploads files of up to its chunk size this way.

The toolkit's client sends uploads with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadAsync*> and <xref:Singulink.Net.Http.Api.Client.ApiClientBase.UploadStreamingAsync*> (see [Uploading From Client Apps](uploads-client.md)). [Upload Format](../concepts/upload-format.md) specifies the requests for clients built without the toolkit.

## Setting Up

The types of uploads are in the `Singulink.Net.Http.Api.Service.Uploads` namespace, and their registration and mapping methods, `AddChunkedUploads`, `AddDirectoryUploadStore` and `MapChunkedUpload`, are in `Singulink.Net.Http.Api.Service`, like the toolkit's other registration methods. Register the services with your session token type, and the store that keeps the uploads, such as the directory store:

```csharp
services.AddChunkedUploads<SessionToken>();

// A Singulink.IO path, here in a "data" folder next to the app's folder, which is not a root, so it has a parent. ProcessLocal: only this process uses
// the directory. Servers that share uploads use the same directory, with StoreSharingMode.Shared.
var uploadsDirectory = DirectoryPath.GetAppBase().ParentDirectory!.CombineDirectory("data").CombineDirectory("uploads");
services.AddDirectoryUploadStore(options => {
    options.Directory = uploadsDirectory;
    options.SharingMode = StoreSharingMode.ProcessLocal;
});
```

<xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddChunkedUploads*> registers the services and a hosted service that removes expired uploads. It also registers the uploads short-lived store, which counts the open uploads, unless one is registered. It resolves that store with the key <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.Uploads> (see [Keeping State Between Requests](short-lived-store.md)). The options are validated when the app starts.

> [!IMPORTANT]
> Uploads belong to users: the users of sessions, unless an endpoint gets its users from the request (see [User IDs from the request](#user-ids-from-the-request)). Either way, chunked uploads require session handling for the token type (see [Implementing Sessions](session-handling.md)). They also require an upload store (see [Choosing a Store](#choosing-a-store)). The app fails to start without either.

Map an upload endpoint with <xref:Singulink.Net.Http.Api.Service.ChunkedUploadEndpointRouteBuilderExtensions.MapChunkedUpload*>, an optional validator that runs when an upload is created, and the handler that runs with the complete file:

```csharp
// The largest upload of this endpoint is 1,000 MiB.
group.MapChunkedUpload("/{folderId}/files", ValidateFileAsync, UploadFileAsync, upload => upload.MaxSize = 1000 << 20);
```

<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadEndpointOptions.MaxSize?displayProperty=nameWithType> sets the largest upload of the endpoint.

> [!NOTE]
> The validator and the handler are built with `RequestDelegateFactory`, as for `MapPost(string, Delegate)`, so <xref:Singulink.Net.Http.Api.Service.ChunkedUploadEndpointRouteBuilderExtensions.MapChunkedUpload*> is annotated with `RequiresUnreferencedCode` and `RequiresDynamicCode` and is not supported in trimmed and Native AOT apps.

#### Endpoints

The endpoint's uploads are under its pattern:

| Request | What it does |
| --- | --- |
| `POST {pattern}/uploads` | Creates an upload and runs the validator. |
| `PUT {pattern}/uploads/{id}` | Sends a chunk. |
| `GET {pattern}/uploads/{id}` | Gets the upload's status. |
| `DELETE {pattern}/uploads/{id}` | Cancels the upload (see [Cancelling an upload](#cancelling-an-upload)). |
| `POST {pattern}/uploads/{id}/complete` | Runs the handler, or attaches to its run, and streams its result. |
| `POST {pattern}/uploads/direct` | Uploads a file directly: creates an upload with the file as the body, runs the validator and then the handler, and streams its result. |

Every request needs a session of the user who created the upload, and goes to the endpoint and route values that the upload was created with. Any other request finds no upload. As for any endpoint that takes a session token, a request without a session fails with `401` (`sign-in-required`). One without the user ID precondition fails with `428`, and one for another user with `412`. An endpoint can get its user from the request instead of the session (see [User IDs from the request](#user-ids-from-the-request)).

#### User IDs from the request

For endpoints whose callers have no session, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadEndpointOptions.UserIdResolver?displayProperty=nameWithType> sets a function that gets the ID of the user a request of the endpoint is made for, in place of the session's user, such as from a header that the app checks:

```csharp
group.MapChunkedUpload("/{shareId}/files", UploadSharedFileAsync, upload => upload.UserIdResolver = GetShareUserIdAsync);

static async ValueTask<string> GetShareUserIdAsync(HttpContext context)
{
    var share = await ReadShareTokenAsync(context) ?? throw new UnauthorizedApiException("The link is not valid.") { ErrorCode = "share-link-invalid" };
    return "share:" + share.Id;
}
```

The endpoint reads no session. The function is called on every request of its uploads, each chunk included, and a request finds only the uploads of the ID it returns, on the endpoint and route values they were created with. So the ID must be the same for every request of an upload until the upload finishes or expires: a request whose ID differs from the one the upload was created with gets `404` (`upload-not-found`).

The request's origin is checked before the function is called, as for a request that reads the session, so a request from an origin that isn't allowed fails with `403` (`origin-blocked`). The user ID precondition is not checked.

The function refuses a request by throwing an <xref:Singulink.Net.Http.Api.ApiException>, which becomes the request's error.

An ID that is `null` or empty fails the request with `500`.

> [!WARNING]
> The toolkit's clients end their session on a `401` with `sign-in-required` from any endpoint, an endpoint with the function included.

The ID is stored with the upload and is part of its keys, so it should be a value that the app issues or has checked, not text passed through from the request.

The limits of a user's open uploads apply to the ID, which an <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadLimitsProvider> receives (see [Limits of Each User](../concepts/upload-limits.md#limits-of-each-user)). They apply per ID, so they don't limit callers who can get a new ID freely: <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> and rate limits on the endpoints (see [Rate Limiting](rate-limiting.md)) are what bound those callers.

Users are told apart by their IDs alone. An ID that the function returns which is also the ID of a session's user, or one that the function of another endpoint returns, is the same user for the limits and in the upload store. Keeping them apart, such as with a prefix, is up to the app.

The function only replaces where the upload's user comes from: a validator or a handler that binds the session token, as the validator below does, still reads the session.

Session handling is still required for the token type that chunked uploads are registered with.

The toolkit's client sends the header with every request of an upload when the app's client adds it to the requests it creates (see <xref:Singulink.Net.Http.Api.Client.ApiClientBase.CreateRequest*>).

#### Conventions and filters

<xref:Singulink.Net.Http.Api.Service.ChunkedUploadEndpointRouteBuilderExtensions.MapChunkedUpload*> returns the <xref:Microsoft.AspNetCore.Routing.RouteGroupBuilder> of the uploads, whose conventions, such as `WithTags`, `RequireRateLimiting` or `ExcludeFromDescription`, apply to all six endpoints.

Endpoint filters of the group (`AddEndpointFilter`) run around the requests of the six endpoints, with only the `HttpContext` as an argument, rather than around the validator and the handler. The validation of `AddValidation` doesn't apply to the parameters of the validator and the handler.

The request of a direct upload has the file as its body, with the content type `application/octet-stream`. So a filter, a middleware, a validator or a handler that looks at such a request sees this:

- Its body, length and content type are those of the file.
- Its path is `{pattern}/uploads/direct`, without an upload's ID in its route values.

#### Validator

The validator runs when an upload is created: before any chunk is sent, and before the body of a direct upload is read. It gets the file's name, length and content type in an <xref:Singulink.Net.Http.Api.Service.Uploads.UploadRequest> parameter, and binds route values, the query string, services and the session as any endpoint does. It returns nothing, and rejects an upload by throwing an <xref:Singulink.Net.Http.Api.ApiException>, which becomes the creation's error:

```csharp
static async Task ValidateFileAsync(long folderId, UploadRequest upload, SessionToken token, AppDbContext db)
{
    // The creation fails with this error, before any chunk is sent.
    if (!AllowedTypes.Contains(Path.GetExtension(upload.FileName)))
        throw new ValidationApiException("This type of file is not supported.");

    await EnsureCanWriteAsync(db, folderId, token.UserId);
}
```

The completion of an upload must have the same query string as its creation, apart from the user ID precondition, so that the handler binds the values that the validator bound. A completion with another query string fails with `409` (`upload-query-mismatch`). The toolkit's client sends the same query string with both. Neither the validator nor the handler takes a request body. <xref:Singulink.Net.Http.Api.Service.Uploads.UploadRequest> has a public constructor, so a validator can be called in a test with one.

A validator can run more than once for one upload. When a creation is made again while the first one still runs, such as by a client whose connection dropped, each of these creations runs the validator before one of them creates the upload (see [Upload IDs](../concepts/upload-limits.md#upload-ids)). A creation made again once the upload exists gets it without running the validator.

#### Handler

The handler runs once all chunks have arrived, with the complete file in an <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile> parameter, and binds its other parameters as any endpoint does. It returns one of these, of a reference type, which can also be wrapped in a <xref:System.Threading.Tasks.Task`1> or <xref:System.Threading.Tasks.ValueTask`1>:

- its result;
- an <xref:System.Collections.Generic.IAsyncEnumerable`1> of items that report its progress and end with its result.

For example:

```csharp
static async IAsyncEnumerable<FileUploadResult> UploadFileAsync(
    long folderId, UploadedFile file, SessionToken token, AppDbContext db, FileStore store, [EnumeratorCancellation] CancellationToken cancellationToken)
{
    // Permissions can have changed since the validator ran.
    await EnsureCanWriteAsync(db, folderId, token.UserId);

    await using (var stream = file.OpenReadStream())
    {
        // Progress items...
        await foreach (double fraction in store.ConvertAsync(stream, cancellationToken))
            yield return new FileUploadProgress(fraction);
    }

    // ...and the result, which is the last item.
    yield return new FileUploadSuccess(await store.AddAsync(folderId, file, cancellationToken));
}
```

The result and the items are written with the app's JSON options, for the declared result or item type, as for [streaming responses](streaming-responses.md). If the app's JSON options have no type info for that type, a creation fails with a `500`, before any chunk is sent.

These fail when they are mapped:

- handlers that return no result, a value type or an `IResult`;
- validators that return a result;
- a handler that takes an <xref:Singulink.Net.Http.Api.Service.Uploads.UploadRequest>, and a validator that takes an <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile>.

> [!CAUTION]
> The handler runs well after the validator, possibly hours later, and what the validator checked, such as the user's permissions, can have changed in between.

#### Uploaded file

<xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile> has the members of `IFormFile` that apply to it, with files as `IAbsoluteFilePath` paths of [Singulink.IO.FileSystem](https://github.com/Singulink/Singulink.IO.FileSystem):

| Member | What it is |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.Id> | The upload ID. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.FileName> | The file's name as the client sent it. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.Length> | The file's length, which is the length the upload was created with. The handler gets exactly that many bytes. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.ContentType> | The content type as the client sent it, if it sent one. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.OpenReadStream*> | Opens a read-only stream of the file, which is seekable with the directory store. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.File> | The file, with the directory store, or `null` with a store that keeps no file, such as one over an object store. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile.MoveToAsync*> | Moves the file to a file of the app's. With the directory store, a move on the same volume copies nothing and a move to another volume copies the file's content, as with stores that keep no file. |

A handler that reads the file through its stream works with every store. The file is removed when the handler finishes, unless it was moved or the handler failed with a `503`, which leaves the file for the next run.

> [!WARNING]
> A handler that moves the file and then fails with a `503` leaves no file for the next run, which then fails. Without its file, the upload also counts as one that received no chunk. So a completion made more than <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.UnstartedExpiry> after the upload's creation finds it expired, with a `404` (`upload-not-found`).

#### Commands

The client can send a command of the app's with the creation, such as the ID of the document that the file is for. An <xref:Singulink.Net.Http.Api.Service.Uploads.UploadRequest`1> or <xref:Singulink.Net.Http.Api.Service.Uploads.UploadedFile`1> parameter has it in its `Command` property, read with the app's JSON options:

```csharp
// The validator and the handler take the same command type.
static Task ValidateAttachmentAsync(UploadRequest<AttachmentCommand> upload, SessionToken token, AppDbContext db) => ...;

static Task<FileInfo> UploadAttachmentAsync(UploadedFile<AttachmentCommand> file, SessionToken token, AppDbContext db) => ...;
```

The command is read when the upload is created. A creation fails right away with `400` (`upload-invalid`) if its command cannot be read, or if it has none where the parameter does not allow `null`. The size of a command is limited:

| Request | Command | Too long |
| --- | --- | --- |
| A creation | In the body, which can be up to 64 KiB long, command included. | Fails with `413`. |
| A direct upload | In a header, of up to 8 KiB in base64url, which is about 6 KiB of JSON. | The toolkit's client sends a longer command with the three requests. |

## Running the Handler

The first completion request runs the handler. It runs at most once, and keeps running when the client disconnects. The request that runs it stays open until the handler has finished, so the handler's scoped services stay alive and its outcome is kept.

The handler's `CancellationToken` parameter is cancelled in three cases:

- The upload is cancelled.
- The handler has run for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout?displayProperty=nameWithType>.
- The application stops.

The handler's outcome (the last item, the single result or its error) is kept for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention>, and completion requests made again get it:

| The handler | The upload |
| --- | --- |
| Returns its result, or fails with an error | Finished: the result or the error is its outcome. |
| Fails with a `503`, by throwing a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> or an exception that the app's <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> maps to a `503` | Keeps all its chunks, so the client's next completion request runs the handler again. |
| Stops before it finishes, because the application stopped, the server failed, or it ran past its time limit | Ends with a `500` (`upload-interrupted`), which is its outcome: the handler does not run again, and the client uploads the file again to retry. |

How runs are claimed, timed out, cancelled and pinged is described in [How an Upload Runs](../concepts/upload-runs.md).

#### Cancelling an upload

`DELETE {pattern}/uploads/{id}` cancels an upload. A handler that has returned has finished its work, which a cancellation doesn't undo, so the answer says what the cancellation did:

| Answer | Meaning |
| --- | --- |
| `204 No Content` | The upload doesn't exist, or its handler isn't running. The upload is deleted, and no handler runs for it. That holds even for an upload that a request with its ID creates while the cancellation is kept. |
| `202 Accepted` | The handler is running. Its cancellation token is cancelled, and the run ends the upload. |
| `409 Conflict` (`upload-finished`) | The upload has finished. Its outcome stays until it is no longer kept (<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention>). |

An ID that can't be an upload's is answered with `404` (`upload-not-found`), as the other requests of an upload are. How the cancellation reaches a running handler, and how the run then ends, is described in [Cancelling an Upload](../concepts/upload-runs.md#cancelling-an-upload).

The toolkit's client sends the cancellation, with the upload's ID, once a request that can start the handler was sent. It then returns the handler's result if it finished, or throws an <xref:System.OperationCanceledException> (see [Cancellation and Aborting](uploads-client.md#cancellation-and-aborting)). Clients of 4.x send it without reading its answer.

## Direct Uploads

`POST {pattern}/uploads/direct` uploads a file directly, in one request, with the file as the body, and runs the same validator, handler and limits as an upload in chunks. Its creation is in an `Upload-Creation` header. A direct upload and a creation of the same file with the same ID are the same upload.

A direct upload of a file that is longer than the largest chunk size of the service fails with `413` (`upload-direct-too-large`), and such a file is uploaded in chunks. Its exact rules are in [Direct Uploads](../concepts/upload-runs.md#direct-uploads).

## Limits and Expiry

<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions> has these settings:

| Option | Default | Purpose |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxSize> | 1 GiB | Largest upload of the endpoints whose <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadEndpointOptions.MaxSize?displayProperty=nameWithType> is not set. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.DefaultChunkSize> | 5 MiB | Chunk size of uploads whose client asks for none. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MinChunkSize> | 5 MiB | Smallest chunk size a client can ask for. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkSize> | 64 MiB | Largest chunk size a client can ask for. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkCount> | 10,000 | Largest number of chunks of an upload. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxUploadsPerUser> | 20 | Open uploads of a user, across all upload endpoints. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser> | no limit | Total length of the open uploads of a user, across all upload endpoints. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> | no limit | Total length of all open uploads. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.IdleExpiry> | 15 minutes | How long an upload that is receiving chunks is kept after its last chunk. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout> | 1 hour | How long the handler of an upload can run. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.UnstartedExpiry> | 15 minutes | How long an upload that has received no chunk is kept after its creation, up to the idle expiry. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention> | 1 hour | How long an upload's outcome is kept. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CompletionPingInterval> | 10 seconds | Ping interval of completion streams. |
| <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CancelCheckInterval> | 1 second | How often a server checks whether an upload whose handler it runs was cancelled on another server, with a shared upload store. |

Open uploads are the uploads that are receiving chunks and those whose handler is running. <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.IdleExpiry>, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout>, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.UnstartedExpiry>, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention>, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CompletionPingInterval> and <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CancelCheckInterval> can be up to 24 days.

A creation over a user's limit of open uploads fails with `429` and a `Retry-After` of a second, which the toolkit's client waits for before it makes the creation again. How chunk sizes are chosen, how the open uploads are counted, how upload IDs work, when uploads expire, and the limits of each user and of each request are in [Upload Limits, IDs and Expiry](../concepts/upload-limits.md).

> [!IMPORTANT]
> IIS checks its own `maxAllowedContentLength` before ASP.NET Core runs. Its default of 30,000,000 bytes admits chunks of up to about 28 MiB, and code cannot raise it for an endpoint (see [Request Size Limits](../concepts/upload-limits.md#request-size-limits)).

#### Messages of the service's errors

The errors that the service reports itself, such as `upload-too-large` or `upload-limit-reached` (see [Error Codes](../concepts/error-codes.md)), go through the registered <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> as any exception of a request does. They do so even when a completion writes one as an error record after its first record, and when a completion reports an interrupted upload.

Each has an error code. <xref:Singulink.Net.Http.Api.Service.Uploads.UploadErrorData> gets the values that their messages name, such as the largest length of an upload in an `upload-too-large` error. A handler derived from <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler> receives these errors in <xref:Singulink.Net.Http.Api.Service.ApiExceptionHandler.MapApiExceptionAsync*> (see [Mapping Exceptions with a Handler](exception-handling.md#mapping-exceptions-with-a-handler)), and an override can return them with other messages:

```csharp
protected override ValueTask<ApiException> MapApiExceptionAsync(HttpContext httpContext, ApiException exception)
{
    // "Files can be up to 1000 MiB." for an upload over an endpoint's largest upload of 1,000 MiB.
    if (exception.ErrorCode is UploadErrorCodes.TooLarge && UploadErrorData.TryGetMaxSize(exception, out long maxSize))
        return new(exception.WithMessage($"Files can be up to {maxSize >> 20} MiB."));

    return new(exception);
}
```

## Choosing a Store

| Store | When |
| --- | --- |
| The directory store, which <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddDirectoryUploadStore*> registers | Uploads are kept in a directory on a local disk, or on a share that several servers mount at the same path (see [Directory Upload Store](../concepts/directory-upload-store.md) and [Running Multiple Servers](multiple-servers.md#uploads)). |
| A store of the app's own | Uploads are kept elsewhere, such as in an object store (see [Writing an Upload Store](upload-stores.md)). |

The directory store's <xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.SharingMode> says whether other processes use the directory too:

| Sharing mode | The directory store |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.ProcessLocal> | Locks the directory while the app runs, so the app fails to start while another process holds that lock, such as with IIS overlapped recycling. |
| <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.Shared> | Takes no lock, and the uploads short-lived store must be shared too, or the app fails to start. |

To test a handler, see [Testing Your Service and Client](testing.md#upload-handlers).

## Next Steps

Continue with these related articles:

- [Uploading From Client Apps](uploads-client.md) - Sending files from client apps.
- [How an Upload Runs](../concepts/upload-runs.md) - Claims, cancellation, outcomes and direct uploads in detail.
- [Upload Limits, IDs and Expiry](../concepts/upload-limits.md) - The limits of uploads and how they are counted.
- [Running Multiple Servers](multiple-servers.md#uploads) - Sharing uploads between servers.

</div>
