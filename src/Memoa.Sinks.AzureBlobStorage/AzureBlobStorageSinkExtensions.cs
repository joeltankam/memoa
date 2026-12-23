using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Memoa.Sinks.AzureBlobStorage;

/// <summary>
/// Extension methods for registering the Azure Blob Storage sink with Memoa.
/// </summary>
public static class AzureBlobStorageSinkExtensions
{
    /// <summary>
    /// Configures Memoa to write captured requests to Azure Blob Storage.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="connectionString">The Azure Storage connection string.</param>
    /// <param name="configure">Optional action to configure <see cref="AzureBlobStorageSinkOptions"/>.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder AzureBlobStorage(
        this MemoaSinkBuilder sinkBuilder,
        string connectionString,
        Action<AzureBlobStorageSinkOptions>? configure = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var options = new AzureBlobStorageSinkOptions { ConnectionString = connectionString };
        configure?.Invoke(options);

        return Register(sinkBuilder, options, connectionString);
    }

    /// <summary>
    /// Configures Memoa to write captured requests to Azure Blob Storage
    /// using a pre-registered <see cref="BlobServiceClient"/> (e.g., from <c>AddAzureClients</c>).
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configure">Optional action to configure <see cref="AzureBlobStorageSinkOptions"/>.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder AzureBlobStorage(
        this MemoaSinkBuilder sinkBuilder,
        Action<AzureBlobStorageSinkOptions>? configure = null)
    {
        var options = new AzureBlobStorageSinkOptions();
        configure?.Invoke(options);

        return Register(sinkBuilder, options, connectionString: null);
    }

    /// <summary>
    /// Configures Memoa to write captured requests to Azure Blob Storage using configuration.
    /// Uses a pre-registered <see cref="BlobServiceClient"/> if the section has no <c>ConnectionString</c>.
    /// </summary>
    /// <param name="sinkBuilder">The sink builder.</param>
    /// <param name="configuration">The configuration section to bind <see cref="AzureBlobStorageSinkOptions"/> from.</param>
    /// <returns>The sink builder for chaining.</returns>
    public static MemoaSinkBuilder AzureBlobStorage(
        this MemoaSinkBuilder sinkBuilder,
        IConfiguration configuration)
    {
        var options = new AzureBlobStorageSinkOptions();
        configuration.Bind(options);

        return Register(sinkBuilder, options, options.ConnectionString);
    }

    private static MemoaSinkBuilder Register(
        MemoaSinkBuilder builder,
        AzureBlobStorageSinkOptions options,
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
        builder.Services.AddSingleton<IRequestSink>(sp => new AzureBlobStorageSink(
            sp.GetRequiredKeyedService<BlobContainerClient>(options),
            options,
            sp.GetRequiredService<ILogger<AzureBlobStorageSink>>()));

        return builder;
    }
}
