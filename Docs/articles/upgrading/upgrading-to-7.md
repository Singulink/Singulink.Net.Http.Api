<div class="article">

# Upgrading to 7.0

This guide covers upgrading an app from 5.x, and `Singulink.Net.Http.Api.Client.WinUI` 6.0, to 7.0. All packages now share one version number, 7.0, which is the next major version after `Singulink.Net.Http.Api.Client.WinUI` 6.0. No public API was removed or changed.

## What to Change

Most apps upgrade without changes. These have something to do:

- **Browser apps that call a service on another origin.** Clients now send an `Idempotency-Key` header on their `POST`, `PUT`, `PATCH` and `DELETE` requests by default (see [Making Requests Safe to Repeat](../guides/idempotency-keys.md)), and browsers send it only if the service's CORS policy allows it.
  - A service that uses <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> needs no change: it allows the header.
  - A service with a CORS policy of its own must add `Idempotency-Key` to the policy's allowed headers (see [CORS](../guides/idempotency-keys.md#cors)), or the app must turn the keys off with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys>.
- **Windows App SDK apps that give `SessionTokenStore` a name with a leading space.** <xref:Singulink.Net.Http.Api.Client.SessionTokenStore> now throws an <xref:System.ArgumentException> for such a name, which earlier versions accepted, so use the name without the leading space. The token stored under the old name is left behind and not read, so a user who stayed signed in signs in again once.
- **Apps on Uno Platform 6.** `Singulink.Net.Http.Api.Client.WinUI` supports Uno Platform 7 only. An app on Uno Platform 6 stays on `Client.WinUI` 5.0.1 and the 5.x versions of the other client packages; its service can upgrade on its own.

## Other Changes

- Mixed versions work: 5.x services ignore the header, and 7.0 services handle 5.x clients as before.
- On iOS, the session token can now be read and written while the device is locked, from the first unlock after the device starts; before, only while the device was unlocked.

## Next Steps

Continue with these related articles:

- [Making Requests Safe to Repeat](../guides/idempotency-keys.md) - Idempotency keys on the service and the client.

</div>
