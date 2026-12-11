using System.Text.Json.Serialization;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// What the <see cref="IShortLivedStore"/> holds for a requester's idempotency key: the claim of the first request while it runs, or its response.
/// </summary>
internal sealed class IdempotencyKeyEntry
{
    public required IdempotencyKeyEntryState State { get; init; }

    /// <summary>
    /// Gets the base64 SHA-256 of the first request's method, path, query and body.
    /// </summary>
    public required string Fingerprint { get; init; }

    /// <summary>
    /// Gets the random ID of the run that holds the claim, so that it releases only its own claim.
    /// </summary>
    public string? Run { get; init; }

    public int Status { get; init; }

    /// <summary>
    /// Gets the response headers that are replayed with the response.
    /// </summary>
    public Dictionary<string, string[]>? Headers { get; init; }

    public byte[]? Body { get; init; }
}

/// <summary>
/// The state of an <see cref="IdempotencyKeyEntry"/>.
/// </summary>
internal enum IdempotencyKeyEntryState
{
    /// <summary>
    /// The first request is running, under the claim of <see cref="IdempotencyKeyEntry.Run"/>.
    /// </summary>
    Running = 1,

    /// <summary>
    /// The first request finished, and its response is remembered.
    /// </summary>
    Response = 2,

    /// <summary>
    /// The first request finished, and its response was too large to remember.
    /// </summary>
    TooLarge = 3,
}

/// <summary>
/// Serialization metadata for <see cref="IdempotencyKeyEntry"/>, so that it is serialized without reflection. An entry with a missing or unexpected null
/// value fails to read.
/// </summary>
[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    RespectNullableAnnotations = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(IdempotencyKeyEntry))]
internal sealed partial class IdempotencyKeyJsonContext : JsonSerializerContext
{
}
