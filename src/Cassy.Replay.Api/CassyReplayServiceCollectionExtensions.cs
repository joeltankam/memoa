using Cassy.Replay.Api.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Cassy.Replay.Api;

/// <summary>
/// Extension methods for registering Cassy replay API services.
/// </summary>
public static class CassyReplayServiceCollectionExtensions
{
    /// <summary>
    /// Adds Cassy replay API services with programmatic configuration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">Optional action to configure <see cref="CassyReplayApiOptions"/>.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddCassyReplay(
        this IServiceCollection services,
        Action<CassyReplayApiOptions>? configure = null)
    {
        var options = new CassyReplayApiOptions();
        configure?.Invoke(options);

        services.TryAddSingleton<IRequestReader>(sp =>
            sp.GetServices<IRequestWriter>().OfType<IRequestReader>().ToArray() is [var reader]
                ? reader
                : throw new InvalidOperationException(
                    "Register an IRequestReader explicitly when there is no readable provider or more than one."));
        services.AddSingleton(options);
        services.AddSingleton<ReplayJobTracker>();
        services.AddHttpClient("CassyReplay")
            .RedactLoggedHeaders(_ => true)
            .ConfigurePrimaryHttpMessageHandler(ReplayHttp.CreateHandler);

        return services;
    }

    /// <summary>
    /// Adds Cassy replay API services with configuration from an <see cref="IConfiguration"/> section.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration section to bind <see cref="CassyReplayApiOptions"/> from.</param>
    /// <returns>The service collection for chaining.</returns>
    public static IServiceCollection AddCassyReplay(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        return services.AddCassyReplay(options => configuration.Bind(options));
    }
}
