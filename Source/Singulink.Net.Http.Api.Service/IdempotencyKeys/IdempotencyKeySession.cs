namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Gets the session's user that a request with an idempotency key is made for, from the session token type that idempotency keys are registered with.
/// </summary>
internal abstract class IdempotencyKeySession
{
    /// <summary>
    /// Gets the ID of the request's signed-in user, or <see langword="null"/> if the request has no session.
    /// </summary>
    public abstract ValueTask<string?> GetUserIdAsync(HttpContext context);

    /// <summary>
    /// Checks that session handling is registered for the session token type.
    /// </summary>
    /// <exception cref="InvalidOperationException">Session handling is not registered for the session token type.</exception>
    public abstract void EnsureSessionHandling(IServiceProvider services);
}

/// <inheritdoc/>
/// <typeparam name="TSessionToken">The session token type.</typeparam>
internal sealed class IdempotencyKeySession<TSessionToken> : IdempotencyKeySession
    where TSessionToken : class, ISessionToken
{
    public override async ValueTask<string?> GetUserIdAsync(HttpContext context)
    {
        var token = await context.GetSessionTokenAsync<TSessionToken>(SessionAccessOptions.OptionalUserIdPrecondition);
        return token?.UserId;
    }

    public override void EnsureSessionHandling(IServiceProvider services)
    {
        if (services.GetService(typeof(ISessionContextFactory<TSessionToken>)) is null)
        {
            throw new InvalidOperationException(
                $"Idempotency keys are registered for the session token type '{typeof(TSessionToken)}', but session handling is not registered for it. " +
                $"Register it with AddHttpSessionHandling, or set {nameof(IdempotencyKeyOptions)}.{nameof(IdempotencyKeyOptions.RequesterResolver)}.");
        }
    }
}
