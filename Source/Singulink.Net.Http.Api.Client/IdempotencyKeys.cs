namespace Singulink.Net.Http.Api.Client;

/// <summary>
/// Keeps the idempotency keys of the write requests of an operation, so that the operation can be run again with the same keys.
/// </summary>
/// <remarks>
/// <para>
/// A client whose <see cref="ApiClientBase.SendsIdempotencyKeys"/> is <see langword="true"/> sends an <c>Idempotency-Key</c> header with a new random key on
/// every <c>POST</c>, <c>PUT</c>, <c>PATCH</c> and <c>DELETE</c> to the host of its base address, except a request that has the header already and the
/// requests of uploads, which are safe to repeat by the upload's ID. A service with idempotency keys runs a request once for its requester and key, and
/// answers the requests with the same key after it with the first one's answer. A client that doesn't send keys sends none within a run either: the
/// operation runs as it would without this object.
/// </para>
/// <para>
/// While an operation runs through <see cref="RunAsync(Func{Task})"/>, its write requests get this object's keys instead: in each run, the first write
/// request with a method and URL gets the key that the first such request of the earlier runs got, the second the second's, and so on, and a request that
/// has no such request in the earlier runs gets a new key, so a request that the operation sends again within a run gets a new key too. Requests with the
/// same method and URL that are sent at the same time can get each other's keys in another run. The keys reach the requests through the execution
/// context, so they reach the requests that the operation sends from any client. An operation that an operation runs through another instance gets the
/// keys of that instance, and one that it runs directly through the same instance is part of the run, whose requests it goes on counting. Only a run
/// started directly within a run of the same instance continues it: one started within a run of another instance, which itself runs within a run of this
/// one, starts a run of its own.
/// </para>
/// <para>
/// An instance is meant for one operation and the attempts to run it: it keeps the key of every request of its runs for as long as it lives. It can run
/// operations at the same time, from several threads.
/// </para>
/// </remarks>
public sealed class IdempotencyKeys
{
    private static readonly AsyncLocal<Run?> CurrentRun = new();

    private readonly Dictionary<(string Method, string Url, int Index), string> _keys = [];

    /// <summary>
    /// Runs an operation whose write requests get this object's keys.
    /// </summary>
    /// <param name="operation">The operation.</param>
    public async Task RunAsync(Func<Task> operation)
    {
        StartRun();
        await operation().ConfigureAwait(false);
    }

    /// <summary>
    /// Runs an operation whose write requests get this object's keys, and returns its result.
    /// </summary>
    /// <typeparam name="T">The type of the operation's result.</typeparam>
    /// <param name="operation">The operation.</param>
    public async Task<T> RunAsync<T>(Func<Task<T>> operation)
    {
        StartRun();
        return await operation().ConfigureAwait(false);
    }

    /// <summary>
    /// Gets the key of a write request: its key in the operation that is running, or a new key if none is.
    /// </summary>
    internal static string GetKey(HttpMethod method, Uri url) => CurrentRun.Value?.GetKey(method.Method, url.AbsoluteUri) ?? CreateKey();

    private static string CreateKey() => Guid.NewGuid().ToString();

    // Starts a run for the operation, unless the current run is one of this instance, which it is part of. The run ends with the async method that
    // starts it, which restores the caller's execution context.
    private void StartRun()
    {
        if (CurrentRun.Value?.Keys != this)
            CurrentRun.Value = new Run(this);
    }

    /// <summary>
    /// A run of an operation, which counts its write requests by method and URL.
    /// </summary>
    private sealed class Run(IdempotencyKeys keys)
    {
        private readonly Dictionary<(string Method, string Url), int> _counts = [];

        public IdempotencyKeys Keys => keys;

        public string GetKey(string method, string url)
        {
            lock (keys._keys)
            {
                _counts.TryGetValue((method, url), out int index);
                _counts[(method, url)] = index + 1;

                if (!keys._keys.TryGetValue((method, url, index), out string? key))
                {
                    key = CreateKey();
                    keys._keys.Add((method, url, index), key);
                }

                return key;
            }
        }
    }
}
