namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Provides options for idempotency keys: how long answers are remembered, how long a repeated request waits for the first, the largest answer that is
/// remembered, and who requests are made for.
/// </summary>
/// <remarks>
/// <para>
/// Idempotency keys check the options when the middleware is created, after which they can't be changed, and their setters throw an
/// <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// The options can be bound from configuration, except <see cref="RequesterResolver"/>.
/// </para>
/// </remarks>
public sealed class IdempotencyKeyOptions
{
    /// <summary>
    /// Gets or sets how long the answer of a request with an idempotency key is remembered. Must be greater than zero. Default is 1 hour.
    /// </summary>
    /// <remarks>
    /// It is counted from when the answer is remembered. The claim of a request that is still running is kept as long, counted from its start. A request
    /// with the key after then runs as a new request.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public TimeSpan Lifetime {
        get;
        set {
            EnsureNotFrozen();
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(value));
            field = value;
        }
    } = TimeSpan.FromHours(1);

    /// <summary>
    /// Gets or sets how long a request waits for the first request with its idempotency key while that one is running. Must be greater than zero. Default is
    /// 1 minute.
    /// </summary>
    /// <remarks>
    /// The request checks for the answer every 100 milliseconds. One that is still waiting at the end fails with
    /// <see cref="ApiErrorCodes.IdempotencyKeyInProgress"/> and a retry time of a second.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is zero or negative.</exception>
    public TimeSpan WaitTimeout {
        get;
        set {
            EnsureNotFrozen();
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero, nameof(value));
            field = value;
        }
    } = TimeSpan.FromMinutes(1);

    /// <summary>
    /// Gets or sets the largest answer body that is remembered, in bytes. Must be at least zero. Default is 64 KiB.
    /// </summary>
    /// <remarks>
    /// The first request with a larger answer body gets its answer as usual, and the requests with its key after it fail with
    /// <see cref="ApiErrorCodes.IdempotencyKeyAnswerTooLarge"/>, without running.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int MaxAnswerSize {
        get;
        set {
            EnsureNotFrozen();
            ArgumentOutOfRangeException.ThrowIfNegative(value, nameof(value));
            field = value;
        }
    } = 64 * 1024;

    /// <summary>
    /// Gets or sets the function that gets who a request is made for, or <see langword="null"/> for the session's user. Default is
    /// <see langword="null"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Answers are remembered for each requester and key, so a request gets only the answers of requests made for the same requester. The function is
    /// called with the request's context on every request with an idempotency key, before the endpoint runs, and can be called for several requests at the
    /// same time.
    /// </para>
    /// <para>
    /// A request for which the function returns <see langword="null"/> or an empty string has no idempotency key protection, and runs as it would without
    /// the key. One for which it throws runs that way too: an <see cref="ApiException"/> is left for the endpoint to report, and any other exception is
    /// logged.
    /// </para>
    /// <para>
    /// The session's user is the user ID of the session token type that idempotency keys are registered with, read with
    /// <see cref="SessionAccessOptions.OptionalUserIdPrecondition"/>, so requests without a session have no protection.
    /// </para>
    /// </remarks>
    public Func<HttpContext, ValueTask<string?>>? RequesterResolver {
        get;
        set {
            EnsureNotFrozen();
            field = value;
        }
    }

    /// <summary>
    /// Gets a value indicating whether the options are in use: idempotency keys checked them (see <see cref="Validate"/>) when they took them, and they can
    /// no longer be changed.
    /// </summary>
    public bool IsFrozen { get; private set; }

    /// <summary>
    /// Checks the options as idempotency keys do when they take them.
    /// </summary>
    public void Validate()
    {
        var problems = GetProblems();

        if (problems.Count > 0)
            throw new InvalidOperationException(string.Join(" ", problems));
    }

    /// <summary>
    /// Checks the options (see <see cref="Validate"/>) and keeps them from being changed from then on, when idempotency keys take them. Options that are
    /// frozen already stay as they are.
    /// </summary>
    internal void Freeze()
    {
        if (IsFrozen)
            return;

        Validate();
        IsFrozen = true;
    }

    /// <summary>
    /// Gets the problems of the options, which <see cref="Validate"/> reports.
    /// </summary>
    internal List<string> GetProblems() => [];

    private void EnsureNotFrozen()
    {
        if (IsFrozen)
            throw new InvalidOperationException($"The {nameof(IdempotencyKeyOptions)} are in use, so they can no longer be changed.");
    }
}
