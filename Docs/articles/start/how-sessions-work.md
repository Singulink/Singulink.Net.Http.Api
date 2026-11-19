<div class="article">

# How Sessions Work

A session lives in two places, and most requests only look at one of them. This page explains what that means for your app: when a change to a session is seen, and how an endpoint sees it at once.

## Cookie and Record

| | The session cookie | The session record |
| --- | --- | --- |
| Where | With the client, sent with every request. | In your session store, typically a database table. |
| Holds | Your session token, with the user's identity and whatever else every request needs, next to the library's refresh info: when the session was last refreshed, its validity, its generation and whether it is persistent. | The refresh time, expiry time and generation, and the device and IP address that last refreshed it. |
| Is | A snapshot, encrypted so that clients can't read or forge it. | The source of truth for whether the session is alive. |

The cookie is self-contained, so the service authenticates most requests by decrypting it alone, without a database query. It looks at the record only now and then.

## What Happens on a Request

1. The service decrypts the cookie, which gives it the session token.
2. It checks that the request's `Origin` header, if it has one, is an allowed origin, which blocks cross-site request forgery.
3. It checks the user ID precondition: that the request is for the session's user.
4. It looks the session up in the store only if the cookie is due for a refresh (by default 10 minutes after the session was last refreshed) or the endpoint forces validation. The store can end the session, or replace the token with one that has current data.
5. The endpoint runs with the token. When the response starts, a cookie that was due is refreshed, and goes out with the response.

## 10-Minute Window

Since the service consults the store only when the cookie is due, a change to a session is seen by requests within <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> of the change, 10 minutes by default, on any server:

| Change | Requests see it | To see it at once |
| --- | --- | --- |
| The session ended elsewhere: a sign-out on another device, a deleted record, a store that returns `null` | At the next periodic refresh. Until then, requests with the session's cookie are accepted. | Force validation on the endpoint. |
| The session reached its maximum lifetime | At the next periodic refresh. | Force validation on the endpoint. |
| Data that the token captures changed, such as the user's role | At the next periodic refresh, when the store replaces the token. | Force validation on the endpoint. |
| Data that the token doesn't capture changed | At once, since the endpoint queries it. | |

An endpoint for a sensitive action, such as one for permanent deletions, forces validation, so that a user whose access was revoked moments ago cannot act on a token that still lists that access:

```csharp
static async Task DeletePermanentlyAsync(long id, [SessionAccess(SessionAccessOptions.ForceValidate)] SessionToken token, AppDbContext db)
{
    // The session was looked up in the store for this call, and the token has the user's current data.
}
```

Forced validation costs one store lookup per request, and does not rotate the session, so concurrent requests are unaffected.

> [!NOTE]
> SignalR connections keep the cookie they connected with. The service rechecks their sessions about once a minute, so it closes the connection of an ended session within about 10 minutes plus a minute (see [Hub Connections and Sessions](../concepts/hub-connections.md)).

## User ID Precondition

A client says on every request which user it is acting for, in the `if-userId` query parameter. A client that is still acting for a user who has since signed out, or been replaced by another user on the same device, is refused before the request does anything:

| The request | Fails with |
| --- | --- |
| Has no precondition | <xref:Singulink.Net.Http.Api.UserRequiredApiException> (`428`), unless the endpoint makes it optional, as a "get current session" endpoint does. |
| Is for another user than the session's | <xref:Singulink.Net.Http.Api.UserChangedApiException> (`412`). |

The toolkit's client adds the precondition to every request of a child client created for the user (see [User ID Preconditions](../guides/api-clients.md#user-id-preconditions)).

## Stolen Cookies

Every refresh moves the session to a new generation, and the new cookie carries it. The service rejects a cookie of an older generation and ends the session, apart from the cases of concurrent requests and open connections that [Session Lifecycle](../concepts/session-token-model.md#grace-period) lists. So once the legitimate client refreshes, a stolen copy stops working, and if the thief refreshes first, the legitimate client's next request ends the session for both. A cookie one generation behind is still accepted from the same device for a grace period, 2 minutes by default, for requests that were already on their way.

## Further Reading

[Session Lifecycle](../concepts/session-token-model.md) states every rule of refresh, rotation, the grace period and the end of a session. [Implementing Sessions](../guides/session-handling.md) shows how to write the token and the store.

</div>
