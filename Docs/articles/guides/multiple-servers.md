<div class="article">

# Running Multiple Servers

This guide covers running a service on several servers behind a load balancer, where each request can reach a different server: the session key ring that all servers must share, the short-lived store that keeps sign-in state, rate limit counts, the counts of open uploads and the answers of idempotency keys, the storage of chunked uploads, and the state that stays on each server.

### What servers share

A service built with the toolkit keeps very little state between requests, and all of it in three places:

| State | What it holds | Shared |
| --- | --- | --- |
| **The Data Protection key ring** | The keys that session tokens are encrypted and signed with, through ASP.NET Core Data Protection. | Every server must use the same keys to read the tokens the others issue (see [Sharing the Key Ring](#sharing-the-key-ring)). |
| **The short-lived stores** | Sign-in codes, device links, passkey ceremonies, rate limit counts, the counts of open chunked uploads and the answers of idempotency keys, in an <xref:Singulink.Net.Http.Api.Service.IShortLivedStore> that each feature resolves with a key of its own. | With stores that all servers share, any server can finish what another started (see [Short-Lived Store](#short-lived-store)). |
| **The upload store** | The uploads of services with [chunked uploads](uploads.md), in a directory or a store of their own. | With a directory or store that all servers share, any server can take any request of an upload (see [Uploads](#uploads)). |

Sessions themselves live in your session store (see [Implementing Sessions](session-handling.md)), which is usually your database and therefore shared already.

> [!IMPORTANT]
> The toolkit relies on the servers' clocks being synchronized: a server judges whether a session cookie is due for validation by the refresh time that another server wrote into it, and the rate limit windows start at the same times on every server.

A server whose clock lags behind accepts a cookie that is already due, for up to the time its clock lags after the cookie became due. That cookie can be a stale one that another server would reject.

## Sharing the Key Ring

This is standard ASP.NET Core configuration. Give every server the same application name and a key ring in shared storage:

```csharp
builder.Services.AddDataProtection()
    .SetApplicationName("MyService")
    .PersistKeysToFileSystem(new DirectoryInfo(@"\\fileserver\keys\my-service"));
```

`PersistKeysToStackExchangeRedis` (in `Microsoft.AspNetCore.DataProtection.StackExchangeRedis`) and `PersistKeysToDbContext` (in `Microsoft.AspNetCore.DataProtection.EntityFrameworkCore`) keep the keys in Redis or your database instead. `ProtectKeysWithCertificate` and similar methods protect the keys at rest. See [Configure ASP.NET Core Data Protection](https://learn.microsoft.com/aspnet/core/security/data-protection/configuration/overview) for all the options.

Without a shared key ring, a server cannot read the session cookie that another issued, so users appear signed out whenever the load balancer switches servers.

## Short-Lived Store

The store's types are in the `Singulink.Net.Http.Api.Service` namespace. The default store, <xref:Singulink.Net.Http.Api.Service.MemoryShortLivedStore>, keeps everything in the memory of one server, up to a size you can set (see [Memory store's size](short-lived-store.md#memory-stores-size)). Services that run on several servers register a store backed by storage they all share, such as Redis or a database table. Register it as a singleton, before or after the toolkit's registration methods:

```csharp
builder.Services.AddSingleton<IShortLivedStore, RedisShortLivedStore>();
builder.Services.AddDeviceLinks();
builder.Services.AddPasskeys<PasskeyStore>(options => builder.Configuration.GetSection("Passkeys").Bind(options));
```

Each feature of the toolkit resolves its store as a keyed service, with a key of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys>:

| Key | Store of |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.SignIn> | Sign-in codes, device links and passkey ceremonies. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.RateLimiting> | The per-client rate limits. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.Uploads> | Chunked uploads: the uploads short-lived store, which keeps the counts of open uploads and the cancellations of uploads. |
| <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.IdempotencyKeys> | Idempotency keys: the claims and answers of write requests. |

A store registered without a key, as above, is every feature's store, and the store of the app's own values. With the default memory store, each key has a memory store of its own instead, so that one feature can't take the memory of another (see [Memory store's size](short-lived-store.md#memory-stores-size)). A store registered for a key takes the place of that key's store, and one registered for `KeyedService.AnyKey` takes the place of every key's:

```csharp
builder.Services.AddKeyedSingleton<IShortLivedStore, RedisShortLivedStore>(ShortLivedStoreKeys.Uploads);
```

With only that key's store shared, the store of sign-in stays in the memory of each server. If the app has sign-in codes, it logs a warning about this when it starts (see [Mixing shared and process-local stores](#mixing-shared-and-process-local-stores)).

The toolkit serializes its own state, so a store only ever handles keys and string values, and never the toolkit's types. During a rolling deployment, state that one version stored and another cannot read is treated as missing and logged as a warning: the user sees an expired step and starts it again.

### Mixing shared and process-local stores

Each key's store can be shared or process-local (see <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.SharingMode>):

| Store | Process-local | Shared |
| --- | --- | --- |
| Sign-in | One server. A warning is logged when the app starts if another store, or the upload store, is shared: sign-in codes, device links and passkey ceremonies started on one server are not found on another. | Any server finishes what another started. |
| Rate limiting | Each server counts its own requests, so a client gets the limit on each server. | A client's limit holds across all servers. |
| Uploads | Each server counts its own open uploads. The app fails to start if the upload store is shared (see [Uploads](#uploads)). | The counts and cancellations of uploads are seen by all servers. |
| Idempotency keys | Each server remembers the answers of the requests it ran, so a request that reaches another server runs again. | Any server gives the answer of a request that another server ran. |

A shared store doesn't prove that there are several servers: there may be one server whose stores move to Redis one at a time. So a process-local store of sign-in next to shared ones only gets a warning. The app's own store, registered without a key, isn't checked.

### Operations

A store has six operations, and reports its usage. Values expire after a lifetime, and an expired value behaves as if it did not exist. Each operation must be atomic across all servers:

| Operation | What it does |
| --- | --- |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.TryAddAsync*> | Adds a value under a key, unless the key already has one. Returns whether it was added, so only one of several servers adding the same key succeeds. |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.SetAsync*> | Sets the value of a key, replacing a value or a counter it holds, with the lifetime counted from now. The key has a value throughout. |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.GetAsync*> | Gets the value of a key. |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.TakeAsync*> | Gets and removes the value of a key. A value is returned at most once, even when servers take it at the same moment. |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.RemoveAsync*> | Removes the value of a key. |
| <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.IncrementAsync*> | Adds an amount to a counter and returns the new count. A key without a value counts from 0, and every increment sets the counter to expire after the lifetime. |

<xref:Singulink.Net.Http.Api.Service.IShortLivedStore.GetUsageAsync*> reports how much the store holds and can hold, for the health check of the store (see [Health Checks and Metrics](diagnostics.md)). A store reports the values it can tell, and <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreUsage.Unknown> if it can tell none.

A store also says with <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.SharingMode> whether its values are visible only to the process that stores them (<xref:Singulink.Net.Http.Api.Service.StoreSharingMode.ProcessLocal>), as those of the memory store are, or to every server that uses the same storage (<xref:Singulink.Net.Http.Api.Service.StoreSharingMode.Shared>). [Chunked uploads](#uploads) read it when the app starts.

A counter is stored as its count in decimal text, so <xref:Singulink.Net.Http.Api.Service.IShortLivedStore.GetAsync*> reads it like any other value. The toolkit's keys all start with `httpapi:`. Services that share one Redis server or table keep their keys apart with a prefix of each service's own inside the store, as the Redis store below does.

### Redis store

Each operation is a single Redis command, or a transaction for an increment and its expiry. `GETDEL` needs Redis 6.2 or later:

| Operation | Redis |
| --- | --- |
| `TryAddAsync` | `SET key value PX lifetime NX` |
| `SetAsync` | `SET key value PX lifetime` |
| `GetAsync` | `GET key` |
| `TakeAsync` | `GETDEL key` |
| `RemoveAsync` | `DEL key` |
| `IncrementAsync` | `MULTI`, `INCRBY key amount`, `PEXPIRE key lifetime`, `EXEC` |
| `GetUsageAsync` | `INFO memory` (`used_memory`, `maxmemory`) and `DBSIZE` |

With [StackExchange.Redis](https://stackexchange.github.io/StackExchange.Redis/):

```csharp
public sealed class RedisShortLivedStore(IConnectionMultiplexer redis) : IShortLivedStore
{
    // Keeps this service's keys apart from those of other services on the same Redis server.
    private const string Prefix = "my-service:";

    private IDatabase Database => redis.GetDatabase();

    public StoreSharingMode SharingMode => StoreSharingMode.Shared;

    // The server's memory and keys, also those of other services on the same server. A maxmemory of 0 means no limit. These are the first server's
    // values: a cluster reports those of each node.
    public async ValueTask<ShortLivedStoreUsage> GetUsageAsync(CancellationToken cancellationToken = default)
    {
        var server = redis.GetServers()[0];
        var memory = (await server.InfoAsync("memory")).SelectMany(g => g).ToDictionary(p => p.Key, p => p.Value);
        long maxMemory = long.Parse(memory["maxmemory"], CultureInfo.InvariantCulture);

        return new ShortLivedStoreUsage {
            EntryCount = await server.DatabaseSizeAsync(),
            UsedBytes = long.Parse(memory["used_memory"], CultureInfo.InvariantCulture),
            MaxBytes = maxMemory is 0 ? null : maxMemory,
        };
    }

    public async ValueTask<bool> TryAddAsync(string key, string value, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        return await Database.StringSetAsync(Prefix + key, value, lifetime, when: When.NotExists);
    }

    public async ValueTask SetAsync(string key, string value, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        await Database.StringSetAsync(Prefix + key, value, lifetime);
    }

    public async ValueTask<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        return (string?)await Database.StringGetAsync(Prefix + key);
    }

    public async ValueTask<string?> TakeAsync(string key, CancellationToken cancellationToken = default)
    {
        return (string?)await Database.StringGetDeleteAsync(Prefix + key);
    }

    public async ValueTask RemoveAsync(string key, CancellationToken cancellationToken = default)
    {
        await Database.KeyDeleteAsync(Prefix + key);
    }

    public async ValueTask<long> IncrementAsync(string key, long amount, TimeSpan lifetime, CancellationToken cancellationToken = default)
    {
        var transaction = Database.CreateTransaction();
        var count = transaction.StringIncrementAsync(Prefix + key, amount);
        _ = transaction.KeyExpireAsync(Prefix + key, lifetime);

        await transaction.ExecuteAsync();
        return await count;
    }
}
```

Redis removes expired keys by itself. When it is full, Redis evicts keys or refuses writes, as its `maxmemory-policy` says. The usage leaves that to Redis's own monitoring, so it reports no refused writes.

### Database store

A table with a key, a value and an expiry time holds everything:

```sql
CREATE TABLE short_lived_store (
    key text PRIMARY KEY,
    value text NOT NULL,
    expires_at timestamptz NOT NULL
);

CREATE INDEX short_lived_store_expires_at ON short_lived_store (expires_at);
```

Each operation is one statement. In PostgreSQL, using the database's clock so that the servers' clocks do not matter:

| Operation | PostgreSQL |
| --- | --- |
| `TryAddAsync` | `INSERT INTO short_lived_store VALUES (@key, @value, now() + @lifetime) ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at WHERE short_lived_store.expires_at <= now()`. The value was added if the statement affected a row. |
| `SetAsync` | `INSERT INTO short_lived_store VALUES (@key, @value, now() + @lifetime) ON CONFLICT (key) DO UPDATE SET value = excluded.value, expires_at = excluded.expires_at` |
| `GetAsync` | `SELECT value FROM short_lived_store WHERE key = @key AND expires_at > now()` |
| `TakeAsync` | `DELETE FROM short_lived_store WHERE key = @key AND expires_at > now() RETURNING value` |
| `RemoveAsync` | `DELETE FROM short_lived_store WHERE key = @key` |
| `IncrementAsync` | `INSERT INTO short_lived_store VALUES (@key, @amount::text, now() + @lifetime) ON CONFLICT (key) DO UPDATE SET value = CASE WHEN short_lived_store.expires_at > now() THEN (short_lived_store.value::bigint + @amount)::text ELSE excluded.value END, expires_at = excluded.expires_at RETURNING value::bigint` |
| `GetUsageAsync` | `SELECT count(*) FROM short_lived_store`, as the entry count, and nothing else |

In SQL Server, `DELETE ... OUTPUT deleted.value` takes a value, and `MERGE ... WITH (HOLDLOCK)` with `OUTPUT inserted.value` adds or sets a value or increments a counter in one statement.

Rows of expired values stay in the table until they are deleted, so delete them from time to time, for example every few minutes from a background service:

```sql
DELETE FROM short_lived_store WHERE expires_at <= now();
```

The store is a singleton that every request uses, so open a connection per operation (for example from an `NpgsqlDataSource` or a pooled `DbContext` factory) rather than holding a scoped one.

## Uploads

[Chunked uploads](uploads.md) keep everything in their store, such as the directory store, so servers share uploads by sharing it. The shared store is one of these:

- A directory on a network share, such as an SMB or NFS share mounted at the same path on every server, registered with <xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.SharingMode?displayProperty=nameWithType> set to <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.Shared>.
- A shared store of the app's own that all servers reach (see [Writing an Upload Store](upload-stores.md)).

How servers share the uploads of a store is described in [On a Share](../concepts/directory-upload-store.md#on-a-share).

Without a shared directory or store, each server has uploads of its own, in a process-local directory (<xref:Singulink.Net.Http.Api.Service.Uploads.DirectoryUploadStoreOptions.SharingMode?displayProperty=nameWithType> set to <xref:Singulink.Net.Http.Api.Service.StoreSharingMode.ProcessLocal>) or store. Every request of an upload then has to reach the server that created it, such as through a load balancer that keeps a client on one server. A cancellation then reaches the server that runs the handler, which cancels the handler's token at once.

Such servers still share the store of sign-in. When they share the uploads short-lived store too, the counts of open uploads are kept for each machine: their keys include the machine's name, and <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxUploadsPerUser>, <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSizePerUser> and <xref:Singulink.Net.Http.Api.Service.Uploads.ChunkedUploadOptions.MaxTotalSize> apply to the open uploads of each machine.

> [!CAUTION]
> Processes on one machine that each have a process-local directory of their own share the machine's counts. The cleanup of each process corrects those counts to the uploads of its own directory. So run one such process on each machine.

How the stores combine:

| Upload store | Uploads short-lived store | Uploads |
| --- | --- | --- |
| Shared | Shared | Any server takes any request of an upload. The counts are kept for all servers, and a cancellation reaches the handler at its server's next check. |
| Shared | Process-local | The app fails to start. |
| Process-local | Shared | Every request of an upload must reach the server that keeps it. The counts are kept for each machine, and a cancellation reaches the handler at once. |
| Process-local | Process-local | One server. The counts are its own, and a cancellation reaches the handler at once. |

A process-local directory is locked while the app runs, so the app fails to start while another process holds its lock, such as the previous worker process while IIS recycles an application pool with overlapping (see [Process-Local and Shared](../concepts/directory-upload-store.md#process-local-and-shared)).

## Rate Limits

The per-client rate limits count requests in the store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.RateLimiting>, so with a shared store a client's limit holds across all servers, and requests to limited endpoints fail if the store cannot be reached. With a process-local store, each server limits on its own. See [Several Servers](rate-limiting.md#several-servers) for how the limits behave on several servers.

## Idempotency Keys

[Idempotency keys](idempotency-keys.md) keep the claims and answers of write requests in the store of <xref:Singulink.Net.Http.Api.Service.ShortLivedStoreKeys.IdempotencyKeys>. With a shared store, a request that arrives again gets the first one's answer whichever server ran it. A server that stops while it runs a request leaves its claim in a shared store until the claim expires, and until then the requests with its key fail with `idempotency-key-in-progress` after their wait (see [Several Servers](idempotency-keys.md#several-servers)).

## What Stays on Each Server

Some state is kept per server by design and needs nothing shared:

- **Cloudflare's IP ranges.** With the `Singulink.Net.Http.Api.Service.Cloudflare` package, each server downloads, saves and refreshes Cloudflare's ranges itself, and only trusts the ranges it has loaded. Servers can read one shared copy of the ranges file instead when downloads are turned off; see [Running Behind Cloudflare](cloudflare.md).
- **SignalR connections.** A hub connection stays on the server it connected to. Sending to clients connected to other servers takes a SignalR backplane, such as the Redis backplane. Each server checks the sessions of its own connections. A session that ends in any way ends its connections at their next check on each server alike, up to <xref:Singulink.Net.Http.Api.Service.SessionHandlingOptions.RefreshAfter> and a minute later. That includes a sign-out or a sign-in that replaces the session on any server, and the app removing it from its store (see [Rechecking the sessions of open connections](../concepts/hub-connections.md#rechecking-open-connections)).
- **Your own caches.** Anything your service keeps in memory, such as cached lookups, is per server. Flows that span requests can keep their state in the short-lived store instead (see [Keeping State Between Requests](short-lived-store.md)).

## Next Steps

Continue with these related articles:

- [Sign-In Codes and Device Linking](sign-in-codes.md) - The short-lived store and the features that use it.
- [Passkeys on the Service](passkeys.md) - Passkey ceremonies, which can finish on any server.
- [Rate Limiting](rate-limiting.md) - Per-client limits.
- [Receiving Uploads](uploads.md) - Upload endpoints and their storage.
- [Implementing Sessions](session-handling.md) - Session tokens and the key ring.

</div>
