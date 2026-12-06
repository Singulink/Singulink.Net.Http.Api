<div class="article">

# Upload Limits, IDs and Expiry

This article states the limits of uploads, how the open uploads are counted, how upload IDs work, when uploads expire and the request size limits of the upload endpoints. [Receiving Uploads](../guides/uploads.md#limits-and-expiry) has the options.

## Chunk Sizes

Chunk sizes are always from 5 MiB to 64 MiB:

| Bound | Why |
| --- | --- |
| 5 MiB | The smallest part size that object stores such as Amazon S3 accept for all but the last part. |
| 64 MiB, about 67.1 MB | A third under the smallest request body limit of Cloudflare's plans. |

A file smaller than a chunk is sent as one chunk, and the toolkit's client uploads such a file directly, in one request. The created upload has the chunk size the service chose:

1. The service keeps the chunk size that a client asks for within <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MinChunkSize> and <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkSize>, and within the bounds of the store (see <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.MinChunkSize?displayProperty=nameWithType>).
2. It raises it if the upload would otherwise have more than <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkCount> chunks.
3. An upload that would need larger chunks than the largest size fails with `413` (`upload-too-large`).

## Limits of Open Uploads

| Creation | Fails with |
| --- | --- |
| Over <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxUploadsPerUser> | `429` (`upload-limit-reached`), with a `Retry-After` of a second, which the toolkit's client waits for before it makes the creation again. |
| Over <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser> | `429` (`upload-size-limit-reached`), with a `Retry-After` of a second, which the toolkit's client waits for before it makes the creation again. |
| Over <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> | `503` (`upload-storage-full`), with a `Retry-After` of a minute. |
| Of an upload longer than <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser>, which can never be created | `413` (`upload-exceeds-size-limit`). |
| Of an upload longer than the endpoint's largest upload or <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> | `413` (`upload-too-large`). |

An upload over both <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser> and the endpoint's largest upload fails with the error of the smaller limit. A creation made again with the ID of an existing upload gets the upload, whatever the limits are now (see [Upload IDs](#upload-ids)). The application logs a warning when it starts if <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> is not set.

#### How the counts are kept

The open uploads are counted in the uploads short-lived store, the short-lived store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.Uploads> (see [Keeping State Between Requests](../guides/short-lived-store.md)). <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddChunkedUploads*> registers that store unless the app registers one. It counts the number of each user's open uploads, the total of their lengths, and the total length of the open uploads of all users:

1. A creation checks the counts first, and one over a limit is rejected without storing anything.
2. A creation within the limits adds its upload to the counts, one count after another, before it creates the upload. If it is then over a limit, it takes the upload out of them again. So creations at the same time stay within the limits, even on servers that share the short-lived store.
3. An upload is taken out of the counts when it ends, with an outcome or a deletion, by the request or cleanup that ended it.

When the short-lived store fails, the creation fails with the store's exception, as any request that uses the store does: a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> is a `503`, and an exception that isn't an API exception is a `500` (see [Reporting and Catching Errors](../guides/exception-handling.md)). No upload is created without its counts.

The memory store refuses to start a counter when it is full (see [Memory Store's Size](../guides/short-lived-store.md#memory-stores-size)). It then fails the creations of users who have no counts with `503` (`short-lived-store-full`), while those of other users go on.

#### How the counts are corrected

A cleanup runs when the app starts and every five minutes on each server. Each cleanup corrects the counts from a listing of the open uploads in the upload store. The listing also ends the runs whose claims have lapsed and removes the uploads that have expired, and counts the rest. A creation is checked against the counts only, so counts that are too high hold their places until the next cleanup.

An upload that expired still counts until it is removed, since it takes up room until then. A cleanup removes it, and so does a request for the upload. The counts can differ from the open uploads until the next cleanup:

| Case | Effect |
| --- | --- |
| An upload could not be taken out of the counts, such as when a server stops between ending an upload and taking it out of the counts, or while the short-lived store fails | It still counts and holds its place. So does an upload that a deletion (such as of an expired upload) ended while its outcome was being stored, if neither the deletion nor the storing took it out. A total that is too high rejects creations with `503` (`upload-storage-full`). |
| Creations are in progress while the cleanup lists the uploads | The cleanup leaves them out, so they can take a user over a limit by as many uploads as are being created meanwhile. The uploads that are created or end while it lists them count as the listing found them. |
| The cleanups of several servers run at the same time | They can correct the same difference twice. |
| An upload ends after its counts lapsed | Counts are kept for 15 minutes after they last changed, and each cleanup keeps those of the users who have open uploads. The ending takes them below 0, which leaves room over the limits by as much until the next cleanup. |
| A user's counts are too high with no open upload | The cleanup doesn't see the user: those counts lapse 15 minutes after they last changed. |
| The app restarts with the memory store | The memory store loses the counts. Until the first cleanup after the start has counted the open uploads, which takes as long as listing them, users can create uploads up to the limits on top of the ones that are open. A short-lived store that is kept across restarts keeps them. |

#### Whose uploads are counted

Whose uploads the counts count follows from the stores:

| Upload store (see <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.SharingMode?displayProperty=nameWithType>) | Short-lived store (see <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.SharingMode?displayProperty=nameWithType>) | Counts |
| --- | --- | --- |
| Process-local | Shared | The keys of the counts include the name of the machine, <xref:System.Environment.MachineName?displayProperty=nameWithType>, which in a container is the container's host name. Each machine counts the uploads of its own store, its cleanups correct its counts to them, and the limits apply to the open uploads of each machine. |
| Any other combination | | Kept for all processes that share the short-lived store. |

Processes on one machine that each have a process-local directory of their own, and that share a short-lived store, share the machine's counts. The cleanup of each process corrects those counts to the uploads of its own directory (see [Uploads](../guides/multiple-servers.md#uploads)).

## Limits of Each User

An <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadLimitsProvider> that the app registers, as a service of any lifetime, sets the limits of a user's open uploads in place of <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxUploadsPerUser> and <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser>:

```csharp
services.AddSingleton<IUploadLimitsProvider, RoleUploadLimits>();

sealed class RoleUploadLimits : IUploadLimitsProvider
{
    public async ValueTask<UploadLimits?> GetLimitsAsync(HttpContext context, string userId, CancellationToken cancellationToken)
    {
        // The users of the app's endpoints with a UserIdResolver, whose IDs the app gives a "share:" prefix, have no session.
        if (userId.StartsWith("share:", StringComparison.Ordinal))
            return new UploadLimits { MaxUploadsPerUser = 5 };

        var token = await context.GetRequiredSessionTokenAsync<SessionToken>();

        // Admins can have 200 open uploads; null gives everyone else the options' limits.
        return token.Role is UserRole.Admin ? new UploadLimits { MaxUploadsPerUser = 200 } : null;
    }
}
```

The provider is resolved from the request's services. It is called with the request's context and user ID for each creation and each direct upload whose ID, file name, length, content type and idempotency key are valid. It returns <xref:Singulink.Net.Http.Api.Service.Uploads.UploadLimits>, or `null` for the options' limits. A <xref:Singulink.Net.Http.Api.Service.Uploads.UploadLimits.MaxTotalSizePerUser> that is `null` sets no limit, as it does in the options.

The provider is also called for the requests of an endpoint with a <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadEndpointOptions.UserIdResolver>, with the ID that the function returned (see [User IDs from the request](../guides/uploads.md#user-ids-from-the-request)). Such a request can have no session, and reading the session token then fails with `401` (`sign-in-required`), which the toolkit's clients take as the end of their session. The provider tells these users apart by the request having no session, or by the app's own form of their IDs, as the prefix above.

The user's limits apply to the count of the user's open uploads, to the total of their lengths, and to the check of an upload that is longer than the user's total, as the options' limits do. <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> applies to all uploads as it is. An exception of the provider fails the request.

## Upload IDs

The client chooses an upload's ID, a GUID (<xref:Singulink.Net.Http.Api.DataContracts.CreateUploadCommand.Id?displayProperty=nameWithType>), and the paths of the upload's requests carry it. So the client can cancel the upload by its ID before the service has answered its creation. IDs are the user's: uploads of different users can have the same ID, and everything the service keeps of an upload, in the upload store and in the uploads short-lived store, is kept by its user and ID.

| ID | Result |
| --- | --- |
| A creation's ID that is not a GUID | `400` (`upload-creation-unreadable`). |
| The empty GUID | `400` (`upload-invalid`). |
| An ID in a path in another case, or in a form other than a GUID's 36 characters | Not an upload's. |

#### Creations made again

A creation with the ID of an upload of the user gets that upload, so a creation made again, such as after its response was lost, gets the upload that the first one created:

| Creation with the ID of | Result |
| --- | --- |
| An upload that is open, or finished while its outcome is kept, for the same endpoint, route values, query string, file and command | Gets that upload with `200 OK` rather than `201 Created`, even when the user is at a limit of open uploads, or has lower limits than when the upload was created. The validator does not run again. |
| An upload for another endpoint, other route values, another query string or another file or command | Fails with `409` (`upload-id-conflict`). |
| Another creation at the same time | Each runs the validator, and one of them creates the upload, which the others get. |
| An upload that is being removed, such as one that was cancelled a moment ago | Waits up to 5 seconds for it to be gone and then creates the upload, or fails with `503` (`upload-creation-pending`) and a `Retry-After` of a second. |
| An upload that was deleted, such as when it was cancelled or expired, or whose outcome is no longer kept | Creates the upload again with its ID. |

#### Creations without an ID

| Creation | ID |
| --- | --- |
| Without an ID or an idempotency key, such as of a 4.x client that sends no key | A random ID (version 4) from the service. |
| With the idempotency key of a 4.x client (<xref:Singulink.Net.Http.Api.DataContracts.CreateUploadCommand.IdempotencyKey?displayProperty=nameWithType>) | Made from the key, so a 4.x creation made again with its key gets the same upload, and one with the key of another upload fails with `409` (`upload-key-conflict`). |

## Expiry

| Upload | Removed |
| --- | --- |
| Has received no chunk | <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.UnstartedExpiry> after its creation. |
| Has received a chunk | <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.IdleExpiry> after its last chunk. A chunk whose bytes are still arriving keeps it, and one that has stalled does not. |
| Its handler runs | It does not expire, and its handler is stopped once it has run for <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.ProcessingTimeout>. |
| Its run ended without an outcome, such as when its handler failed with a `503` | It is receiving chunks again, and is removed <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.IdleExpiry> after the run. |
| Has an outcome | The outcome is removed <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.OutcomeRetention> after the handler finished. |

Requests treat an expired upload as gone right away, and a hosted service removes expired uploads when the app starts and every five minutes. The status of an upload (<xref:Singulink.Net.Http.Api.DataContracts.UploadStatus.ExpiresUtc?displayProperty=nameWithType>) says when it expires.

## Request Size Limits

| Request | Request size limit |
| --- | --- |
| A chunk | The chunk's length, whatever the server's limit is, set through `IHttpMaxRequestBodySizeFeature`. |
| A creation | 64 KiB. |
| A completion | None: it has no body. |
| A direct upload | The file's length. |

> [!WARNING]
> IIS checks its own `maxAllowedContentLength` before ASP.NET Core runs. Its default of 30,000,000 bytes admits chunks of up to about 28 MiB, and code cannot raise it for an endpoint. It limits direct uploads as it limits chunks.

#### Rejected bodies

When the service rejects a chunk or a direct upload before it has stored the body, such as a direct upload over a limit of the user or a chunk of an upload whose handler runs, it reads the body and discards it before it sends the error. It does so if the body is no longer than 64 MiB, for up to a minute, even for a request without a session.

Once it has answered, a server closes the connection of a request whose unread body takes longer than a few seconds to arrive, as Kestrel does. A client that is still sending the body then gets a failed connection rather than the error.

#### Slow requests

Kestrel answers a request body that arrives slower than its minimum data rate (240 bytes a second by default) with a `408`, which the toolkit's client retries for chunks. The request timeouts middleware (`UseRequestTimeouts`) gives the chunk, completion and direct upload endpoints no timeout, whatever its default policy or the group's conventions: a chunk takes as long as the client's connection needs, and a completion as long as the handler runs.

## Rate Limits

The conventions of the uploads' group, such as `RequireRateLimiting`, apply to all six endpoints. A global limiter counts each chunk as a request: a 1 GiB upload in 5 MiB chunks is 205 chunk requests, and a direct upload is one request. Rejections use the app's rejection response (see [Rate Limiting](../guides/rate-limiting.md)), and the toolkit's client waits for their `Retry-After`.

## Further Reading

These articles cover the related topics in more depth:

- [Receiving Uploads](../guides/uploads.md) - Upload endpoints and their options.
- [Upload Format](upload-format.md) - The requests and responses of the protocol.

</div>
