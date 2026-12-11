# Singulink.Net.Http.Api Version History

## Version 7.0

Browser apps that call a service on another origin need the service's CORS policy to allow the `Idempotency-Key` request header, which clients now send on write requests by default. `UseAllowedOrigins()` already allows it. A service with a CORS policy of its own must add it, or the app's client must turn the keys off. See [Upgrading to 7.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-7.html).

Write requests can now be made safe to repeat with idempotency keys: a request that arrives again gets the first one's response, and the endpoint doesn't run again. See [Making Requests Safe to Repeat](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/guides/idempotency-keys.html).

All packages now share one version number: the packages that were at 5.1.1 go straight to 7.0, the next major version after `Client.WinUI` 6.0. No public API was removed or changed. Mixed versions work over the wire: a 5.x service ignores the header that 7.0 clients send, and a 7.0 service handles the requests of 5.x clients, which send none, as before.

### Breaking changes

- Clients send an `Idempotency-Key` header on write requests by default (turn it off with `ApiClientBase.SendsIdempotencyKeys`)
- In Windows App SDK apps, `SessionTokenStore` refuses a name with a leading space, which earlier versions accepted; on other platforms it now accepts any name that isn't empty

### Fixes

- An iOS app could be signed out at its next launch after its session was refreshed while the device was locked, since the keychain refused to store the refreshed token
- The iOS keychain item of the session token is now readable while the device is locked, once the device has been unlocked since it started, and still only on this device; existing items change at their next write

### New

- `AddIdempotencyKeys<TSessionToken>()` and `UseIdempotencyKeys()` on the service, with `IdempotencyKeyOptions`, and `DisableIdempotencyKeys()` and `[DisableIdempotencyKeys]` to leave endpoints out
- `ApiClientBase.SendsIdempotencyKeys` to turn off the `Idempotency-Key` header, and `IdempotencyKeys` to run an operation again with the keys of its earlier attempt
- Error codes `idempotency-key-invalid`, `idempotency-key-mismatch`, `idempotency-key-in-progress` and `idempotency-key-response-too-large`; `ApiFailures.IsTransient` is `true` for `idempotency-key-in-progress`
- `ShortLivedStoreKeys.IdempotencyKeys`, with a health check and `httpapi.idempotency.*` metrics
- `MemoryShortLivedStoreOptions.WhenFull` to evict the oldest entries instead of refusing writes, with `ShortLivedStoreUsage.EvictedEntries`, `LastEvictionUtc` and the `httpapi.short_lived_store.evictions` metric
- `UploadProgress.IsWaitingForResponse`, for when an upload waits on a request without file content (progress is also reported when only it changes)

Requires `System.Text.Json` 10.0.16 or later, which fixes two security advisories.

## Version 5.1.1

- Fixed: the directory store could fail the creation of an upload as unavailable while another process, such as a virus scanner, had a file of the new upload open for a moment
- Fixed: the directory store could fail to move a complete upload's file while another process, such as a virus scanner, had it open for a moment

## Version 5.1

- New `ChunkedUploadEndpointOptions.UserIdResolver` to get the user of an upload endpoint's requests from the request instead of the session

## Version 5.0.1

- Fixed: the directory store could leave a finished or deleted upload reading as open when it couldn't remove the upload's record file at the time, such as while another process had it open

## Version 5.0

Breaking changes, mostly in chunked uploads: see [Upgrading to 5.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-5.html).
