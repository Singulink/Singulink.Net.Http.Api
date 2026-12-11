using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;

namespace Singulink.Net.Http.Api.Service;

/// <content>
/// Registration of idempotency keys.
/// </content>
public static partial class ServiceCollectionExtensions
{
    /// <summary>
    /// Registers the services of idempotency keys, whose middleware is placed with
    /// <see cref="WebApplicationExtensions.UseIdempotencyKeys(IApplicationBuilder)"/>, as the idempotency keys guide describes.
    /// </summary>
    /// <typeparam name="TSessionToken">The session token type of the app's session handling, whose user is who a request is made for unless
    /// <see cref="IdempotencyKeyOptions.RequesterResolver"/> is set.</typeparam>
    /// <param name="services">The service collection to add the services to.</param>
    /// <param name="configure">An optional action to configure options, which are validated when the application starts.</param>
    /// <remarks>
    /// <para>
    /// Claims and answers are kept in the <see cref="IShortLivedStore"/> of <see cref="ShortLivedStoreKeys.IdempotencyKeys"/>, which this registers unless one
    /// is registered (see <see cref="AddShortLivedStore"/>).
    /// </para>
    /// <para>
    /// The application fails to start if <see cref="WebApplicationExtensions.UseIdempotencyKeys(IApplicationBuilder)"/> is not called, or if session handling
    /// is not registered for <typeparamref name="TSessionToken"/> and <see cref="IdempotencyKeyOptions.RequesterResolver"/> is not set.
    /// </para>
    /// </remarks>
    public static IServiceCollection AddIdempotencyKeys<TSessionToken>(this IServiceCollection services, Action<IdempotencyKeyOptions>? configure = null)
        where TSessionToken : class, ISessionToken
    {
        services.AddLogging();
        services.AddMetrics();
        services.AddOptions<IdempotencyKeyOptions>().ValidateOnStart();

        if (configure is not null)
            services.Configure(configure);

        services.TryAddEnumerable(ServiceDescriptor.Singleton<IValidateOptions<IdempotencyKeyOptions>, IdempotencyKeyOptionsValidator>());
        services.AddShortLivedStore();
        services.TryAddSingleton<IdempotencyKeySession, IdempotencyKeySession<TSessionToken>>();
        services.TryAddSingleton<IdempotencyKeyPipeline>();
        services.TryAddEnumerable(ServiceDescriptor.Transient<IStartupFilter, IdempotencyKeyPipeline.StartupFilter>());

        HttpApiHealthCheckSource.Register(services, "idempotency-keys", b => b.AddFeatureStoreCheck(ShortLivedStoreKeys.IdempotencyKeys));

        return services;
    }

    /// <summary>
    /// Records whether <see cref="WebApplicationExtensions.UseIdempotencyKeys(IApplicationBuilder)"/> is called, so that an app that registers idempotency
    /// keys without placing their middleware fails to start rather than running without them.
    /// </summary>
    internal sealed class IdempotencyKeyPipeline
    {
        public bool IsUsed { get; set; }

        internal sealed class StartupFilter(IdempotencyKeyPipeline pipeline) : IStartupFilter
        {
            public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
            {
                return app => {
                    next(app);

                    if (!pipeline.IsUsed)
                    {
                        throw new InvalidOperationException(
                            "Idempotency keys are registered with AddIdempotencyKeys, but UseIdempotencyKeys is not called, so requests with an " +
                            "idempotency key would run every time they are sent. Call UseIdempotencyKeys on the app when configuring the pipeline, after " +
                            "CORS, authentication and rate limiting.");
                    }
                };
            }
        }
    }
}
