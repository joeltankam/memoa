using Memoa.Sinks.Internal;
using Npgsql;
using Microsoft.Extensions.DependencyInjection;

namespace Memoa.Sinks.PostgreSql;

/// <summary>Persists one JSON recording per request ID in PostgreSQL.</summary>
public sealed class PostgreSqlSink : IRequestSink, IRequestSource, IDisposable
{
    private readonly RecordingStore _store;

    public PostgreSqlSink(string connectionString, bool createTable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _store = new RecordingStore(() => new NpgsqlConnection(connectionString), createTable);
    }

    public void Dispose() => _store.Dispose();

    public ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken) =>
        _store.WriteAsync(request, cancellationToken);

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        _store.ReadAsync(query, cancellationToken);
}

public static class PostgreSqlSinkExtensions
{
    /// <summary>Register PostgreSQL storage. Set createTable to false for an existing schema.</summary>
    public static MemoaSinkBuilder PostgreSql(this MemoaSinkBuilder builder, string connectionString, bool createTable = true)
    {
        builder.Services.AddSingleton<IRequestSink>(_ => new PostgreSqlSink(connectionString, createTable));
        return builder;
    }
}
