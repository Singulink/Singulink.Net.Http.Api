namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Leaves an endpoint out of idempotency keys, as endpoint metadata.
/// </summary>
/// <remarks>
/// Requests to the endpoint reach it as they would without idempotency keys, whatever <c>Idempotency-Key</c> header they have. Chunked upload endpoints and
/// endpoints that answer with a stream of records are left out already. See
/// <see cref="IdempotencyKeyEndpointConventionBuilderExtensions.DisableIdempotencyKeys"/> for endpoints and groups of minimal APIs.
/// </remarks>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class DisableIdempotencyKeysAttribute : Attribute
{
}
