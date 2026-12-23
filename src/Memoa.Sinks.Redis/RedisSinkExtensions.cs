using Memoa.Sinks.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StackExchange.Redis;

namespace Memoa.Sinks.Redis;

/// <summary>
/// Extension methods for registering the Redis sink with Memoa.
/// </summary>
public static class RedisSinkExtensions
{
    /// <summary>
    /// Configures Memoa to write captured requests to a Redis Stream.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="connectionString">The Redis connection string.</param>
    /// <param name="configure">Optional action to configure <see cref="RedisSinkOptions"/>.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder Redis(
        this MemoaSinkBuilder sinkBuilder,
        string connectionString,
        Action<RedisSinkOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var options = new RedisSinkOptions { ConnectionString = connectionString };
        configure?.Invoke(options);

        return Register(sinkBuilder, options, connectionString);
    }

    /// <summary>
    /// Configures Memoa to write captured requests to a Redis Stream using a pre-registered <see cref="IConnectionMultiplexer"/>.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configure">Optional action to configure <see cref="RedisSinkOptions"/>.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder Redis(
        this MemoaSinkBuilder sinkBuilder,
        Action<RedisSinkOptions>? configure = null)
    {
        var options = new RedisSinkOptions();
        configure?.Invoke(options);

        return Register(sinkBuilder, options, connectionString: null);
    }

    /// <summary>
    /// Configures Memoa to write captured requests to a Redis Stream using configuration.
    /// Uses a pre-registered <see cref="IConnectionMultiplexer"/> if the section has no <c>ConnectionString</c>.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="RedisSinkOptions"/> from.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder Redis(
        this MemoaSinkBuilder sinkBuilder,
        IConfiguration configuration)
    {
        var options = new RedisSinkOptions();
        configuration.Bind(options);

        return Register(sinkBuilder, options, options.ConnectionString);
    }

    private static MemoaSinkBuilder Register(
        MemoaSinkBuilder builder,
        RedisSinkOptions options,
        string? connectionString)
    {
        var services = builder.Services;
        services.AddSingleton(options);

        Func<IServiceProvider, IConnectionMultiplexer> getClient = string.IsNullOrEmpty(connectionString)
            ? static sp => sp.GetRequiredService<IConnectionMultiplexer>()
            : SinkClient<IConnectionMultiplexer>.Register(services, options,
                () => ConnectionMultiplexer.Connect(connectionString), preferHost: false);

        services.AddSingleton<IRequestSink>(sp => new RedisSink(
            getClient(sp),
            options,
            sp.GetRequiredService<ILogger<RedisSink>>()));

        return builder;
    }
}
