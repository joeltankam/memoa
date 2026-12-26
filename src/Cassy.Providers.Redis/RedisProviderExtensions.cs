using Cassy.Providers.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Cassy.Providers.Redis;

/// <summary>
/// Extension methods for registering the Redis provider with Cassy.
/// </summary>
public static class RedisProviderExtensions
{
    /// <summary>
    /// Configures Cassy to write captured requests to a Redis Stream.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="connectionString">The Redis connection string.</param>
    /// <param name="configure">Optional action to configure <see cref="RedisProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder Redis(
        this CassyProviderBuilder providerBuilder,
        string connectionString,
        Action<RedisProviderOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var options = new RedisProviderOptions { ConnectionString = connectionString };
        configure?.Invoke(options);

        return Register(providerBuilder, options, connectionString);
    }

    /// <summary>
    /// Configures Cassy to write captured requests to a Redis Stream using a pre-registered <see cref="IConnectionMultiplexer"/>.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configure">Optional action to configure <see cref="RedisProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder Redis(
        this CassyProviderBuilder providerBuilder,
        Action<RedisProviderOptions>? configure = null)
    {
        var options = new RedisProviderOptions();
        configure?.Invoke(options);

        return Register(providerBuilder, options, connectionString: null);
    }

    /// <summary>
    /// Configures Cassy to write captured requests to a Redis Stream using configuration.
    /// Uses a pre-registered <see cref="IConnectionMultiplexer"/> if the section has no <c>ConnectionString</c>.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="RedisProviderOptions"/> from.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder Redis(
        this CassyProviderBuilder providerBuilder,
        IConfiguration configuration)
    {
        var options = new RedisProviderOptions();
        configuration.Bind(options);

        return Register(providerBuilder, options, options.ConnectionString);
    }

    private static CassyProviderBuilder Register(
        CassyProviderBuilder builder,
        RedisProviderOptions options,
        string? connectionString)
    {
        var services = builder.Services;
        services.AddSingleton(options);

        Func<IServiceProvider, IConnectionMultiplexer> getClient = string.IsNullOrEmpty(connectionString)
            ? static sp => sp.GetRequiredService<IConnectionMultiplexer>()
            : ProviderClient<IConnectionMultiplexer>.Register(services, options,
                () => ConnectionMultiplexer.Connect(connectionString), preferHost: false);

        services.AddSingleton<IRequestWriter>(sp => new RedisProvider(
            getClient(sp),
            options,
            sp.GetRequiredService<ILogger<RedisProvider>>()));

        return builder;
    }
}
