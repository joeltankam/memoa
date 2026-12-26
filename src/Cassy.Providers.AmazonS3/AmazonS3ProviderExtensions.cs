using Amazon;
using Amazon.S3;
using Cassy.Providers.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.AmazonS3;

/// <summary>
/// Extension methods for registering the Amazon S3 provider with Cassy.
/// </summary>
public static class AmazonS3ProviderExtensions
{
    /// <summary>
    /// Configures Cassy to write captured requests to Amazon S3.
    /// Uses an <see cref="IAmazonS3"/> supplied by the host before registration.
    /// Otherwise, creates a separate client for this provider's configured endpoint.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configure">Action to configure <see cref="AmazonS3ProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder AmazonS3(
        this CassyProviderBuilder providerBuilder,
        Action<AmazonS3ProviderOptions> configure)
    {
        var options = new AmazonS3ProviderOptions();
        configure(options);

        var services = providerBuilder.Services;
        services.AddSingleton(options);
        var getClient = ProviderClient<IAmazonS3>.Register(services, options, () => CreateClient(options), preferHost: true);
        services.AddSingleton<IRequestWriter>(sp => new AmazonS3Provider(
            getClient(sp),
            options,
            sp.GetRequiredService<ILogger<AmazonS3Provider>>()));

        return providerBuilder;
    }

    /// <summary>
    /// Configures Cassy to write captured requests to Amazon S3 using configuration.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="AmazonS3ProviderOptions"/> from.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder AmazonS3(
        this CassyProviderBuilder providerBuilder,
        IConfiguration configuration)
    {
        return providerBuilder.AmazonS3(options => configuration.Bind(options));
    }

    private static AmazonS3Client CreateClient(AmazonS3ProviderOptions options)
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
