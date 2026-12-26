using System.CommandLine;
using Amazon;
using Amazon.S3;
using Cassy.Providers.AmazonS3;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cassy.Replay.Cli.Sources;

internal sealed class AmazonS3SourceProvider : IReplaySourceProvider, IDisposable
{
    private AmazonS3Client? _client;
    private readonly Option<string> _bucket = new("--bucket") { Required = true, Description = "S3 bucket name." };
    private readonly Option<string?> _region = new("--region") { Description = "AWS region." };
    private readonly Option<string?> _serviceUrl = new("--service-url") { Description = "S3-compatible service URL." };

    public string Name => "s3";
    public string Description => "Amazon S3 / S3-compatible";

    public IEnumerable<Option> GetOptions() => [_bucket, _region, _serviceUrl];

    public IRequestReader CreateReader(ParseResult parseResult)
    {
        var bucket = parseResult.GetRequiredValue(_bucket);
        var region = parseResult.GetValue(_region);
        var serviceUrl = parseResult.GetValue(_serviceUrl);

        var options = new AmazonS3ProviderOptions
        {
            BucketName = bucket,
            Region = region,
            ServiceUrl = serviceUrl
        };

        var s3Config = new AmazonS3Config();
        if (!string.IsNullOrEmpty(serviceUrl))
        {
            s3Config.ServiceURL = serviceUrl;
            s3Config.ForcePathStyle = true;
        }
        else if (!string.IsNullOrEmpty(region))
        {
            s3Config.RegionEndpoint = RegionEndpoint.GetBySystemName(region);
        }

        _client = new AmazonS3Client(s3Config);
        return new AmazonS3Provider(_client, options, NullLogger<AmazonS3Provider>.Instance);
    }

    public void Dispose() => _client?.Dispose();
}
