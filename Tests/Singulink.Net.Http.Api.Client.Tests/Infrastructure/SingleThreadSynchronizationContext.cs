using System.Collections.Concurrent;

namespace Singulink.Net.Http.Api.Client;

/// <summary>
/// A synchronization context that runs the callbacks posted to it, one at a time, on a thread of its own.
/// </summary>
public sealed class SingleThreadSynchronizationContext : SynchronizationContext, IDisposable
{
    private readonly BlockingCollection<(SendOrPostCallback Callback, object? State)> _queue = [];

    public SingleThreadSynchronizationContext()
    {
        var thread = new Thread(() => {
            SetSynchronizationContext(this);

            foreach (var (callback, state) in _queue.GetConsumingEnumerable())
                callback(state);
        }) { IsBackground = true };

        thread.Start();
    }

    public override void Post(SendOrPostCallback d, object? state) => _queue.Add((d, state));

    public override void Send(SendOrPostCallback d, object? state) => throw new NotSupportedException();

    /// <summary>
    /// Runs a function in this context, after the callbacks that were posted before it.
    /// </summary>
    public Task<T> RunAsync<T>(Func<Task<T>> func)
    {
        var started = new TaskCompletionSource<Task<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
        Post(_ => started.SetResult(func()), null);
        return started.Task.Unwrap();
    }

    public void Dispose() => _queue.CompleteAdding();
}
