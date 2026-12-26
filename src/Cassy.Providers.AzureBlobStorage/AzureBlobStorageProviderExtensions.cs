using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.AzureBlobStorage;

/// <summary>
/// Extension methods for registering the Azure Blob Storage provider with Cassy.
/// </summary>
public static class AzureBlobStorageProviderExtensions
{
    /// <summary>
    /// Configures Cassy to write captured requests to Azure Blob Storage.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="connectionString">The Azure Storage connection string.</param>
    /// <param name="configure">Optional action to configure <see cref="AzureBlobStorageProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder AzureBlobStorage(
        this CassyProviderBuilder providerBuilder,
        string connectionString,
        Action<AzureBlobStorageProviderOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var options = new AzureBlobStorageProviderOptions { ConnectionString = connectionString };
        configure?.Invoke(options);

        return Register(providerBuilder, options, connectionString);
    }

    /// <summary>
    /// Configures Cassy to write captured requests to Azure Blob Storage
    /// using a pre-registered <see cref="BlobServiceClient"/> (e.g., from <c>AddAzureClients</c>).
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configure">Optional action to configure <see cref="AzureBlobStorageProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder AzureBlobStorage(
        this CassyProviderBuilder providerBuilder,
        Action<AzureBlobStorageProviderOptions>? configure = null)
    {
        var options = new AzureBlobStorageProviderOptions();
        configure?.Invoke(options);

        return Register(providerBuilder, options, connectionString: null);
    }

    /// <summary>
    /// Configures Cassy to write captured requests to Azure Blob Storage using configuration.
    /// Uses a pre-registered <see cref="BlobServiceClient"/> if the section has no <c>ConnectionString</c>.
    /// </summary>
    /// <param name="providerBuilder">The provider builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="AzureBlobStorageProviderOptions"/> from.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder AzureBlobStorage(
        this CassyProviderBuilder providerBuilder,
        IConfiguration configuration)
    {
        var options = new AzureBlobStorageProviderOptions();
        configuration.Bind(options);

        return Register(providerBuilder, options, options.ConnectionString);
    }

    private static CassyProviderBuilder Register(
        CassyProviderBuilder builder,
        AzureBlobStorageProviderOptions options,
        string? connectionString)
    {
        builder.Services.AddSingleton(options);
        builder.Services.AddKeyedSingleton<BlobContainerClient>(options, (sp, _) =>
        {
            if (!string.IsNullOrEmpty(connectionString))
            {
                return new BlobContainerClient(connectionString, options.ContainerName);
            }

            return sp.GetRequiredService<BlobServiceClient>().GetBlobContainerClient(options.ContainerName);
        });

        // Retain direct access to the non-disposable SDK clients as before.
        builder.Services.AddSingleton(sp => sp.GetRequiredKeyedService<BlobContainerClient>(options));
        builder.Services.AddSingleton<IRequestWriter>(sp => new AzureBlobStorageProvider(
            sp.GetRequiredKeyedService<BlobContainerClient>(options),
            options,
            sp.GetRequiredService<ILogger<AzureBlobStorageProvider>>()));

        return builder;
    }
}
