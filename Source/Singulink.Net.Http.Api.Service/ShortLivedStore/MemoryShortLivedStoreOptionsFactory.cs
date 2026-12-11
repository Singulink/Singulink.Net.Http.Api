using Microsoft.Extensions.Options;

namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Creates the options of the memory stores, which start with <see cref="MemoryShortLivedStoreOptions.DefaultKeyedMaxSize"/> as their size for the keys of
/// <see cref="ShortLivedStoreKeys"/>, and with <see cref="MemoryShortLivedStoreFullMode.EvictOldest"/> for <see cref="ShortLivedStoreKeys.IdempotencyKeys"/>,
/// before the app's configuration of each name runs, in whatever order it was registered.
/// </summary>
internal sealed class MemoryShortLivedStoreOptionsFactory(
    IEnumerable<IConfigureOptions<MemoryShortLivedStoreOptions>> setups,
    IEnumerable<IPostConfigureOptions<MemoryShortLivedStoreOptions>> postConfigures,
    IEnumerable<IValidateOptions<MemoryShortLivedStoreOptions>> validations) :
    OptionsFactory<MemoryShortLivedStoreOptions>(setups, postConfigures, validations)
{
    protected override MemoryShortLivedStoreOptions CreateInstance(string name)
    {
        if (!ShortLivedStoreKeys.IsToolkitKey(name))
            return new();

        // A remembered response that is evicted only means that the endpoint runs again for a repeat, whereas an evicted sign-in code or rate limit count
        // would be wrong, so only this key's store makes room rather than refusing.
        var whenFull = name is ShortLivedStoreKeys.IdempotencyKeys ? MemoryShortLivedStoreFullMode.EvictOldest : MemoryShortLivedStoreFullMode.Refuse;
        return new() { MaxSize = MemoryShortLivedStoreOptions.DefaultKeyedMaxSize, WhenFull = whenFull };
    }
}
