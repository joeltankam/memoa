using System.CommandLine;
using Azure.Storage.Blobs;
using Cassy.Providers.AzureBlobStorage;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cassy.Replay.Cli.Sources;

internal sealed class AzureBlobSourceProvider : IReplaySourceProvider
{
    private readonly Option<string> _connectionString = new("--connection-string", "-c") { Required = true, Description = "Azure Storage connection string." };
    private readonly Option<string> _container = new("--container") { Description = "Blob container name.", DefaultValueFactory = _ => "cassy-requests" };
    private readonly Option<string?> _prefix = new("--prefix") { Description = "Blob prefix." };

    public string Name => "azure";
    public string Description => "Azure Blob Storage";

    public IEnumerable<Option> GetOptions() => [_connectionString, _container, _prefix];

    public IRequestReader CreateReader(ParseResult parseResult)
    {
        var connectionString = parseResult.GetRequiredValue(_connectionString);
        var container = parseResult.GetRequiredValue(_container);
        var prefix = parseResult.GetValue(_prefix);

        var options = new AzureBlobStorageProviderOptions
        {
            ConnectionString = connectionString,
            ContainerName = container,
            BlobPrefix = prefix
        };

        var containerClient = new BlobContainerClient(connectionString, container);
        return new AzureBlobStorageProvider(containerClient, options, NullLogger<AzureBlobStorageProvider>.Instance);
    }
}
