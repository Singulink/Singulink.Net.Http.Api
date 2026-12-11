using Microsoft.AspNetCore.Builder;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Extension methods for leaving endpoints out of idempotency keys.
/// </summary>
public static class IdempotencyKeyEndpointConventionBuilderExtensions
{
    /// <summary>
    /// Leaves the endpoint, or the endpoints of the group, out of idempotency keys (see <see cref="DisableIdempotencyKeysAttribute"/>).
    /// </summary>
    /// <param name="builder">The endpoint or group.</param>
    public static TBuilder DisableIdempotencyKeys<TBuilder>(this TBuilder builder)
        where TBuilder : IEndpointConventionBuilder
    {
        return builder.WithMetadata(new DisableIdempotencyKeysAttribute());
    }
}
