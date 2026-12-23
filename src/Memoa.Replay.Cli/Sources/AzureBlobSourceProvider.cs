using System.CommandLine;
using Azure.Storage.Blobs;
using Memoa.Sinks.AzureBlobStorage;
using Microsoft.Extensions.Logging.Abstractions;

namespace Memoa.Replay.Cli.Sources;

internal sealed class AzureBlobSourceProvider : IReplaySourceProvider
{
    private readonly Option<string> _connectionString = new("--connection-string", "-c") { Required = true, Description = "Azure Storage connection string." };
    private readonly Option<string> _container = new("--container") { Description = "Blob container name.", DefaultValueFactory = _ => "memoa-requests" };
    private readonly Option<string?> _prefix = new("--prefix") { Description = "Blob prefix." };

    public string Name => "azure";
    public string Description => "Azure Blob Storage";

    public IEnumerable<Option> GetOptions() => [_connectionString, _container, _prefix];

    public IRequestSource CreateSource(ParseResult parseResult)
    {
        var connectionString = parseResult.GetRequiredValue(_connectionString);
        var container = parseResult.GetRequiredValue(_container);
        var prefix = parseResult.GetValue(_prefix);

        var options = new AzureBlobStorageSinkOptions
        {
            ConnectionString = connectionString,
            ContainerName = container,
            BlobPrefix = prefix
        };

        var containerClient = new BlobContainerClient(connectionString, container);
        return new AzureBlobStorageSink(containerClient, options, NullLogger<AzureBlobStorageSink>.Instance);
    }
}
