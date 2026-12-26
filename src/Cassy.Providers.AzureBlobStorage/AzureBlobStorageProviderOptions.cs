namespace Cassy.Providers.AzureBlobStorage;

/// <summary>
/// Configuration options for the Azure Blob Storage provider.
/// </summary>
public sealed class AzureBlobStorageProviderOptions
{
    /// <summary>
    /// The connection string for the Azure Blob Storage account.
    /// Omit it in configuration to use a host-registered <c>BlobServiceClient</c>.
    /// </summary>
    public string? ConnectionString { get; set; }

    /// <summary>
    /// Retained for compatibility. Setting this property alone does not configure a client.
    /// For identity-based access, configure the endpoint and credentials on a registered <c>BlobServiceClient</c>.
    /// </summary>
    public Uri? ServiceUri { get; set; }

    /// <summary>
    /// The name of the blob container to store captured requests in.
    /// Default: <c>"cassy-requests"</c>.
    /// </summary>
    public string ContainerName { get; set; } = "cassy-requests";

    /// <summary>
    /// Optional prefix (virtual directory) for blob names.
    /// Default: <c>null</c> (no prefix).
    /// </summary>
    public string? BlobPrefix { get; set; }

    /// <summary>
    /// Whether to create the container automatically if it does not exist.
    /// Default: <c>true</c>.
    /// </summary>
    public bool CreateContainerIfNotExists { get; set; } = true;

    /// <summary>
    /// The format of the blob name. Supports placeholders:
    /// <c>{year}</c>, <c>{month}</c>, <c>{day}</c>, <c>{hour}</c>, <c>{id}</c>, <c>{method}</c>.
    /// Default: <c>"{year}/{month}/{day}/{hour}/{id}.json"</c>.
    /// </summary>
    public string BlobNameFormat { get; set; } = "{year}/{month}/{day}/{hour}/{id}.json";
}
