namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Specifies what a <see cref="MemoryShortLivedStore"/> does when a write needs more room than it has (see
/// <see cref="MemoryShortLivedStoreOptions.WhenFull"/>).
/// </summary>
public enum MemoryShortLivedStoreFullMode
{
    /// <summary>
    /// The write is refused with a <see cref="ServiceUnavailableApiException"/> (<see cref="ApiErrorCodes.ShortLivedStoreFull"/>).
    /// </summary>
    Refuse = 0,

    /// <summary>
    /// The oldest entries are removed to make room for the write.
    /// </summary>
    EvictOldest = 1,
}
