<div class="article">

# Upgrading to 7.0

This guide covers upgrading an app from 5.x, and `Singulink.Net.Http.Api.Client.WinUI` 6.0, to 7.0. All packages now share one version number, 7.0, which is the next major version after `Singulink.Net.Http.Api.Client.WinUI` 6.0. No public API was removed or changed.

## Before Upgrading

- Clients send an `Idempotency-Key` header on their `POST`, `PUT`, `PATCH` and `DELETE` requests by default (see [Making Requests Safe to Repeat](../guides/idempotency-keys.md)). A browser app that calls a service on another origin needs the service's CORS policy to allow the header. If the service has a CORS policy of its own, add `Idempotency-Key` to its allowed headers, or turn the keys off in the client with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys>. <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> already allows the header. Mixed versions work: 5.x services ignore the header, and 7.0 services handle 5.x clients as before.
- On iOS, the session token can now be read while the device is locked, once the device has been unlocked since it started; before, it could be read only while the device was unlocked.
- `Singulink.Net.Http.Api.Client.WinUI` supports Uno Platform 7 only; 5.0.1 was its last version for Uno Platform 6.

## Next Steps

Continue with these related articles:

- [Making Requests Safe to Repeat](../guides/idempotency-keys.md) - Idempotency keys on the service and the client.

</div>
