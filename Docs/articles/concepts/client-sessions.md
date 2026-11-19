<div class="article">

# Sessions on the Device

This article states when the toolkit's client takes the session cookie of a response, when it ends the session on the device, and how the tabs of a browser share a session. [Building API Clients](../guides/api-clients.md#session-persistence) shows how an app keeps its session.

## Which Responses Change the Session

The client takes the session cookie that a response sets or clears only if the response's request sent the current token. So when a sign-in replaces the session while a request runs, the late response of that request changes nothing. The responses of a sign-in and a sign-out are the exception (see [Session-Change Header](#session-change-header)):

| Response | Native client | Browser |
| --- | --- | --- |
| A response whose request sent the current token | Its cookie is taken. | The browser applies the cookies of responses in the order they arrive. |
| A late response of a request whose session was replaced while it ran | Changes nothing. | Applied by the browser, but the service keeps and reissues cookies so that it doesn't delete or replace the new session's cookie in most cases (see [In the Browser](#in-the-browser)). |
| A sign-in's or sign-out's response | Its cookie is taken in any order (see below). | Applied by the browser. |

A native client takes the cookie that a sign-in's or sign-out's response sets or deletes even when another response came first:

- A response of the replaced session ended the session on the device. That ending calls <xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> first.
- A refresh of the session that a sign-out ends.

> [!CAUTION]
> Between a sign-in and a sign-out, the last response wins: a sign-in sent while a sign-out still runs can lose its new session on the device if the sign-out's response arrives last. The new session then stays in the store until it expires. Waiting for the sign-out to finish before signing in again avoids it.

## Session-Change Header

The response of <xref:Singulink.Net.Http.Api.Service.SessionContext`1.SignInAsync*?displayProperty=nameWithType> has a `Session-Change: sign-in` header, and the response of <xref:Singulink.Net.Http.Api.Service.SessionContext`1.SignOutAsync*> a `Session-Change: sign-out` header.

The toolkit's native clients take the session cookie that such a response sets or deletes, whatever session the device has by then. Another response can arrive first and change that session:

| Response | Can be preceded by |
| --- | --- |
| A sign-in's | A response of the replaced session, such as a refresh, a deletion or a `sign-in-required` error. |
| A sign-out's | A refresh of the session. |

Only these two values count: a header with another value doesn't mark a response. A native client also counts a sign-in's response as the start of a session. The hub connections that wait for a new session after theirs ended start again with it (see [Waiting for a New Session](hub-connections.md#waiting-for-a-new-session)).

In the browser, which applies the cookie itself, the client doesn't read the header, and <xref:Singulink.Net.Http.Api.Service.WebApplicationExtensions.UseAllowedOrigins*> doesn't expose it to pages of other origins. Other clients can ignore it.

## When the Session Ends on the Device

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> is called when the session ends on the device:

- when a response clears the cookie;
- when a request, streaming response or hub connection that used the current token fails with `sign-in-required`;
- when <xref:Singulink.Net.Http.Api.Client.ApiClientBase.ClearSessionToken*> drops a token.

The service ends the session on the device by clearing the cookie. Hub connections and streaming responses that have started can't clear it, so a <xref:Singulink.Net.Http.Api.UnauthorizedApiException> with the `sign-in-required` error code (<xref:Singulink.Net.Http.Api.ApiErrorCodes.SignInRequired>) ends the session on the device as well, unless the token has changed since the request or connection used it.

#### Exceptions of the token callback

The session token changed callback runs when the session ends. An exception that it throws propagates to the request or call that ended the session. With hub connections:

| The error that ends the session | An exception of the callback |
| --- | --- |
| Closes a hub connection or makes it reconnect | Doesn't keep the connection's <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Closed> or <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnecting> handlers from running: it is thrown after them, to the event of the underlying `HubConnection`. |
| Fails a start, even one that the hub refuses after the handshake | Is thrown by the start instead of the error. |

## In the Browser

On browser platforms (WebAssembly) the browser's cookie jar holds the session, and the token is never visible to the client:

| Member | In the browser |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.SessionToken> | `null`. |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.IsPersistentSession> | `false`. |
| The session token changed callback | Never called. |
| <xref:Singulink.Net.Http.Api.Client.ApiClientBase.ClearSessionToken*> | Does nothing. |

Requests are sent with credentials included.

#### Which errors end the session

The client can't tell which session an error ended. So it calls <xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> for every `sign-in-required` error and session-ended report of:

- a request that began after the last <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*>;
- a hub connection that last connected after the last <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*>.

The errors and reports of the others concern the session that the new one replaced.

A request that begins, or a connection that connects, between the response that starts a session and the call to <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> counts as one of the previous session. An error of the previous session that is handled before the call still ends the session on the device, such as the error of a request of that session that fails while the sign-in runs. Only <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> reports a new session (see [Signing In and Restoring a Session](../guides/api-clients.md#signing-in-and-restoring-a-session)).

#### Late responses

The browser applies the cookies of responses in the order they arrive. The service keeps the cookie of a browser's request when the request finds its session ended and the cookie is due. It also reissues a cookie only while the cookie's session exists. So the late response of a request of the previous session doesn't delete or replace the new session's cookie in most cases:

| Late response | The new session's cookie |
| --- | --- |
| Of a request whose cookie was due, from a browser that sends fetch metadata | Kept. |
| Of a forced validation of a cookie that isn't due | Deleted. |
| From a browser that doesn't send fetch metadata | Deleted. |

See [Ending Sessions](session-token-model.md#ending-sessions) for the rules on the service.

#### Tabs

The tabs of a browser share its session cookie, so a sign-in in one tab replaces the session of all of them, and a sign-out in one tab ends it in all of them.

The hub connections of the ended session close at their next session check, on every server alike, up to <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> and a minute later. They close with `sign-in-required`, since the check can't tell a replaced session from one that ended otherwise (see [Rechecking Open Connections](hub-connections.md#rechecking-open-connections)). A connection with <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected> that the hub had accepted doesn't end the session in its tab then. Instead:

1. It tries again with the browser's cookie once a session starts in its tab, or 5 seconds after the close.
2. With the same user's session, it connects again.
3. With another user's session, a hub that checks the connection's user ID precondition refuses it with a <xref:Singulink.Net.Http.Api.UserChangedApiException>. The connection then waits for the next session start in the tab, or for a request of the tab with its precondition that succeeds. A connection without a precondition connects with that session instead.
4. Only a refusal with `sign-in-required`, when the browser has no session, ends the session in the tab. <xref:Singulink.Net.Http.Api.Client.ApiClientBase.OnSessionEnded*> is then called in that tab.
5. The connection then waits for a session start in its tab. Meanwhile it tries the browser's cookie again, which a sign-in in another tab can have set: every 5 minutes, and at once when a request of the tab with the connection's user ID precondition succeeds, at most once every 30 seconds.

A tab without such connections isn't told, and its requests carry the browser's cookie. [Waiting for a New Session](hub-connections.md#waiting-for-a-new-session) has the full rules of these tries.

### Reporting a new session

<xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> reports the new session to the hub connections that wait for one after theirs ended (see [Waiting for a New Session](hub-connections.md#waiting-for-a-new-session)). The client also reports it itself, on non-browser platforms only:

| Reported by | Native client | Browser |
| --- | --- | --- |
| A response that sets the session cookie while the client has none | Yes. | No. |
| A sign-in's response that sets the session cookie (the service marks it with a `Session-Change` header) | Yes. | No. |
| A call to <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*> | Yes. | Yes, and only the call, since the browser holds the cookie. |

## Further Reading

These articles cover the related topics in more depth:

- [Building API Clients](../guides/api-clients.md) - Keeping the session on the client.
- [Session Lifecycle](session-token-model.md) - Refresh, rotation and the end of a session on the service.
- [Hub Connections and Sessions](hub-connections.md) - How hub connections wait for a new session.

</div>
