<div class="article">

# Upgrading to 7.0

This guide covers upgrading an app from 5.x, and `Singulink.Net.Http.Api.Client.WinUI` 6.0, to 7.0. Every package now shares one version: the others go from 5.1.1 straight to 7.0 to line up past `Singulink.Net.Http.Api.Client.WinUI`, which was at 6.0, and no public API was removed or changed.

## Before Upgrading

- Clients send an `Idempotency-Key` header on their `POST`, `PUT`, `PATCH` and `DELETE` requests by default (see [Making Requests Safe to Repeat](../guides/idempotency-keys.md)). A browser app that calls a service on another origin needs the service's CORS policy to allow the header: <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> does, and an app with a CORS policy of its own adds it, or the app's client turns the keys off with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SendsIdempotencyKeys>.
- Over the wire, a 5.x service ignores the header, and a 7.0 service runs the requests of 5.x clients, which send none, as before.
- `Singulink.Net.Http.Api.Client.WinUI` supports Uno Platform 7 only; 5.0.1 was its last version for Uno Platform 6.

## Next Steps

Continue with these related articles:

- [Making Requests Safe to Repeat](../guides/idempotency-keys.md) - Idempotency keys on the service and the client.

</div>
