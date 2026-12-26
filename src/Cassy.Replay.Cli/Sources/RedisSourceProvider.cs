using System.CommandLine;
using Cassy.Providers.Redis;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Cassy.Replay.Cli.Sources;

internal sealed class RedisSourceProvider : IReplaySourceProvider, IDisposable
{
    private ConnectionMultiplexer? _connection;
    private readonly Option<string> _redisConnection = new("--redis-connection") { Required = true, Description = "Redis connection string." };
    private readonly Option<string> _streamKey = new("--stream-key") { Description = "Redis stream key.", DefaultValueFactory = _ => "cassy:requests" };

    public string Name => "redis";
    public string Description => "Redis Streams";

    public IEnumerable<Option> GetOptions() => [_redisConnection, _streamKey];

    public IRequestReader CreateReader(ParseResult parseResult)
    {
        var redisConnection = parseResult.GetRequiredValue(_redisConnection);
        var streamKey = parseResult.GetRequiredValue(_streamKey);

        var options = new RedisProviderOptions
        {
            ConnectionString = redisConnection,
            StreamKey = streamKey
        };

        _connection = ConnectionMultiplexer.Connect(redisConnection);
        return new RedisProvider(_connection, options, NullLogger<RedisProvider>.Instance);
    }

    public void Dispose() => _connection?.Dispose();
}
