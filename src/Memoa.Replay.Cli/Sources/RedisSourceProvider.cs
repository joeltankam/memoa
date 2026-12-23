using System.CommandLine;
using Memoa.Sinks.Redis;
using Microsoft.Extensions.Logging.Abstractions;
using StackExchange.Redis;

namespace Memoa.Replay.Cli.Sources;

internal sealed class RedisSourceProvider : IReplaySourceProvider, IDisposable
{
    private ConnectionMultiplexer? _connection;
    private readonly Option<string> _redisConnection = new("--redis-connection") { Required = true, Description = "Redis connection string." };
    private readonly Option<string> _streamKey = new("--stream-key") { Description = "Redis stream key.", DefaultValueFactory = _ => "memoa:requests" };

    public string Name => "redis";
    public string Description => "Redis Streams";

    public IEnumerable<Option> GetOptions() => [_redisConnection, _streamKey];

    public IRequestSource CreateSource(ParseResult parseResult)
    {
        var redisConnection = parseResult.GetRequiredValue(_redisConnection);
        var streamKey = parseResult.GetRequiredValue(_streamKey);

        var options = new RedisSinkOptions
        {
            ConnectionString = redisConnection,
            StreamKey = streamKey
        };

        _connection = ConnectionMultiplexer.Connect(redisConnection);
        return new RedisSink(_connection, options, NullLogger<RedisSink>.Instance);
    }

    public void Dispose() => _connection?.Dispose();
}
