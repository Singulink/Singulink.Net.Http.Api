<div class="article">

# Session Lifecycle

This article states the lifecycle of a session: how it is validated without a store lookup, when it is refreshed and rotated, how concurrent requests and reconnecting connections are tolerated, how stolen cookies are detected, and what happens when a session ends.

### Two representations of a session

A session exists in two places:

| | The session record | The session cookie |
| --- | --- | --- |
| Where | In the store. The library sees it as a <xref:Singulink.Net.Http.Api.Service.SessionRecord>. | With the client. |
| Is | The source of truth for whether the session is alive. | A snapshot. |
| Holds | The refresh time, expiry time, generation counter, and the device and IP address that last refreshed it. | The application's **session token**, with the user's identity and whatever else the service captured, and next to it the library's copy of the record's refresh info at the time the cookie was issued: the refresh time, the validity period, the generation and whether the session is persistent. |

The cookie is serialized to JSON and encrypted with ASP.NET Core data protection, so clients cannot read or forge it. The library maintains the refresh info itself, so the token only holds the application's data, and the application only builds a token when a session starts or when the data in it is out of date.

## Validation Without a Lookup

On most requests the service only decrypts and deserializes the cookie. Three checks then happen without touching the store:

| Check | Rule |
| --- | --- |
| Origin | The request's `Origin` header, if present, must be an allowed origin. This blocks cross-site request forgery, which cookie-based sessions are otherwise exposed to. Signing in checks it too. |
| User ID precondition | The precondition query parameter must match the token's user, unless the endpoint made it optional. |
| Refresh due | A refresh is due from the cookie's refresh time plus <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter?displayProperty=nameWithType>, or plus its validity period if that is shorter. |

If nothing is due and nothing is forced, the endpoint runs with the token as-is. The token is cached for the rest of the request, so retrieving it from several parameters or from a hub costs nothing extra, except that every retrieval that forces validation looks the session up again.

## Periodic Refresh

When a refresh is due, the service performs a single store lookup at the start of the request with <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.GetSessionAsync*?displayProperty=nameWithType>, which answers two questions at once:

1. **Liveness.** No record means the session is over. The request proceeds as anonymous, and the cookie is cleared, except on a browser's request, which keeps a cookie that was due (see [Ending Sessions](#ending-sessions)). A session whose record's sliding expiry has passed, or whose record is past its maximum lifetime (see below), is over too, and its record is also removed from the store.
2. **Current data.** The store returns a replacement token in the <xref:Singulink.Net.Http.Api.Service.SessionLookupResult`1> if the data captured in the token has changed since it was created, typically by comparing a token version. Stores usually fold this into the same query that loads the record, so the two questions cost one round trip.

A replacement token takes effect right away, with the record's existing refresh info, so the endpoint never runs on a token the store already knows is out of date. The endpoint then runs with the current token.

#### Deferred refresh

The refresh itself is deferred until the response starts:

1. The service builds a <xref:Singulink.Net.Http.Api.Service.SessionRecord> holding the current device and IP address, a new refresh time and expiry time, and the next generation.
2. It hands the record to <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.TryRefreshSessionAsync*?displayProperty=nameWithType>. The write is conditional on the stored generation still being the one that was validated at request start, so it is a single statement with no second lookup.
3. If the write succeeds, the new refresh info goes into the cookie next to the (now current) token, and the new cookie goes out with the response.
4. If it fails, another request refreshed or ended the session in the meantime. Nothing is written and no cookie is issued, since that request's response already delivered the current cookie to the client.

Deferring the store write and the cookie avoids rotating the session for a request that then fails, and keeps the endpoint on one consistent token for its whole duration. If an endpoint sets or clears the token itself (for example sign-out), the deferred refresh is skipped.

Each store operation, the lookup at request start and the write at response start, runs in a service scope of its own, so a store's database context is never shared with the endpoint's.

### Sliding expiry

Each refresh moves the expiry time to a full expiry period after that moment. A session that is used at least once per expiry period never expires, while an abandoned one expires after <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.TempSessionExpiry?displayProperty=nameWithType> or <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.PersistentSessionExpiry?displayProperty=nameWithType>. Expiry is always judged by the record in the store, not by the cookie.

### Maximum lifetime

Sliding expiry alone lets a session in regular use last forever. <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.MaxTempSessionLifetime?displayProperty=nameWithType> and <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.MaxPersistentSessionLifetime?displayProperty=nameWithType> optionally cap how long a session lasts after sign-in, however active it is. Both are off by default.

| Rule | |
| --- | --- |
| Measured from | <xref:Singulink.Net.Http.Api.Service.SessionRecord.CreatedUtc?displayProperty=nameWithType>, which the store records when each session is created and returns from <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.GetSessionAsync*?displayProperty=nameWithType>. The creation time never changes: the refreshed <xref:Singulink.Net.Http.Api.Service.SessionRecord> carries over the value that was loaded. |
| Checked | Like expiry, only when the session is validated against the store: on a periodic refresh or a forced validation. |
| When it passes | The session ends exactly like an expired one: the same store lookup detects it, the record is removed through <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.InvalidateSessionAsync*?displayProperty=nameWithType>, the cookie is cleared as for an expired session (see [Ending Sessions](#ending-sessions)), and the request proceeds as anonymous. |
| In active use | A cookie's validity period never extends past the limit. When a cookie's validity period ends before its refresh interval does, the cookie is due for a refresh when its validity period ends. So a session in active use ends at its first request after the limit. |
| Near the end | A refresh never extends a session past its maximum lifetime. When less than a full expiry period remains, the refreshed record's expiry time is the limit, and the cookie of a persistent session expires then too, rather than a full expiry period later. The expiry time handed to the application at sign-in is capped the same way. |
| During a request | If the limit passes while a request runs, between validation and the deferred refresh, the session is not refreshed and the next validation ends it. |
| A shortened limit | Validation compares the time with the record's <xref:Singulink.Net.Http.Api.Service.SessionRecord.ExpiresUtc?displayProperty=nameWithType>, and also with the end of the maximum lifetime as it is configured at that time. So a session ends at a limit that was shortened after its record was last written. |

## Generations and Theft Detection

Every refresh increments the record's generation, and the new cookie carries the new value. A cookie whose generation no longer matches the record is therefore one that was issued before a later refresh. On the next validation such a cookie is rejected and the session is invalidated, unless one of the rules below accepts it.

That is what limits the damage from a stolen cookie: once the legitimate client refreshes, the copy stops working, and if the thief refreshes first, the legitimate client's next validation ends the session for both. Rotation is only meaningful because refreshes are infrequent; forced validation (below) deliberately does not rotate so that security-sensitive endpoints can be called freely.

### Grace period

Rotation would break legitimate clients if it were strict. Two situations produce a valid client holding the previous generation:

- **Concurrent requests.** Two requests are sent with the same cookie; the first response rotates the session, and the second was already in flight with the old cookie.
- **Reconnecting connections.** A long-lived connection such as a SignalR hub was established with a cookie that an HTTP request has since refreshed. The toolkit's client presents the current cookie when reconnecting, but a request can still race a refresh.

A cookie that is behind the record is accepted or rejected as follows:

| Cookie | Outcome |
| --- | --- |
| Exactly one generation behind, from the same device (as described by the User-Agent header), within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.PreviousGenerationGracePeriod?displayProperty=nameWithType> after the rotation | Accepted. The cookie is brought in line with the record's refresh info before the endpoint runs, and the current generation is reissued to the client without a store write or another rotation. |
| Of any older generation, when the record was refreshed after the cookie was last known to be current. The cookie was last known to be current when it was read and not due for a refresh, or when the session was last validated. | Accepted. This covers a SignalR connection, which keeps the cookie of its handshake while the client's requests refresh the session, and a request whose session another request refreshes while it runs. |
| Already behind the record when it was read, other than as above | Rejected: it gets no such allowance. |
| Two or more generations behind when it is read | Rejected. |
| From a different device | Rejected. |

The IP address is deliberately not compared, since mobile devices change networks constantly.

The conditional refresh write closes the other side of the race. If two requests validate the same generation and both reach their deferred refresh, only the first write succeeds; the second sees that the generation moved on and issues nothing. So the session is never rotated twice for one refresh interval, and a client can never be pushed more than one generation behind by its own concurrent requests.

> [!NOTE]
> With a refresh interval well above the grace period, such as the default ten minute <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter?displayProperty=nameWithType> and two minute grace period, a legitimate client can only fall behind by one generation, and a stolen cookie is detected within one refresh interval.

## Forced Validation

Endpoints declared with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.ForceValidate> perform the liveness lookup even when no refresh is due; everything else is the same as a periodic refresh. A replacement token takes effect before the endpoint runs, and the cookie is reissued with it.

No rotation occurs, and nothing is written to the store unless a periodic refresh also happens to be due, so losing the response is harmless. An endpoint that forces validation, such as one for permanent deletions, sees an access change as soon as the store does, and concurrent requests are unaffected however many endpoints use it.

## Ending Sessions

A request that finds the session ended continues without a session and the cookie is cleared, so an endpoint that requires a session responds with `401 Unauthorized` (`sign-in-required`).

#### Cookie of an ended session

A request can have run while a sign-in on the device replaced its session, and its response would then delete the new session's cookie. So the service doesn't always clear the cookie:

| Request | Cookie of the ended session |
| --- | --- |
| A browser's request with a cookie that was due for the lookup. The service tells a browser's request by its fetch metadata (`Sec-Fetch-Site`, which current browsers send). | Kept. Such a cookie stays due, so the session is looked up whenever a request reads it, until a sign-in or sign-out replaces the cookie. |
| A browser's request without fetch metadata | Cleared. |
| A request whose cookie a forced validation found ended before it was due | Cleared. |
| Any other request | Cleared. |

For the same reason, a response reissues a cookie, such as with a replacement token, only if the session is still in the store when the response starts.

#### Stores that throw

To give the client a reason, such as a disabled account, a store throws an <xref:Singulink.Net.Http.Api.UnauthorizedApiException> from <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.GetSessionAsync*> instead of returning `null`. The library invalidates the session through <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.InvalidateSessionAsync*>, clears the cookie, and fails the request with that exception.

#### Hubs and streams

In a SignalR connection, or a streaming response that has already started, the cookie can no longer be cleared: the client receives the exception, and its requests find the session gone when they next validate it, as below. When a recheck of an open SignalR connection ends the session, it also tells the toolkit's client that the session ended, which ends it on the device (see [Rechecking Open Connections](hub-connections.md#rechecking-open-connections)).

#### When the end is noticed

| Where | Notices that the session ended |
| --- | --- |
| Requests | When they next validate the session against the store, which they do when the cookie is due for a refresh: within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> (10 minutes by default) of the change, on any server. |
| Endpoints with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.ForceValidate?displayProperty=nameWithType> | Right away, since they validate the session on every request. |
| Open SignalR connections | At their next session check, unless their rechecks are turned off (see [Rechecking Open Connections](hub-connections.md#rechecking-open-connections)). |

## Calls to the Store

The calls to <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.InvalidateSessionAsync*?displayProperty=nameWithType> get these cancellation tokens:

| Call | Cancellation token |
| --- | --- |
| In a request | The request's. |
| When signing out | Not cancelled. |
| When ending the previous session at sign-in | Not cancelled. |
| After `GetSessionAsync` threw in a request | Not cancelled. |
| In the rechecks of SignalR connections | A token of their own. |

## What Changes Are Reflected When

The model implies a bounded staleness window that is worth being explicit about:

| Change | Requests see it | Hub connections see it |
| --- | --- | --- |
| **Session ended elsewhere** (sign-out from another device, a deleted record, a store that returns `null`) | At the next periodic refresh or forced validation, since only the store lookup sees it. Until then, requests with the session's cookie are accepted, on every server: for at most <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter?displayProperty=nameWithType> after the session was last refreshed. | With session revalidation, they are closed at their next check, within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter?displayProperty=nameWithType> plus about a minute after their session was last checked. Without it, they stay open. |
| **Maximum lifetime reached** | At the next periodic refresh or forced validation. | At their next check, as for an ended session. |
| **Captured data changed** (roles, memberships, anything in the token) | At the next periodic refresh or forced validation, whichever comes first, the store replaces the token before the endpoint runs. | When the store returns a replacement token at a check (see [Rechecking Open Connections](hub-connections.md#rechecking-open-connections)). |
| **Data the token does not capture** | Always current, because the endpoint queries it. | Always current. |

Take a token that captures what common requests need to be authorized, with a token version that changes whenever any of that data changes. It authorizes those requests without a lookup, and is brought up to date within a refresh interval. Endpoints that force validation see changes right away.

A token version only brings the data in the token up to date; ending sessions is the store's job (see [Ending Sessions](#ending-sessions)).

## Further Reading

These articles cover the related topics in more depth:

- [Implementing Sessions](../guides/session-handling.md) - Implementing the token, record and store.
- [Sessions on the Device](client-sessions.md) - How the client keeps the cookie and ends the session on the device.
- [Hub Connections and Sessions](hub-connections.md) - The sessions of SignalR connections.

</div>
