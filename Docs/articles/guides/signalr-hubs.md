<div class="article">

# SignalR Hubs

The toolkit adds strongly typed contracts, session integration and typed error reporting to SignalR hubs. This guide covers declaring a hub contract, using it on the server and the client, streaming, and authorizing connections.

### Packages

| Package | Has |
| --- | --- |
| `Singulink.Net.Http.Api` | The contract definitions, so a data contracts assembly can declare them without depending on ASP.NET Core. |
| `Singulink.Net.Http.Api.Service` | The server extensions. |
| `Singulink.Net.Http.Api.Client.SignalR` | The client connection. |

## Declaring a Hub Contract

A contract is a static class of definitions. Each definition captures the message name and the argument types, so both sides get compile-time checking of both. The name is taken from the declaring member automatically through <xref:System.Runtime.CompilerServices.CallerMemberNameAttribute>, so a definition is just `= new()`:

```csharp
public static class DocumentHub
{
    // Client to server
    public static HubMessage<Guid?, bool> UpdatePresence { get; } = new();
    public static HubMethod<long, DocumentSnapshot> Subscribe { get; } = new();
    public static HubStream<long, DocumentChange> Changes { get; } = new();

    // Server to client
    public static HubMessage<IReadOnlyList<PresenceInfo>> PresenceUpdated { get; } = new();
    public static HubMethod<string, string> RequestDraft { get; } = new();
}
```

There are three kinds:

| Kind | Variants | What it is |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.HubMessage> | Generic variants up to four arguments | Fire-and-forget, in either direction. |
| <xref:Singulink.Net.Http.Api.HubMethod`1> | Variants with up to four arguments plus the result | Invoked and returns a result, in either direction. |
| <xref:Singulink.Net.Http.Api.HubStream`1> | Variants with up to four arguments plus the item type | Streams items from the server to the client. |

A definition does not record its direction. A message sent from a client is handled by a hub method with the same name; a message sent from the server is handled by a client handler registered for the definition. Pass an explicit name to the constructor when the member name must differ from the wire name, for example to keep compatibility with existing clients.

> [!TIP]
> A hub method that takes its name from the definition, as with `[HubMethodName(nameof(DocumentHub.UpdatePresence))]`, fails to compile on the server too when the definition is renamed.

## Using the Contract on the Server

Hub methods are named after the client-to-server definitions and take the same argument types. Server-to-client messages are sent with <xref:Singulink.Net.Http.Api.Service.HubClientProxyExtensions.SendAsync*>, and methods are invoked on a single client with <xref:Singulink.Net.Http.Api.Service.HubClientProxyExtensions.InvokeAsync*>:

```csharp
public sealed class DocumentEditHub : Hub
{
    private long DocumentId => long.Parse((string)Context.GetHttpContext()!.Request.RouteValues["documentId"]!, CultureInfo.InvariantCulture);

    public async Task UpdatePresence(Guid? itemId, bool hasUnsavedEdits)
    {
        var snapshot = PresenceTracker.Update(Context.ConnectionId, itemId, hasUnsavedEdits);
        await Clients.Group(GroupName(DocumentId)).SendAsync(DocumentHub.PresenceUpdated, snapshot);
    }

    public Task<DocumentSnapshot> Subscribe(long documentId) => ...;

    // A HubStream is implemented by a hub method returning IAsyncEnumerable of the item type.
    public async IAsyncEnumerable<DocumentChange> Changes(long documentId, [EnumeratorCancellation] CancellationToken cancellationToken) { ... }

    public Task<string> GetDraftFromEditor(string editorConnectionId) =>
        Clients.Client(editorConnectionId).InvokeAsync(DocumentHub.RequestDraft, "latest", Context.ConnectionAborted);

    private static string GroupName(long documentId) => $"document-{documentId}";
}
```

Client-to-server streaming needs no definition of its own: SignalR streams an <xref:System.Collections.Generic.IAsyncEnumerable`1> argument on a message or method to the server automatically.

#### Reporting hub errors as API errors

Register <xref:Singulink.Net.Http.Api.Service.ApiExceptionHubFilter> to report exceptions to clients as the same typed errors as HTTP requests. The filter covers exceptions thrown by hub methods, during streaming and while connecting, and the registered <xref:Singulink.Net.Http.Api.Service.IApiExceptionHandler> maps them:

```csharp
services.AddSignalR(options => options.AddApiExceptionFilter());
```

Without the filter, SignalR masks exception details and the client receives a generic `HubException`. With it, an <xref:Singulink.Net.Http.Api.ApiException> thrown from a hub method arrives on the client as the same exception type, and unexpected exceptions are logged with a reference ID by the handler. See [Reporting and Catching Errors](exception-handling.md).

#### Authorizing connections with the session

<xref:Singulink.Net.Http.Api.Service.HubCallerContextExtensions.GetRequiredSessionTokenAsync*> retrieves the session token for the connection. Call it in `OnConnectedAsync` to authorize the connection and join the appropriate groups:

```csharp
public override async Task OnConnectedAsync()
{
    var token = await Context.GetRequiredSessionTokenAsync<SessionToken>();

    // With the hub filter, the client's start fails with this exception.
    if (!await CanReadAsync(token, DocumentId))
        throw new ForbiddenApiException("You do not have access to this document.");

    await Groups.AddToGroupAsync(Context.ConnectionId, GroupName(DocumentId));
}
```

With the hub filter registered, a connection rejected this way surfaces on the client as the typed exception, which fails the connection's start (see [Using the Contract on the Client](#using-the-contract-on-the-client)). SignalR logs each refusal at Error level (see [What SignalR Logs](../concepts/hub-connections.md#what-signalr-logs)).

#### Rechecking the sessions of open connections

In an app that registers SignalR, session handling rechecks the sessions of open connections against the session store and closes the connections of sessions that have ended. To turn the rechecks off, set <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RevalidateHubConnections?displayProperty=nameWithType> to `false`:

```csharp
services.AddHttpSessionHandling<SessionToken, SessionStore>(options => options.RevalidateHubConnections = false);
```

How the checks work, what they send to the client and how they keep a session alive are described in [Rechecking Open Connections](../concepts/hub-connections.md#rechecking-open-connections).

## Using the Contract on the Client

A client deriving from <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase> creates connections with <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase.CreateHubConnection*>. It returns an <xref:Singulink.Net.Http.Api.Client.ApiHubConnection>, which shares the client's session and, like the client's requests, has its user ID precondition in the URL:

```csharp
public ApiHubConnection CreateDocumentEditConnection(long documentId) =>
    CreateHubConnection($"documents/{documentId}/edit-hub");
```

The connection exposes only the typed API:

| To | Use |
| --- | --- |
| Register handlers | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.On*> |
| Send a message without waiting | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.SendAsync*> |
| Send a message and wait for the server, with the result for methods | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.InvokeAsync*> |
| Read a stream | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StreamAsync*> |

For example:

```csharp
await using var connection = client.CreateDocumentEditConnection(documentId);

// Handlers of server-to-client messages and methods.
connection.On(DocumentHub.PresenceUpdated, presence => UpdatePresenceList(presence));
connection.On(DocumentHub.RequestDraft, (string kind) => Editor.GetDraftText());
connection.Closed += error => { ShowDisconnected(error); return Task.CompletedTask; };

// Completes once the hub has accepted the connection.
await connection.StartAsync();

var snapshot = await connection.InvokeAsync(DocumentHub.Subscribe, documentId);
await connection.SendAsync(DocumentHub.UpdatePresence, selectedItemId, false);

await foreach (var change in connection.StreamAsync(DocumentHub.Changes, documentId, cancellationToken))
    ApplyChange(change);
```

#### Starting a connection

<xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*?displayProperty=nameWithType> completes once the service confirms that the hub accepted the connection (see [Confirming Connections](../concepts/hub-connections.md#confirming-connections)), and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.State> is `Connecting` until then:

| Case | Result |
| --- | --- |
| The hub's `OnConnectedAsync` throws, or the connection is lost before the confirmation | The start fails: <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*> throws the exception, as for a start that fails before the handshake, and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Closed> doesn't occur. |
| The start is cancelled before the hub accepts the connection | The connection is stopped. |
| The start is cancelled after the hub accepted the connection | The start completes, as SignalR's start does once it connected. |
| A start follows a stop | The start waits until the close of the stopped connection is handled. SignalR reports that close after its stop returns. |

> [!IMPORTANT]
> The connection is made for the toolkit's services: with a service that doesn't send the confirmation, the start doesn't complete.

#### Errors

Errors that the hub filter reports arrive as follows:

- Invocations, stream enumeration and a start that the hub refuses throw the matching <xref:Singulink.Net.Http.Api.ApiException>.
- When the service closes a connection that it accepted, the error is delivered through <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Closed?displayProperty=nameWithType>.

Other hub errors remain `HubException` instances. An error with the `sign-in-required` error code ends the session on the device, as for requests. An error that the store ends the session with does not (see [How a Hub Error Ends the Session](../concepts/hub-connections.md#how-a-hub-error-ends-the-session)).

#### Transports

Connections use the WebSockets transport without a negotiate request (<xref:Microsoft.AspNetCore.Http.Connections.Client.HttpConnectionOptions.SkipNegotiation>). Other transports and Azure SignalR Service need the negotiate request, which the `configureOptions` callback of <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase.CreateHubConnection*> turns back on by setting `SkipNegotiation` to `false`.

Without negotiation, the client does not receive a connection ID, so <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.ConnectionId?displayProperty=nameWithType> and the argument of <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnected> are `null`, and stateful reconnect is off.

#### Reconnecting and staying connected

A connection reconnects automatically with SignalR's default policy (override <xref:Singulink.Net.Http.Api.Client.SignalRApiClientBase.CreateHubConnectionBuilder*?displayProperty=nameWithType> to change it). After it loses its connection, it tries again immediately and after 2, 10 and 30 seconds, and then gives up and raises <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Closed>. As for a start, a reconnect counts once the service confirms that the hub accepted it, and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnected> occurs then. A reconnect that the hub refuses closes the connection without it. A <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*> that fails throws, and the connection doesn't try again.

With <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected?displayProperty=nameWithType>, the connection keeps trying until the app stops or disposes it:

| Case | With StayConnected |
| --- | --- |
| A start fails, such as when the service can't be reached or a proxy answers the WebSocket handshake with a `503` while the service restarts | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*> doesn't throw: it raises <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnecting> with the exception and returns. |
| A start fails with an API error that isn't transient, other than one that ends the session, or with a `HubException` | <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*> still throws. |
| The automatic reconnect gave up, or the connection closes otherwise | It starts the connection again. The attempts are spaced like the automatic reconnect's (see [Reconnecting and Staying Connected](../concepts/hub-connections.md#reconnecting-and-staying-connected)). |
| The service closes or refuses the connection with an error that isn't transient (see <xref:Singulink.Net.Http.Api.Client.ApiFailures.IsTransient*?displayProperty=nameWithType>), such as a <xref:Singulink.Net.Http.Api.ForbiddenApiException> thrown in `OnConnectedAsync` | The connection stays closed. <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StartAsync*> throws the error when it comes from that start, and <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Closed> reports the others. |
| An error ends the session | The connection waits for a new session instead (see [Waiting for a new session](#waiting-for-a-new-session)). |

Messages that the service sends while the connection isn't connected aren't delivered later. Here the app reloads its notifications when the connection reconnects:

```csharp
var connection = client.CreateNotificationsConnection();
connection.StayConnected = true;
connection.On(NotificationHub.Notified, notification => Notifications.Insert(0, notification));

// Messages sent while the connection was down are lost, so reload what they would have changed.
connection.Reconnected += _ => ReloadNotificationsAsync();

await connection.StartAsync();
```

#### Waiting for a new session

With <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.StayConnected>, a connection whose session ended waits for a new session on the device, and then starts again. Meanwhile <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.State> is `Reconnecting`. Once the connection starts again, <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.Reconnected> occurs, so the handler that reloads the notifications above also runs after the wait.

The app reports a new session with <xref:Singulink.Net.Http.Api.Client.ApiClientBase.NotifySessionStarted*>, as the sign-in methods in [Signing In and Restoring a Session](api-clients.md#signing-in-and-restoring-a-session) do. In the browser, whose tabs share the session cookie, the connection also tries the browser's cookie from time to time. [Waiting for a New Session](../concepts/hub-connections.md#waiting-for-a-new-session) has the full rules.

#### Handlers on the app's thread

Handlers run on the thread that receives the message, as in SignalR. Set <xref:Singulink.Net.Http.Api.Client.ApiHubConnection.SynchronizationContext?displayProperty=nameWithType> to run them, and the handlers of the connection's events, on a synchronization context, such as the one of an app's UI thread:

```csharp
connection.SynchronizationContext = SynchronizationContext.Current;
```

The connection waits for each handler, and for the task that an asynchronous handler returns, before it handles the next message, with or without a synchronization context.

#### Disposing

<xref:Singulink.Net.Http.Api.Client.ApiHubConnection.DisposeAsync*> stops the connection, and the attempts to start it again. A connection that fails to close, such as with a failed close handshake, is disposed without an exception.

<xref:Singulink.Net.Http.Api.Client.ApiHubConnection.UnderlyingConnection?displayProperty=nameWithType> exposes the SignalR `HubConnection` for anything the typed API does not cover. Errors from direct use of it are not translated.

## Next Steps

Continue with these related articles:

- [Reporting and Catching Errors](exception-handling.md) - The handler that maps hub exceptions.
- [Implementing Sessions](session-handling.md) - The session the hub authorizes against.
- [Hub Connections and Sessions](../concepts/hub-connections.md) - Confirmation, rechecks, reconnects and waiting for a new session in detail.
- [Error Response Format](../concepts/error-format.md) - How hub errors are encoded.

</div>
