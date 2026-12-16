# Singulink.Net.Http.Api Version History

## Version 7.0.2

- Fixed: `PasskeyCeremonyPrefetch.RunAsync` and `DeviceLinkWaiter.WaitForApprovalAsync` could call their delegates on a thread pool thread instead of in the caller's synchronization context, so a native app's passkey prompt, for example, could fail because it wasn't shown from the UI thread

## Version 7.0.1

- Fixed: on Linux and macOS, with the directory store, an upload created with the ID of one that was still being removed, such as one that was cancelled a moment ago, could be lost: its file and record were deleted along with the earlier one
- Fixed: when the destination was on another volume reached through a symbolic link, or on Windows through a junction or a folder the volume is mounted in, `UploadedFile.MoveToAsync` with the directory store or a `TestUploadedFile` copied the file while holding a thread until the copy was done, and couldn't be cancelled
- Fixed: the device of a session (`SessionContext.Device`, `GetClientDevice`, `SessionRecord.Device`) from Samsung Internet, Amazon Silk, DuckDuckGo or the Facebook or Instagram app named Chrome or was the whole `User-Agent` header instead of that browser or app; a stored session takes the new name at its next refresh

Requires Singulink.IO.FileSystem 3.5 or later. Service apps also need MyCSharp.HttpUserAgentParser 4.0.1 or later, `Client.WinUI` apps outside the browser System.Security.Cryptography.ProtectedData 11.0.1 or later, and apps on the .NET Standard 2.0 build, such as .NET Framework apps, System.Text.Json, System.Net.Http.Json, Microsoft.Bcl.AsyncInterfaces and Microsoft.Bcl.TimeProvider 11.0.1 or later.

## Version 7.0

Write requests can now be made safe to repeat with idempotency keys: each write request carries a key, and a request that arrives again with the same key gets the first one's response without the endpoint running again. See [Making Requests Safe to Repeat](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/guides/idempotency-keys.html).

Clients now send an `Idempotency-Key` header on write requests by default. Browser apps that call a service on another origin need the service's CORS policy to allow it: `UseAllowedOrigins()` already does, and a service with a CORS policy of its own must add it, or the app's client must turn the keys off. See [Upgrading to 7.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-7.html).

All packages now share one version number: the packages that were at 5.1.1 go straight to 7.0, the next major version after `Client.WinUI` 6.0. No public API was removed or changed. Mixed versions work over the wire: a 5.x service ignores the header that 7.0 clients send, and a 7.0 service handles 5.x clients, which send no keys, as it did before.

### Breaking changes

- Clients send an `Idempotency-Key` header on write requests by default (turn it off with `ApiClientBase.SendsIdempotencyKeys`)
- In Windows App SDK apps, `SessionTokenStore` refuses a name with a leading space, which earlier versions accepted

### Fixes

- An iOS app could be signed out at its next launch after its session was refreshed while the device was locked, since the keychain refused to store the refreshed token; the token's keychain item is now available from the first unlock after the device starts (existing items change at their next write)
- On platforms other than Windows App SDK, `SessionTokenStore` refused names that aren't valid file names on Windows, though it stores no file there

### New

- `AddIdempotencyKeys<TSessionToken>()` and `UseIdempotencyKeys()` on the service, with `IdempotencyKeyOptions`, and `DisableIdempotencyKeys()` and `[DisableIdempotencyKeys]` to leave endpoints out
- `ApiClientBase.SendsIdempotencyKeys` to turn off the `Idempotency-Key` header, and `IdempotencyKeys` to run an operation again with the keys of its earlier attempt
- Error codes `idempotency-key-invalid`, `idempotency-key-mismatch`, `idempotency-key-in-progress` and `idempotency-key-response-too-large`; `ApiFailures.IsTransient` is `true` for `idempotency-key-in-progress`
- `ShortLivedStoreKeys.IdempotencyKeys`, with a health check and `httpapi.idempotency.*` metrics
- `MemoryShortLivedStoreOptions.WhenFull` to evict the oldest entries instead of refusing writes, with `ShortLivedStoreUsage.EvictedEntries`, `LastEvictionUtc` and the `httpapi.short_lived_store.evictions` metric
- `UploadProgress.IsWaitingForResponse`, `true` while an upload waits for the response to a request without file content; a change of it alone is reported too

Requires `System.Text.Json` 10.0.16 or later, for two security fixes.

## Version 5.1.1

- Fixed: the directory store could fail the creation of an upload as unavailable while another process, such as a virus scanner, had a file of the new upload open for a moment
- Fixed: the directory store could fail to move a complete upload's file while another process, such as a virus scanner, had it open for a moment

## Version 5.1

- New `ChunkedUploadEndpointOptions.UserIdResolver` to get the user of an upload endpoint's requests from the request instead of the session

## Version 5.0.1

- Fixed: the directory store could leave a finished or deleted upload reading as open when it couldn't remove the upload's record file at the time, such as while another process had it open

## Version 5.0

Breaking changes, mostly in chunked uploads: see [Upgrading to 5.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-5.html).
