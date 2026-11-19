<div class="article">

# Directory Upload Store

This article states how the directory store keeps uploads in a directory on a local disk or a share. [Receiving Uploads](../guides/uploads.md#choosing-a-store) shows how to register it.

## Options and Paths

The directory store keeps uploads in a directory on a local disk or a share that several servers mount at the same path (see [Running Multiple Servers](../guides/multiple-servers.md#uploads)). <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddDirectoryUploadStore*> registers it with the <xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions> of the options system. They are set in the action passed to it, or bound from a configuration section with `services.Configure<DirectoryUploadStoreOptions>(section)`. Their <xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.Directory> and <xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.SharingMode> are required and have no default.

Binding the options from a configuration and setting values in code can happen in any order. The store checks the options when the app starts: if a required value is not set, the app fails to start with a message that names it. The options can't be changed after that.

#### Directory

The directory is an absolute path of [Singulink.IO.FileSystem](https://github.com/Singulink/Singulink.IO.FileSystem) (`IAbsoluteDirectoryPath`) with friendly names. These names are rejected on every platform, since a typo such as a trailing space would otherwise create a directory with that name, which many tools handle badly:

- a name with a leading or trailing space;
- a name with a trailing dot;
- a name with a control character.

On Windows, a reserved device name such as `CON` is rejected as well.

#### Binding the directory from configuration

The reflection-based configuration binder binds the directory from a string through Singulink.IO.FileSystem's type converters, which read it as a path of the platform the app runs on:

```json
{ "Directory": "D:\\data\\uploads", "SharingMode": "ProcessLocal" }
```

The configuration binding source generator, used by trimmed and native AOT apps, doesn't use type converters and leaves the directory unset. So such an app parses the path itself, such as with `DirectoryPath.ParseAbsolute(...)`, and sets it in the action passed to `AddDirectoryUploadStore`.

## Process-Local and Shared

<xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.SharingMode> says whether other processes use the directory too:

| Sharing mode | The directory store |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.ProcessLocal> | Is process-local (see <xref:Singulink.Net.Http.Api.Service.Uploads.IUploadStore.SharingMode?displayProperty=nameWithType>). It holds a lock file in the directory, `uploads.lock`, open without sharing from the start of the app until the app stops. If another process holds the lock file, the app fails to start, without waiting. |
| <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.Shared> | Takes no lock, and the short-lived store must be shared too (see <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.SharingMode?displayProperty=nameWithType>), or the app fails to start. |

Windows enforces the lock, even on an SMB share. .NET on Linux and macOS emulates it with an advisory lock, which holds on a local disk and is not guaranteed on an NFS mount.

> [!WARNING]
> An app can't use a process-local directory if its new process starts while the previous one still runs. One such case is an IIS application pool with overlapped recycling, which IIS uses by default. Turn overlapped recycling off for such a pool (`disallowOverlappingRotation="true"` in the pool's `recycling` settings).

Since no other process can use a process-local directory, the first cleanup ends the runs that a previous process left at once, as interrupted, rather than once their claims lapse.

## Files of an Upload

Each open upload has a directory, `{Directory}/{userKey}/{uploadId}`, where `userKey` is a hash of the user ID:

| File | What it holds |
| --- | --- |
| `upload.json` | The upload's record: its owner, length, chunk size, metadata and creation time. |
| `data` | The file, created with the upload's length. On file systems that can, the space for it is reserved too, so a full disk fails the creation with `503` (`upload-storage-full`) rather than a chunk. On a file system that can't reserve space, such as NFS before version 4.2, a chunk that finds the disk full fails with that error instead. Chunks are written through to the disk. |
| `chunks/{index}` | An empty marker for each chunk, created once the chunk's bytes are on the disk, so a chunk whose write was interrupted is missing and is sent again. A chunk that is written again loses its marker until its bytes are on the disk again. |
| `chunks/{index}.{id}.writing` | A marker of a write of a chunk. It holds the time the write was last alive, which the write updates every 15 seconds. At each update, the write also sets the time of the upload's last chunk if bytes of the chunk arrived since the last one, so that a chunk that arrives slowly keeps its upload, and one that has stalled does not. The run is not claimed while a write is alive, and a write that finds the run claimed leaves the file as it is. Markers are not flushed to the disk, since the write that a marker shows is gone after a power loss. |
| `claim` | The claim of the handler's run, with the time it was last renewed, every 15 seconds while it runs. A claim not renewed for a minute has lapsed. |
| `finished.json` | The outcome with the record, once the handler has finished, while the upload leaves its directory. |
| `deleted` | A marker of a directory whose files are still being removed: that of an upload that was cancelled or expired, or that of a creation which gives its directory up because an earlier upload with the ID finished in the meantime. |

## Creating, Finishing and Deleting

#### Creating an upload

1. A creation makes the upload's directory under a name of its own, `{uploadId}.{random}.new`.
2. It moves the directory to the upload's name once its files are written. The move fails while the user has an upload with the ID. So when creations of an upload run at the same time, one of them creates it, and an upload is complete once it exists.
3. It then looks for an outcome of the ID once more, since an upload with the ID that finished in the meantime copied its outcome before it removed its directory. If it finds one, it gives its own directory the `deleted` marker and removes it.

A creation that stopped before it moved its directory leaves it, and the cleanup removes it once it is an hour old.

#### Finishing an upload

A finished upload leaves its directory:

1. Its outcome and record are copied to `{Directory}/{userKey}/outcomes/{uploadId}.{ticks}.json`, where `ticks` is the time the outcome was stored, by the server's clock. The copy is written under a temporary name and moved to its name, so it is complete whenever it can be read, and servers that copy an outcome at the same time write the same file.
2. The directory is then removed, its record first.

A directory whose record can't be removed, such as while another process has it open, keeps its `finished.json`, so the upload reads as finished, and a later cleanup removes it. A deleted upload keeps its `deleted` marker in the same way.

The cleanup's listing of the open uploads lists only their directories, so it takes as long with thousands of finished uploads as with none. The cleanup removes outcomes by the times in their names, without opening them. A request for a finished upload, such as a completion made again, finds its outcome by the upload's ID among the names of the user's outcomes. On a share, that lists them over the network.

#### Files that only one request may create

Two files may be created by only one request: a claim, and the `finished.json` of an upload. They are created in one step that fails if the file exists, and the file system decides that for all of its clients, even those of a share. So only one is stored, and its content is then written to it.

| A reader that finds such a file empty or partly written | Takes it as |
| --- | --- |
| Within a minute after the file's last write time, by the file system's clock (the file server's on a share) | Being written. |
| Later | Broken. |

A server that stalls for longer than that while it creates such a file, such as on a share whose server fails over, can find it taken over, and two servers then have the claim. Over NFS, a creation that stalls between creating the file and setting its times can have its file taken for broken at once.

The other files, such as the record and a renewed claim, are written under a temporary name and then moved to their name, so they are complete whenever they can be read. Uploads that are receiving chunks survive restarts and deployments.

#### Deletions that meet a finish

A deletion can run at the same moment as the finish of the same upload. Two cases have a result of their own.

**The deletion's checks straddle the removal of the directory.** The upload has just finished, and its directory is being removed. The steps happen in this order:

1. The deletion checks for the record.
2. The finish removes the record.
3. The finish's removal of the directory removes `finished.json`.
4. The deletion creates the `deleted` marker and checks for `finished.json`.
5. The directory is gone.

The deletion then reports that it deleted the open upload, as the finish does, and it removes the outcome that the finish stored. So the client that completed the upload was told that it succeeded, but the outcome is gone, and the counts are one upload too low until the next cleanup.

**The deletion runs while the upload's outcome is stored.** That is after `finished.json` was created and before it was copied. The deletion can then find no outcome to remove, and leave the copy. The upload then reads as finished, with the outcome of its handler, which did finish.

An outcome file in `outcomes` that is damaged on the disk reads as an upload that doesn't exist, since it holds the upload's record too.

## On a Share

Servers share uploads by sharing their store: a directory on a network share, or a shared store of the app's own (see [Running Multiple Servers](../guides/multiple-servers.md#uploads)). With a shared store:

| | Behavior |
| --- | --- |
| Chunks | Any server takes any chunk, since each chunk is written at its own place and marked as received on its own. A chunk that a server is writing keeps the run from being claimed on any server, and a server that writes a chunk of a claimed run leaves the file as it is. |
| Direct uploads | A direct upload is stored and run as an upload in chunks, so a client whose response broke off completes it on any server, and a request made again with its ID on another server attaches to its run or gets its outcome. |
| Creations | Uploads are created atomically in the store, so when several servers create an upload with the same ID, one creates the upload and the others get it. |
| Runs | A completion runs the handler on the server it reaches, which claims the run in the store. The claim succeeds on one server only, and that server renews it every 15 seconds while the handler runs. A completion on another server waits for the run's outcome, with ping records meanwhile. |
| Lapsed claims | A claim that is not renewed for a minute has lapsed, because its server stopped. The next request for the upload, or the next cleanup on any server, ends the upload as interrupted. |
| Claims that can't be released | When a server can't release its claim, such as while another process has the claim open, it keeps the claim renewed and releases it again. Meanwhile it answers the upload's chunks and completions with `503` (`upload-store-unavailable`). Other servers take the claim for a running run. |
| Outcomes | The outcome of a finished upload is kept in the store, so any server answers a completion made again or a creation made again with the upload's ID. Any server's cleanup removes the outcome once it is no longer kept, by the time of the server that stored it. |
| Counts and cancellations | The open uploads of each user, and of all users, are counted in the uploads short-lived store (see [Limits of Open Uploads](upload-limits.md#limits-of-open-uploads)), and the cancellations of uploads are written there. So servers that share uploads must share that store too: an app whose upload store is shared and whose uploads short-lived store is process-local fails to start. With that store shared, the limits hold across all servers, an upload that ends on any server stops counting at once, and creations fail on every server while the short-lived store can't be reached. |
| Cancellations | A cancellation on one server reaches the handler that runs on another at that server's next check, every <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CancelCheckInterval?displayProperty=nameWithType> (1 second by default), and the server that runs the handler ends the upload (see [Cancelling an Upload](upload-runs.md#cancelling-an-upload)). |

#### Clocks

| Time | Compared with |
| --- | --- |
| Claims, renewed every 15 seconds and lapsed after a minute | The clocks of servers: a server whose clock runs more than about 45 seconds ahead of another's takes that server's running claims for lapsed ones. |
| The markers of chunk writes, which show every 15 seconds that their write is alive, and are taken for stopped a minute after they last did | The clocks of servers too. |
| A claim or the outcome of an upload in its directory that the directory store finds empty or partly written, taken as being written for a minute after its last write, and as broken after that | The file system's clock, which is the file server's on a share, so the file server's clock doesn't have to agree with the servers'. |

#### Exclusive creates

A store that servers share makes its creations and claims atomic across all of them, writes chunks idempotently and durably, and stores only the first outcome of an upload, durably. The directory store creates the files that only one server may create, such as a claim or the outcome of an upload in its directory, in one step that fails if the file exists: an exclusive create, `O_CREAT | O_EXCL` on Linux and macOS. The file server decides it for all of its clients over SMB, and over NFS from version 3.

A server finds out whether another server has created a file by opening it. The times that tell whether a claim or a write of a chunk is alive are in the content of its file, so each server gets the latest renewal, whatever file attributes its client caches.

#### Client caches of shares

The clients of shares also cache that a file was not there, and they cache the contents of directories. The directory store lists directories to find the chunks of an upload and the writes of its chunks, and to find the outcome of a finished upload among the user's outcomes. A server that misses a file that another server has just created can:

- claim a run while a chunk is written on the other server;
- write a chunk of a run that the other server has claimed;
- answer a request for an upload that has just finished on the other server as for one that doesn't exist.

The directory store relies on clients that ask the file server instead:

| Client | Settings |
| --- | --- |
| Windows (SMB) | `FileNotFoundCacheLifetime` and `DirectoryCacheLifetime` of 0, which `Set-SmbClientConfiguration -FileNotFoundCacheLifetime 0 -DirectoryCacheLifetime 0` sets. They are 5 and 10 seconds by default. |
| Linux (NFS) | The mount option `lookupcache=positive`, and close-to-open consistency, which is the default (`cto`). By default, a missing file is cached for up to a minute. |
| Linux (SMB) | `0` in `/proc/fs/cifs/LookupCacheEnabled`, for all mounts. Otherwise, a missing file is cached for a second. |
| macOS (NFS) | The mount option `nonegnamecache`, which turns off the cache of missing files. |
| macOS (SMB) | Directories are cached for 30 to 60 seconds (`dir_cache_min` and `dir_cache_max` in `/etc/nsmb.conf`), and `nsmb.conf` documents no setting that turns the cache off. |

## Failures and Cleanup

A failure of the store, such as a share that can't be reached for a moment, is logged, and the request fails with `503` (`upload-store-unavailable`) and a `Retry-After` of 2 seconds, which the toolkit's client retries. A completion whose stream has started ends with that error as its error record.

#### Claims that can't be released

Take a claim of a run that didn't take place, or that can take place again. If the store can't release that claim, such as while another process has it open, the claim would lapse and end the upload as interrupted. So the server keeps it renewed and releases it again every 2 seconds, for up to 10 minutes or until the application stops. Meanwhile it answers the upload's chunks and completions with the same `503`.

Other servers take the claim for a running run: they report the upload as processing, wait for it with pings, and answer its chunks with `409` (`upload-closed`). The directory store's renewal fails along with its release while another process has the claim open or the share can't be reached. So its claim lapses once its lease runs out, about 30 to 45 seconds after the run. The releases made again therefore cover a hold or an outage shorter than that.

The directory store keeps a claim in the same way when the claim backs off from a chunk that is being written and can't be removed. Every server takes it for a running run meanwhile.

#### Cleanup

When the app starts and every five minutes, the hosted service:

- removes expired uploads and outcomes;
- ends the runs whose claims have lapsed as interrupted, and with a process-local store also the runs that a previous process left;
- removes what is left of failed creations and deletions;
- corrects the counts of the open uploads.

A correction that fails, such as while the short-lived store can't be reached, is logged at the Error level, in one entry for the cleanup however many counters failed, and the rest of the cleanup goes on.

The directory store removes the directories that creations left, and the reservations of idempotency keys that 4.x kept, which uploads no longer have. It also completes the uploads that a server left finished in their directories, such as a server that stopped while it finished an upload: it copies each outcome to the user's outcomes, if it is not there yet, and removes the directory. It also removes the directories of uploads that 4.x finished, whose outcomes are not kept (see [Upgrading to 5.0](../upgrading/upgrading-to-5.md)).

## Further Reading

These articles cover the related topics in more depth:

- [Receiving Uploads](../guides/uploads.md) - Upload endpoints and the stores they use.
- [Running Multiple Servers](../guides/multiple-servers.md#uploads) - Sharing uploads between servers.

</div>
