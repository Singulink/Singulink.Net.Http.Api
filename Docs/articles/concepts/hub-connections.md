<div class="article">

# Hub Connections and Sessions

This article states how the toolkit's hub connections are confirmed, which session cookie they use, how the service rechecks their sessions, and how they reconnect and wait for a new session. [SignalR Hubs](../guides/signalr-hubs.md) shows how to use them.

## Confirming Connections

SignalR completes its handshake before it runs the hub's `OnConnectedAsync`, which can still refuse the connection. So the service confirms each connection that the hub accepts:

1. <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddApiResponseHandling*> and <xref:Singulink.Net.Http.Api.Service.ServiceCollectionExtensions.AddHttpSessionHandling*> each add a hub filter, once.
2. Once the hub's `OnConnectedAsync` has succeeded, the filter sends the connection a message named `Singulink.Net.Http.Api.Connected`, without arguments.
3. The toolkit's client counts the connection as connected once the message arrives.

Other clients have no handler for the message. SignalR clients log it as a warning, and otherwise ignore it.

The filter is added after the filters that the app adds to the hub options, so it runs inside them, and around the filters of a single hub and the hub itself.

> [!CAUTION]
> If an app's filter in the hub options fails in its code after the hub's `OnConnectedAsync`, it closes a connection that the client has already counted as connected. The client reports this as a close.

## Which Cookie a Connection Uses

Hub methods get the session token from the cookie that the connection was established with, which a connection cannot refresh:

| Case | The session is looked up in the store |
| --- | --- |
| The cookie's refresh is due | As for a request, but only once on each connection. |
| A call with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.ForceValidate> | On every call, which uses the replacement token that the store returns. |
| A connection that connects with a due cookie, with session revalidation | When it connects (see [Rechecking Open Connections](#rechecking-open-connections)). |

Without revalidation, the connection reads its cookie when the session is first retrieved on it. A hub that first retrieves the session in a hub method, after the client's requests have refreshed the session, then presents a cookie of an older generation. That ends the session as a replayed cookie once <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.PreviousGenerationGracePeriod> has passed since the refresh.

The connection always presents the client's current session token when connecting or reconnecting, so a session refreshed by an HTTP request between reconnects does not invalidate the session.

## Rechecking Open Connections

With session revalidation (<xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RevalidateHubConnections?displayProperty=nameWithType>, on by default in an app that registers SignalR), the service checks the sessions of connections when they connect and while they are open, and closes the connections of sessions that have ended.

#### When a connection connects

When a connection connects with a cookie that is due for a refresh, the service validates the session against the store before the hub's `OnConnectedAsync`. It does so as retrieving the session would, but without the origin and user ID precondition checks:

| Result | The connection |
| --- | --- |
| The session has ended | Is left without a session. |
| The store throws an <xref:Singulink.Net.Http.Api.UnauthorizedApiException> | Fails. The client receives the exception as the API exception filter reports exceptions, whether that filter is added or not. |

#### While a connection is open

The service keeps the session token of each connection that has a session when it connects; connections without one are not tracked. About once a minute, it looks up with <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.GetSessionAsync*?displayProperty=nameWithType> the sessions of the connections that were last checked at least <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter?displayProperty=nameWithType> ago:

| The session | The check |
| --- | --- |
| Has ended (see [Ending Sessions](session-token-model.md#ending-sessions)), has expired or has reached its maximum lifetime | Closes the connection, and the other connections with its session token, whether they are due or not (see [Closing a connection](#closing-a-connection)). |
| Is alive | Keeps it alive: its expiry time is moved to a full expiry period after the check, capped at the end of its maximum lifetime, through <xref:Singulink.Net.Http.Api.Service.ISessionStore`1.TryRefreshSessionAsync*?displayProperty=nameWithType>. An open connection counts as use of its session, so a live session does not expire while the connection is open. |
| Is alive, and the store returns a replacement token | The connection's hub methods get the replacement token from then on. |

When a check keeps a session alive, the session's refresh time and generation stay the same, since a connection cannot deliver a new cookie to the client. Requests judge the session by the store's record, so the client's cookie stays valid for its next request, which refreshes the session as usual. If a request refreshes the session while it is being checked, the session is looked up again.

#### Closing a connection

When the check finds a connection's session ended, the service first sends the connection a message named `Singulink.Net.Http.Api.SessionEnded` with one argument: the error that ended the session, in the format of hub errors (see [Error Response Format](error-format.md#signalr-hubs)). The error is one of these:

- `401` with `sign-in-required`, even for a session that a sign-in replaced, since the check can't tell that from one that ended otherwise;
- the <xref:Singulink.Net.Http.Api.UnauthorizedApiException> that the store ended the session with.

| Client | What happens |
| --- | --- |
| The toolkit's client | Closes the connection when it receives the message, and ends the session on the device. In the browser, a connection with <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected> first tries the browser's cookie (see [Waiting for a New Session](#waiting-for-a-new-session)). |
| Other clients | Have no handler for the message, which SignalR clients log as a warning. They see the connection close without an error after 5 seconds. |

A connection that is still open 5 seconds after the message is aborted. Meanwhile, its hub method calls fail with the error.

When one of the other clients reconnects, a session check that validates the session against the store rejects the connection with `401 Unauthorized` (`sign-in-required`). The check validates the session when the cookie is due for a refresh or the check forces validation. Otherwise the new connection is rechecked once its cookie is due.

Session handling adds the type info of the message's argument to the payload options of SignalR's JSON protocol, after the app's resolvers, in the service and in the connections that <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase> creates. So the message doesn't depend on the app's type info.

#### Which ends close connections

A session ends its connections at their next check however it ends:

- with a sign-out (<xref:Singulink.Net.Http.Api.Service.SessionContext`1.SignOutAsync*>);
- with a sign-in that replaces it;
- with a validation of a request that ends it, such as when the store throws an <xref:Singulink.Net.Http.Api.UnauthorizedApiException>;
- when the app removes it from its store, such as another session of the user.

Each server checks the connections that it has in the same way, so a connection is closed within about <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> and a minute of the end of its session, whichever server the request that ended it reached.

> [!NOTE]
> The checks end connections, and don't revoke cookies: a client that connects again with the cookie of an ended session is accepted until the cookie is due for a refresh, as above, unless the hub forces validation.

## How a Hub Error Ends the Session

How an error of a hub connection ends the session on the device depends on where it comes from:

| Error | On the device |
| --- | --- |
| An error with the `sign-in-required` error code | Ends the session, as for requests, unless the client's session token has changed since the connection's handshake, such as when a request refreshed the session. A later request then ends it when it validates the session against the store (see [Sessions on the Device](client-sessions.md)). |
| The store ends the session by throwing an <xref:Singulink.Net.Http.Api.UnauthorizedApiException> (see [Ending Sessions](session-token-model.md#ending-sessions)) in a hub method or the check of a connecting connection | The session is removed from the store, but a connection cannot clear the client's cookie, and the store's error code is its own. The client keeps its session token until a request validates the session, which ends it with `sign-in-required`. |
| The service's recheck of an open connection ends the session | Ends the session, whatever the error code (see [Rechecking Open Connections](#rechecking-open-connections)). |

A request validates the session when the cookie is due for a refresh or the endpoint forces validation.

## Reconnecting and Staying Connected

A connection with <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected> spaces its attempts to start again like the automatic reconnect's:

| Attempt | Delay |
| --- | --- |
| The first after a close | Immediate. |
| The second, third and fourth | 2, 10 and 30 seconds after the attempt before. |
| The ones after that | Every 30 seconds. |
| After a start that failed | The failed start counts as the first attempt. |
| After the automatic reconnect gave up | Every 30 seconds. |
| After a start or close with an API error that has a retry time (<xref:Singulink.Net.Http.Api.ApiException.RetryAfter>), such as a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> thrown in `OnConnectedAsync` | At least that long. |

A connection that closes less than 30 seconds after it started, such as when the hub's `OnConnectedAsync` fails with a transient error, counts as a failed attempt. So the attempts after its close continue with the next delay instead of starting over.

<xref:Singulink.Net.Http.Api.Client.ApiHubConnection.State> is `Reconnecting` meanwhile, and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnected> occurs once the hub accepts the connection. An attempt that the hub refuses after the handshake counts as a failed attempt, without the event.

## Waiting for a New Session

With <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected>, these connections wait for a new session on the device, and then start again:

- a connection that the service closes or refuses because its session ended, with an <xref:Singulink.Net.Http.Api.UnauthorizedApiException> with the `sign-in-required` error code;
- a connection whose session the service's recheck found ended (see [Rechecking Open Connections](#rechecking-open-connections)). It waits with the error that the service sent, and doesn't try to start again before the new session.

While a connection waits:

- <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.State> is `Reconnecting`.
- <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnecting> reports the error, unless the connection was already reconnecting.
- The API client reports the end of the session with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*>, as for requests.

Once the connection starts again, <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnected> occurs. In the browser, a connection that last connected before the last <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> doesn't report its session's end, since that session was replaced. It starts again with the browser's current session, without waiting for a new one (see [Sessions on the Device](client-sessions.md#in-the-browser)).

#### Spacing after a wait

| Attempt | Delay |
| --- | --- |
| One that a session start leads to | At once, whatever delay the attempts before it had reached. The attempts after it are spaced as after the close of a connection that was stable. |
| One that the end of a wait without a session start leads to, such as the browser's timed tries of its cookie below | Waits out its delay. |
| One that a request leads to | Doesn't wait out its delay. |

#### What counts as a new session

The API client reports a new session:

- when a response sets the session cookie while the client has none;
- when a sign-in's response sets the session cookie (the service marks such a response with a `Session-Change` header);
- when the app calls <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*>.

In the browser, which holds the session cookie, only the call reports one. The sign-in methods in [Signing In and Restoring a Session](../guides/api-clients.md#signing-in-and-restoring-a-session) make that call. A session that started after the connection last connected counts too.

### In the browser

In the browser, whose tabs share the session cookie, another tab can have signed in without the tab being told. A connection that the hub had accepted, and that closes because its session ended with `sign-in-required`, doesn't end the session in its tab yet:

1. It tries again with the browser's cookie once a session starts in the tab, or 5 seconds after the close, whichever is first.
2. With the same user's session, it connects again. With another user's session, a hub that checks its user ID precondition refuses it (see [Another user's session](#another-users-session)).
3. Only a refusal with `sign-in-required` ends the session in the tab.
4. After such a refusal, or a start or an automatic reconnect that the hub refuses with `sign-in-required`, the connection waits for a session start in its tab. Meanwhile it tries the browser's cookie again every 5 minutes, without ending the session in the tab again.

#### Tries that requests lead to

During either wait, and during the wait of a connection that the hub refused with another user's session, the tab's requests can lead to a try sooner. The connection tries the browser's cookie at once when a request:

- is of a client that shares the connection's session;
- began during the wait;
- gets a successful response from the service;
- has the connection's user ID precondition (see [User ID Preconditions](../guides/api-clients.md#user-id-preconditions)).

The try doesn't wait out the delay that the connection's attempts have reached, and that delay stays as it is. A connection without a precondition tries after a request with any precondition, since it connects with the browser's session, whoever's it is. A connection with a precondition, by contrast, is refused with another user's session. Requests without a precondition don't lead to a try.

The response doesn't show that the browser has a session, since the service only checks the session of a request whose endpoint retrieves it. A refused try that a response led to is handled like a refused timed try. A connection makes such a try at most once every 30 seconds. After a response that comes less than 30 seconds after its last such try, it waits until the 30 seconds have passed and then tries.

#### Connections without a precondition or a session

A hub that retrieves the session accepts a connection without a user ID precondition only with <xref:Singulink.Net.Http.Api.Service.SessionAccessOptions.OptionalUserIdPrecondition?displayProperty=nameWithType>. Such a connection connects after the end of its session with the browser's session, whoever's it is.

When the browser has no session, a hub that accepts connections without one, such as with <xref:Singulink.Net.Http.Api.Service.HubCallerContextExtensions.GetSessionTokenAsync*>, accepts the connection without a session. It does so even for a connection with a precondition, since the precondition is only checked against a session. The session's end isn't reported in the tab then.

The service doesn't track a connection without a session (see [Rechecking Open Connections](#rechecking-open-connections)), so a later sign-in or sign-out doesn't affect it: it stays without a session until it connects again.

### Another user's session

The new session can be another user's. A hub that retrieves the session in `OnConnectedAsync`, as in [Authorizing connections with the session](../guides/signalr-hubs.md#authorizing-connections-with-the-session), then refuses a connection of a child client with a user ID precondition (see [User ID Preconditions](../guides/api-clients.md#user-id-preconditions)). It is refused with a <xref:Singulink.Net.Http.Api.UserChangedApiException> whose <xref:Singulink.Net.Http.Api.UserChangedApiException.ExpectedUserId> is the connection's precondition.

| Connection | After the refusal |
| --- | --- |
| With <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected> | Waits for the next session start, as after the end of its session, and tries again. It connects once the session is its user's again. With another user's session it is refused once more and waits again, so each session start leads to at most one attempt. |
| Without it | Closes. |
| Without a precondition | Isn't refused: it connects with the new user's session. |

In the browser, the tab's requests with the connection's precondition that succeed also lead to an attempt (see [Tries that requests lead to](#tries-that-requests-lead-to)). So a sign-in of the connection's user in another tab brings the connection back at the tab's next such request, or at a session start in the tab.

A connection that wraps a `HubConnection` of the app's own (see <xref:Singulink.Net.Http.Api.Client.ApiHubConnection>) has no API client to share a session with. It handles the error like the other errors that aren't transient instead.

## What SignalR Logs

SignalR logs each connection that `OnConnectedAsync` refuses as it logs any exception thrown there: at Error level with the exception and its stack trace, under the category `Microsoft.AspNetCore.SignalR.HubConnectionHandler` ("Error when dispatching 'OnConnectedAsync' on hub."). The toolkit's API errors are logged there like other exceptions.

Each try of a tab without a session is a WebSocket handshake that the hub refuses when it retrieves the session in `OnConnectedAsync`. When the browser still has the cookie of an ended session, and that cookie is due for a refresh or the hub validates it, the refusal comes after a lookup in the session store. So these tries lead to log entries:

| Connection | Error entries |
| --- | --- |
| Each connection with <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected> of a tab that stays without a session | One 5 seconds after its check ends the session. Then one every 5 minutes, 12 an hour. And up to one more every 30 seconds while the tab's requests with the connection's user ID precondition, or with any for a connection without one, succeed without a session, such as those of endpoints that don't retrieve it. |
| A connection that the hub refused with another user's session | One at each session start in its tab. And up to one every 30 seconds while the tab's requests with its user ID precondition succeed, which they only do with another user's session at endpoints that don't retrieve the session. |

## Further Reading

These articles cover the related topics in more depth:

- [SignalR Hubs](../guides/signalr-hubs.md) - Declaring hub contracts and using connections.
- [Sessions on the Device](client-sessions.md) - When the client ends the session on the device.

</div>
