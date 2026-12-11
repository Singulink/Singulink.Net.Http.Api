<div class="article">

# Keeping State Between Requests

This guide covers the short-lived store, which keeps state between the requests of a flow: the toolkit's own, such as sign-in codes, and the app's, such as a setup ticket.

## What the Store Is For

<xref:Singulink.Net.Http.Api.Service.IShortLivedStore> keeps short-lived state between requests. Values are strings that expire after a lifetime. Each feature of the toolkit resolves its store with a key of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys>, and your service uses the store registered without a key (see [Running Multiple Servers](multiple-servers.md#short-lived-store)):

| Store | Keeps |
| --- | --- |
| The store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.SignIn> | Sign-in codes, device links and passkey ceremonies. |
| The store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.RateLimiting> | Rate limit counts. |
| The uploads short-lived store, of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.Uploads> | The counts of open chunked uploads, and the cancellations of uploads. |
| The store registered without a key | The state of your service's own flows. |

The store itself has six operations on whole keys (add if free, set, get, take, remove and count), which together cover one-time use, approve-once steps and attempt limits. The toolkit's keys start with `httpapi:`, so keys with a prefix of the app's own never clash with them.

## Your Own Flows

<xref:Singulink.Net.Http.Api.Service.ShortLivedState`1> keeps states of one type as JSON under a key prefix of your own, each for the same lifetime. It serializes them with the `JsonTypeInfo<T>` of a source-generated serializer context, so that trimming and AOT keep working. The prefix keeps each kind of state apart, so an ID presented to the wrong step of a flow finds nothing. A class derived from it can be registered as a service:

```csharp
public sealed record SetupTicket(string UserId);

[JsonSerializable(typeof(SetupTicket))]
internal sealed partial class AppJsonContext : JsonSerializerContext;

public sealed class SetupTickets(IShortLivedStore store, ILogger<SetupTickets> logger)
    : ShortLivedState<SetupTicket>(store, "my-service:setup-ticket:", AppJsonContext.Default.SetupTicket, TimeSpan.FromMinutes(15), logger);

// Step 1: hand out a ticket.
string ticket = await setupTickets.AddAsync(new SetupTicket(userId));

// Step 2: use it up.
var setup = await setupTickets.TakeAsync(command.Ticket) ?? throw new UnauthorizedApiException("The setup expired. Please start again.");
```

<xref:Singulink.Net.Http.Api.Service.ShortLivedState`1.AddAsync*> stores a state under a new random ID and returns the ID, for the client to present in the next step. The ID is 256 bits of randomness, so it also serves as the secret that protects the state.

| Method | Does |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedState`1.AddAsync*> | Stores a state under a new random ID and returns the ID. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedState`1.TakeAsync*> | Returns a state at most once, even when concurrent requests present the same ID. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedState`1.GetAsync*> | Reads a state without using it up. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedState`1.RemoveAsync*> | Removes a state without reading it. |

For an ID that does not have the form of a short-lived ID (see <xref:Singulink.Net.Http.Api.Service.ShortLivedId>), these methods return `null` or remove nothing, without a lookup. A stored value that cannot be read as the state, for example one that an earlier version of the service stored during a rolling deployment, counts as missing. If a logger is given, it is logged there as a warning.

<xref:Singulink.Net.Http.Api.Service.ShortLivedStoreExtensions> has the same operations, with the prefix and type info passed to each call. It also has <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreExtensions.TryAddAsync*>, which adds a state under an ID of your choosing, such as a user ID, only if it is free.

## Counting Attempts

<xref:Singulink.Net.Http.Api.Service.ShortLivedStoreExtensions.AcquirePermitAsync*> counts attempts in fixed windows and returns a <xref:Singulink.Net.Http.Api.Service.FixedWindowPermit>: whether a permit was acquired and, if not, how long until the window ends. Each key within a prefix has a count of its own, kept in the store, so a limit holds across all the servers that share it. Windows are measured by the clock that is passed in, here the registered <xref:System.TimeProvider>:

```csharp
// Keys are compared exactly: without the upper-casing, A@example.com and a@example.com would each have a limit of their own.
string email = command.Email.Trim().ToUpperInvariant();
var permit = await store.AcquirePermitAsync("my-service:setup-emails:", email, permitLimit: 3, window: TimeSpan.FromHours(1), timeProvider);

if (!permit.IsAcquired)
    throw new TooManyRequestsApiException("Too many emails were sent to this address. Please try again later.") { RetryAfter = permit.RetryAfter };
```

Windows start at fixed times on the clock (a one-hour window starts at every full hour), so every server counts the same window. Every attempt is counted, including the ones that acquire no permit. The store only receives a hash of the key, so a key such as an email address is not kept in it.

## Memory Store's Size

The default store, <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStore>, keeps everything in the memory of its server. With it, a service has up to five memory stores:

| Memory store | Holds about |
| --- | --- |
| The store of the app's own values | 256 MiB of values and counters. |
| The store of each key of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys> that a feature in use resolves | 64 MiB. |
| All of them together | Up to 512 MiB. |

Their sizes are set with <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStoreOptions.MaxSize> in bytes:

```csharp
// The store of the app's own values.
builder.Services.AddShortLivedStore(options => options.MaxSize = 64 * 1024 * 1024);

// A key's memory store, with the named options of its key.
builder.Services.Configure<MemoryShortLivedStoreOptions>(ShortLivedStoreKeys.Uploads, options => options.MaxSize = 32 * 1024 * 1024);
```

Everything that uses one store shares its size, so the app's values, the sign-in state, the rate limit counts, the counts of open uploads and the responses that idempotency keys remember each have a size of their own. The uploads short-lived store holds two counters for each user who has open uploads or had some in the last 15 minutes, and one for all users. It keeps each of these counters once for every machine whose servers count their own open uploads.

#### When a memory store is full

The size is an estimate: each entry counts 2 bytes per character of its key and value, plus about 120 bytes. When adding a value or starting a counter would go over it, the store first removes expired entries. If that does not make enough room, it does what <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStoreOptions.WhenFull> says:

| Setting | What the store does | Default for |
| --- | --- | --- |
| <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStoreFullMode.Refuse> | Refuses the write, as described below. | The store of the app's own values, and the store of every key of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys> except `IdempotencyKeys` |
| <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStoreFullMode.EvictOldest> | Removes the oldest-written values and counters, whatever their lifetimes, until the store, with the new entry, is at most 90% full. | The store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.IdempotencyKeys> |

A store that removes its oldest entries logs a warning when it does, at most once a minute, and still refuses a value or counter larger than the whole store.

```csharp
// The store of the app's own values.
builder.Services.AddShortLivedStore(options => options.WhenFull = MemoryShortLivedStoreFullMode.EvictOldest);
```

When a store refuses a write:

- the operation throws a <xref:Singulink.Net.Http.Api.ServiceUnavailableApiException> with the error code `short-lived-store-full` and a `Retry-After` of a minute, so the request receives a `503 Service Unavailable` error;
- a warning is logged, at most once a minute;
- a rate limit that cannot count a request refuses it with the same error;
- the creation of an upload of a user who has no counts fails with this error, while the counts of other users keep changing.

> [!NOTE]
> Reading, taking and removing values, and changing counters that already exist, always work in a full memory store.

#### Restarts

A restart of a server with the memory store interrupts the flows in progress, and empties the counts of open uploads until the first cleanup of uploads after the start (see [Limits of Open Uploads](../concepts/upload-limits.md#limits-of-open-uploads)).

## Shared Store

A store backed by shared storage, such as Redis or a database table, shares the state between the servers of a service. [Running Multiple Servers](multiple-servers.md#short-lived-store) shows how to register one, with a Redis sample and a database sample.

## Further Reading

These articles cover the related topics in more depth:

- [Running Multiple Servers](multiple-servers.md#short-lived-store) - Sharing the store between servers.
- [Sign-In Codes and Device Linking](sign-in-codes.md) - The sign-in flows that keep their state in the store.

</div>
