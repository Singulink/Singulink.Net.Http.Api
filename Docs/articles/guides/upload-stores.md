<div class="article">

# Writing an Upload Store

This guide covers writing an upload store of your own, which an app needs only when it keeps uploads elsewhere than in a directory, such as in an object store. An app that keeps them on a local disk or a share uses the directory store.

## Registering the Store

An app registers an <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore> of its own as a singleton, before or after <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddChunkedUploads*>, in place of the directory store:

```csharp
// In place of AddDirectoryUploadStore.
services.AddSingleton<IUploadStore, ObjectUploadStore>();
services.AddChunkedUploads<SessionToken>();
```

## What the Service Does and What the Store Does

The service keeps everything it needs in the store, so servers that share a store share its uploads:

| The service | The store |
| --- | --- |
| Applies the protocol's rules, such as the users and endpoints that uploads belong to, their states, limits and expiry, and the lengths of chunks. | Keeps what it is given, and keeps the guarantees below, even when several servers use it at the same time. |
| Chooses an upload's chunk size, within the bounds that the store sets. | Can narrow the chunk sizes with <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.MinChunkSize>, <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.MaxChunkSize> and <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.MaxChunkCount>. The app fails to start if they have no size in common with the options. |
| Runs the handler with the complete file. | Provides the complete file as an <xref:Singulink.Net.Http.Api.Service.Uploads.UploadContent>: a stream, and the file's path if the store keeps the file in a file system. It assembles the file from the chunks first if it needs to. |
| Writes <xref:Singulink.Net.Http.Api.Service.Uploads.UploadRecord.Metadata> and outcomes as text in a format of its own. | Keeps them as they are. |
| Lists all open uploads in each cleanup, to correct their counts (see [Limits of Open Uploads](../concepts/upload-limits.md#limits-of-open-uploads)). | A store that keeps finished uploads apart from the open ones lists the open uploads as fast with many finished uploads as with none. |
| Reads a finished upload only for a request that comes back for its outcome. | |
| Calls <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.RemoveOutcomesAsync*> in each cleanup with the time before which outcomes are no longer kept. | Removes those outcomes. |

#### Sharing mode

A store says with <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.SharingMode> whether only this process uses it. That decides:

- whether servers check for cancellations while handlers run (see [Cancelling an Upload](../concepts/upload-runs.md#cancelling-an-upload));
- whether the first cleanup ends the runs of a previous process;
- which short-lived stores the app can start with;
- the keys of the counts (see [Limits of Open Uploads](../concepts/upload-limits.md#limits-of-open-uploads)).

## Guarantees

A store guarantees the following, even when several servers use it at the same time.

#### Uploads are the user's

Uploads are kept by their user and ID: uploads of different users can have the same ID, and are different uploads.

#### Creations are atomic

When creations of a user's upload with the same ID run at the same time, at most one of them creates it. No creation creates it while the user has an upload with that ID that is open, has an outcome, or is being created or removed. Such a creation returns <xref:Singulink.Net.Http.Api.Service.Uploads.UploadCreationResult.Exists?displayProperty=nameWithType>, and the service then reads the upload. If the read finds none, the service creates the upload again a moment later.

An upload that was deleted, or whose outcome was removed, can be created again.

#### Chunk writes are idempotent and durable

Writing a chunk again replaces it with the same bytes, and a chunk is reported as received only once all its bytes are stored. A write that fails leaves the chunk missing, or as it was, even when the chunk was received before.

A write that takes long keeps the upload's last write time (<xref:Singulink.Net.Http.Api.Service.Uploads.StoredUpload.LastWriteUtc?displayProperty=nameWithType>) current while bytes of its chunk arrive, so that the upload doesn't expire while its chunk arrives, and does expire while the chunk has stalled. The contract checks below don't cover this, since they would have to wait for it.

#### Claims are atomic

Of the claims of an upload's run, at most one succeeds, and none succeeds while the upload has a claim or an outcome. The service claims with a lease of a minute and renews it every 15 seconds, and a store reports a claim whose lease has lapsed.

#### Claims exclude chunk writes

A claim does not succeed while a chunk is being written. A write that starts once the run is claimed leaves the file as it is and returns <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkWriteResult.Closed?displayProperty=nameWithType>. A write and a claim that start at the same time don't both fail: if the claim fails, the chunk is written.

For example, the directory store's write waits up to 2 seconds for a claim that it finds to back off, and is closed if the claim that backed off can't be removed in that time.

#### Outcomes are atomic and durable

Only the first outcome of an upload is stored. It is kept until it is removed (<xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.RemoveOutcomesAsync*>) or the upload is deleted. The service deletes such an upload only once the outcome is no longer kept: a cancellation of a finished upload keeps the outcome.

An upload with an outcome is finished:

- It is no longer listed.
- It is read with its record and outcome.
- A read made while its outcome is being stored gets either the open upload or the finished one.

Storing an outcome for an upload that has one removes what is left of the upload, such as the claim of a server that stopped while it stored the outcome.

#### Endings of open uploads are reported once at most

| Deletion (<xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.DeleteAsync*>) | Returns |
| --- | --- |
| Of an open upload, of several at the same time | `true` for one of them. |
| Of a finished upload, or of one that no longer exists | `false`. |
| At the same time as the storing of the upload's outcome | Not both `true`, but can both be `false`. |

The service takes an upload out of the counts of open uploads when a deletion of it or the storing of its outcome returns `true`. So an upload for which both returned `false` still counts until the next cleanup corrects the counts.

## Checking a Store

<xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract> in the `Singulink.Net.Http.Api.Service.Testing` package checks that an upload store keeps the guarantees above, even when several callers use it at the same time:

```csharp
// Throws an InvalidOperationException that says which guarantee the store doesn't keep.
await UploadStoreContract.CheckAsync(store);

// Removes the outcomes of all users that were stored before one of its own: run it only against a store that holds test data.
await UploadStoreContract.CheckOutcomeRemovalAsync(store);
```

<xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract.CheckAsync*?displayProperty=nameWithType> checks all guarantees except the removal of outcomes, which <xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract.CheckOutcomeRemovalAsync*?displayProperty=nameWithType> checks. Both use uploads of two users of their own, `upload-store-contract` and `upload-store-contract-other`, which they delete once their checks pass: a check that fails leaves its uploads in the store until they expire.

> [!WARNING]
> <xref:Singulink.Net.Http.Api.Service.Testing.UploadStoreContract.CheckOutcomeRemovalAsync*> removes the outcomes of all users that were stored before one of its own. Run it only against a store that holds test data.

## Further Reading

These articles cover the related topics in more depth:

- [Receiving Uploads](uploads.md) - Upload endpoints and their handlers.
- [Directory Upload Store](../concepts/directory-upload-store.md) - How the toolkit's store keeps the guarantees.

</div>
