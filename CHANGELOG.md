# Singulink.Net.Http.Api Version History

## Version 7.0

Every package shares one version again: the other packages go from 5.1.1 straight to 7.0, with no 6.x, so that all nine line up past `Client.WinUI`, which was at 6.0. No public API was removed or changed, and the one change in behaviour is listed under Breaking changes. Over the wire, a 5.x service ignores the `Idempotency-Key` header that 7.0 clients send, and a 7.0 service runs the requests of 5.x clients, which send none, as before. See [Upgrading to 7.0](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/upgrading/upgrading-to-7.html).

Write requests can now be made safe to repeat with idempotency keys: a request that arrives again gets the first one's answer instead of running twice. See [Making Requests Safe to Repeat](https://www.singulink.com/Docs/Singulink.Net.Http.Api/articles/guides/idempotency-keys.html).

Clients send the keys by default. A browser app that calls a service on another origin needs the service's CORS policy to allow the `Idempotency-Key` request header: `UseAllowedOrigins()` does, and a service with a CORS policy of its own must add it, or the app's client must turn the keys off.

### Breaking changes

- Clients send an `Idempotency-Key` header on their write requests by default (`ApiClientBase.SendsIdempotencyKeys` returning `false` turns it off), so in a browser, write requests to a service on another origin fail unless its CORS policy allows the header

### Fixes

- An iOS app could be signed out at its next launch after its session was refreshed while the device was locked, since the keychain refused to store the refreshed token
- The iOS keychain item of the session token is readable while the device is locked once it has been unlocked since it was turned on, not only while unlocked (still kept off backups and other devices; existing items move over at their next write)
- `SessionTokenStore` checks its name as a file name only in Windows App SDK apps, where a name with a leading space is now refused; other platforms accept any name that isn't empty

### New

- `AddIdempotencyKeys<TSessionToken>()` and `UseIdempotencyKeys()` on the service, with `IdempotencyKeyOptions`, and `DisableIdempotencyKeys()` and `[DisableIdempotencyKeys]` to leave endpoints out
- `ApiClientBase.SendsIdempotencyKeys` to turn off the `Idempotency-Key` header, and `IdempotencyKeys` to run an operation again with the keys of its earlier attempt
- Error codes `idempotency-key-invalid`, `idempotency-key-mismatch`, `idempotency-key-in-progress` and `idempotency-key-answer-too-large`; `ApiFailures.IsTransient` is `true` for `idempotency-key-in-progress`
- `ShortLivedStoreKeys.IdempotencyKeys`, with a health check and `httpapi.idempotency.*` metrics
- `MemoryShortLivedStoreOptions.WhenFull`: a memory store can remove its oldest entries when it is full instead of refusing writes, with `ShortLivedStoreUsage.EvictedEntries` and `LastEvictionUtc` and the `httpapi.short_lived_store.evictions` metric
- `UploadProgress.IsWaitingForResponse`: an upload reports when a request without file content waits for its response, so progress is also reported when only that value changes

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
