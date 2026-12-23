using Amazon;
using Amazon.S3;
using Memoa.Sinks.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Memoa.Sinks.AmazonS3;

/// <summary>
/// Extension methods for registering the Amazon S3 sink with Memoa.
/// </summary>
public static class AmazonS3SinkExtensions
{
    /// <summary>
    /// Configures Memoa to write captured requests to Amazon S3.
    /// Uses an <see cref="IAmazonS3"/> supplied by the host before registration.
    /// Otherwise, creates a separate client for this sink's configured endpoint.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configure">Action to configure <see cref="AmazonS3SinkOptions"/>.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder AmazonS3(
        this MemoaSinkBuilder sinkBuilder,
        Action<AmazonS3SinkOptions> configure)
    {
        var options = new AmazonS3SinkOptions();
        configure(options);

        var services = sinkBuilder.Services;
        services.AddSingleton(options);
        var getClient = SinkClient<IAmazonS3>.Register(services, options, () => CreateClient(options), preferHost: true);
        services.AddSingleton<IRequestSink>(sp => new AmazonS3Sink(
            getClient(sp),
            options,
            sp.GetRequiredService<ILogger<AmazonS3Sink>>()));

        return sinkBuilder;
    }

    /// <summary>
    /// Configures Memoa to write captured requests to Amazon S3 using configuration.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="AmazonS3SinkOptions"/> from.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder AmazonS3(
        this MemoaSinkBuilder sinkBuilder,
        IConfiguration configuration)
    {
        return sinkBuilder.AmazonS3(options => configuration.Bind(options));
    }

    private static AmazonS3Client CreateClient(AmazonS3SinkOptions options)
    {
        var config = new AmazonS3Config();
        if (!string.IsNullOrEmpty(options.ServiceUrl))
        {
            config.ServiceURL = options.ServiceUrl;
            config.ForcePathStyle = options.ForcePathStyle;
        }
        else if (!string.IsNullOrEmpty(options.Region))
        {
            config.RegionEndpoint = RegionEndpoint.GetBySystemName(options.Region);
        }

        return new AmazonS3Client(config);
    }
}
