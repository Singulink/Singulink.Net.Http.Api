namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Provides options for idempotency keys: how long responses are remembered, how long a repeat waits for the first request, the largest response that is
/// remembered, and who requests are made for.
/// </summary>
/// <remarks>
/// <para>
/// The options are checked when the middleware is created. After that they can't be changed, and their setters throw an
/// <see cref="InvalidOperationException"/>.
/// </para>
/// <para>
/// The options can be bound from configuration, except <see cref="RequesterResolver"/>.
/// </para>
/// </remarks>
public sealed class IdempotencyKeyOptions
{
    /// <summary>
    /// Gets or sets how long the response of a request with an idempotency key is remembered. Must be greater than zero. Default is 1 hour.
    /// </summary>
    /// <remarks>
    /// It is counted from when the response is remembered. The claim of a request whose endpoint is still running is kept as long, counted from its start.
    /// After that, a request with the key reaches the endpoint as a new request.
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
    /// Gets or sets how long a repeat waits for the first request with its idempotency key while that one's endpoint is running. Must be greater than zero.
    /// Default is 1 minute.
    /// </summary>
    /// <remarks>
    /// The repeat checks for the response every 100 milliseconds. One that is still waiting at the end fails with
    /// <see cref="ApiErrorCodes.IdempotencyKeyInProgress"/> and a <c>Retry-After</c> of one second.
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
    /// Gets or sets the largest response body that is remembered, in bytes. Must be at least zero. Default is 64 KiB.
    /// </summary>
    /// <remarks>
    /// The first request with a larger response body gets its response as usual, and its repeats fail with
    /// <see cref="ApiErrorCodes.IdempotencyKeyResponseTooLarge"/> without reaching the endpoint. With zero, only responses without a body are remembered.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">The value is negative.</exception>
    public int MaxResponseSize {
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
    /// Responses are remembered for each requester and key, so a repeat gets only the responses of requests made for the same requester. The function is called
    /// with the request's context on every request with an idempotency key, before the endpoint runs, and can be called for several requests at the same time.
    /// </para>
    /// <para>
    /// A request for which the function returns <see langword="null"/> or an empty string has no idempotency key protection, and reaches the endpoint as it
    /// would without the key. If the function throws, the request reaches the endpoint that way too, and the exception is not sent to the client: an
    /// <see cref="ApiException"/> is taken as an error that the endpoint meets again and reports, and any other exception is logged.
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
    /// Gets a value indicating whether the options are in use and can no longer be changed (see <see cref="Validate"/>).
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
