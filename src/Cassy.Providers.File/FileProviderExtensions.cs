using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.File;

/// <summary>
/// Extension methods for registering the file system provider with Cassy.
/// </summary>
public static class FileProviderExtensions
{
    /// <summary>
    /// Configures Cassy to write captured requests to the local file system.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="outputDirectory">The root output directory.</param>
    /// <param name="configure">Optional action to further configure <see cref="FileProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder FileSystem(
        this CassyProviderBuilder providerBuilder,
        string outputDirectory,
        Action<FileProviderOptions>? configure = null)
    {
        return providerBuilder.FileSystem(options =>
        {
            options.OutputDirectory = outputDirectory;
            configure?.Invoke(options);
        });
    }

    /// <summary>
    /// Configures Cassy to write captured requests to the local file system using default directory.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configure">Optional action to configure <see cref="FileProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder FileSystem(
        this CassyProviderBuilder providerBuilder,
        Action<FileProviderOptions>? configure = null)
    {
        var options = new FileProviderOptions();
        configure?.Invoke(options);

        providerBuilder.Services.AddSingleton(options);
        providerBuilder.Services.AddSingleton<IRequestWriter>(sp =>
            new FileProvider(options, sp.GetRequiredService<ILogger<FileProvider>>()));

        return providerBuilder;
    }

    /// <summary>
    /// Configures Cassy to write captured requests to the local file system using configuration.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="FileProviderOptions"/> from.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder FileSystem(
        this CassyProviderBuilder providerBuilder,
        IConfiguration configuration)
    {
        return providerBuilder.FileSystem(options => configuration.Bind(options));
    }
}
