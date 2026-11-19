<div class="article">

# Common Problems

This page lists symptoms that services and clients built with the toolkit run into, each with its cause, the fix and the page that has the details.

## Sessions

#### Everyone is signed out after a restart or a deployment

**Cause:** a cookie can only be read with the data protection keys it was encrypted with. Unless the app chooses where the keys are kept, ASP.NET Core keeps them in a default location that depends on the host, and on some hosts that location doesn't survive a restart.

**Fix:** keep the keys in a place that survives restarts, such as with `PersistKeysToFileSystem`:

```csharp
services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo("/srv/example-api/keys"));
```

See [Keeping the keys of the cookie](session-handling.md#keeping-the-keys-of-the-cookie).

#### Users appear signed out whenever the load balancer switches servers

**Cause:** without a shared key ring, a server cannot read the session cookie that another issued.

**Fix:** give every server the same application name and a key ring in shared storage (see [Sharing the Key Ring](multiple-servers.md#sharing-the-key-ring)).

#### Everyone is signed out after the token type was renamed

**Cause:** the cookie's data protection purpose includes the full name of the token type, so renaming the token type or moving it to another namespace signs everyone out.

**Fix:** set <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.DataProtectionPurpose?displayProperty=nameWithType> to the previous purpose, such as `Singulink/Session[MyApp.Sessions.SessionToken]` (see [Keeping the keys of the cookie](session-handling.md#keeping-the-keys-of-the-cookie)).

#### Browser users are signed out once their token grows

**Cause:** browsers silently drop a cookie that is larger than 4,096 bytes, counting its name, value and attributes. A token with a list, such as the user's memberships, can take the cookie over that size as the list grows. Session handling logs an error with the cookie's size and the token type when it sends such a cookie.

**Fix:** keep the token small, and query data that grows instead of keeping it in the token (see [Size of the cookie](session-handling.md#size-of-the-cookie)).

#### A signed-out user can still make requests for a while

**Cause:** the cookie is self-contained, and requests check it against the store only when it is due for a refresh, within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> (10 minutes by default).

**Fix:** this is by design. Endpoints for sensitive actions force validation, which sees the change at once (see [How Sessions Work](../start/how-sessions-work.md#10-minute-window)).

## Requests

#### A string body gets a 415

**Cause:** the client sends a string content as text (`text/plain`), and minimal API endpoints read a `[FromBody] string` parameter as JSON.

**Fix:** send the string as JSON with <xref:System.Net.Http.Json.JsonContent.Create*?displayProperty=nameWithType> (see [Content](api-clients.md#content)).

#### All clients share one rate limit, or no client is limited

**Cause:** behind a proxy, such as a reverse proxy, a load balancer or Cloudflare, every request comes from the proxy, so all clients share one limit. The proxy's address is usually private, so with <xref:Singulink.Net.Http.Api.Service.ClientRateLimitOptions.ExemptPrivateNetworks> every request is exempt instead. The first request from a private or loopback address with a forwarding header is logged as a warning, once for each limit.

**Fix:** apply the forwarded client address before rate limiting runs (see [Rate Limiting](rate-limiting.md)).

#### A page on another origin gets a network error while the service starts behind Cloudflare

**Cause:** until Cloudflare's IP ranges are available, the Cloudflare middleware refuses every request with a `503` (`cloudflare-ranges-unavailable`). The response is written before the CORS middleware runs, so it has no CORS headers and pages on other origins cannot read it. This only happens when the ranges could not be downloaded at startup and there is no usable saved copy.

**Fix:** seed the saved copy of the ranges, so that new servers and containers start with ranges (see [Requests before the ranges are available](cloudflare.md#requests-before-the-ranges-are-available)).

## Hubs

#### A hub connection never finishes starting

**Cause:** the toolkit's client waits for a confirmation that the toolkit's service sends once the hub has accepted the connection. With a service that doesn't send it, such as a 3.x service, the start doesn't complete.

**Fix:** connect to services built with the current toolkit (see [Starting a connection](signalr-hubs.md#starting-a-connection)).

#### SignalR logs an Error every 5 minutes

**Cause:** a browser tab without a session tries the browser's cookie every 5 minutes with each of its hub connections that have <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected>. The hub refuses each try, and SignalR logs each refusal at Error level.

**Fix:** none is needed: the entries are expected while a tab stays without a session (see [What SignalR Logs](../concepts/hub-connections.md#what-signalr-logs)).

## Uploads

#### The app fails to start with an error about uploads

| Cause | Fix |
| --- | --- |
| No upload store is registered. | Register the directory store with <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddDirectoryUploadStore*>, or a store of your own (see [Choosing a Store](uploads.md#choosing-a-store)). |
| Session handling isn't registered for the token type. | Register it (see [Implementing Sessions](session-handling.md)). |
| Another process holds the lock of a process-local directory, such as the previous worker process while IIS recycles an application pool with overlapping, which IIS does by default. | Turn overlapped recycling off for the pool (`disallowOverlappingRotation="true"`) (see [Process-Local and Shared](../concepts/directory-upload-store.md#process-local-and-shared)). |
| The upload store is shared, and the uploads short-lived store is process-local. | Share the uploads short-lived store too (see [Uploads](multiple-servers.md#uploads)). |

#### Chunks over 28 MiB fail on IIS

**Cause:** IIS checks its own `maxAllowedContentLength` before ASP.NET Core runs. Its default of 30,000,000 bytes admits chunks of up to about 28 MiB, and code cannot raise it for an endpoint. It limits direct uploads in the same way.

**Fix:** raise `maxAllowedContentLength` in IIS's configuration, or keep the service's largest chunk size (<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxChunkSize>) under it (see [Request Size Limits](../concepts/upload-limits.md#request-size-limits)).

#### The client makes completions again while the handler runs

**Cause:** the toolkit's client makes a completion again when the completion sends nothing for the client's completion idle timeout, 60 seconds by default. A ping interval of the handler that is longer than that leaves the completion silent for longer.

**Fix:** keep the ping interval (<xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.CompletionPingInterval>, 10 seconds by default) well under the client's completion idle timeout (see [Pings](../concepts/upload-runs.md#pings)).

</div>
