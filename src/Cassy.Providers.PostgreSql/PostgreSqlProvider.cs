using Cassy.Providers.Internal;
using Npgsql;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy.Providers.PostgreSql;

/// <summary>Persists one JSON recording per request ID in PostgreSQL.</summary>
public sealed class PostgreSqlProvider : IRequestWriter, IRequestReader, IRecordingRetention, IDisposable
{
    private readonly RecordingStore _store;

    public PostgreSqlProvider(string connectionString, bool createTable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        _store = new RecordingStore(() => new NpgsqlConnection(connectionString), createTable);
    }

    public void Dispose() => _store.Dispose();

    /// <inheritdoc />
    public Task<int> PruneAsync(DateTimeOffset before, int limit = 1000, bool apply = false,
        CancellationToken cancellationToken = default) =>
        _store.PruneAsync(before, limit, apply, cancellationToken);

    public ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken) =>
        _store.WriteAsync(request, cancellationToken);

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        _store.ReadAsync(query, cancellationToken);
}

public static class PostgreSqlProviderExtensions
{
    /// <summary>Register PostgreSQL storage. Set createTable to false for an existing schema.</summary>
    public static CassyProviderBuilder PostgreSql(this CassyProviderBuilder builder, string connectionString, bool createTable = true)
    {
        builder.Services.AddSingleton<IRequestWriter>(_ => new PostgreSqlProvider(connectionString, createTable));
        return builder;
    }
}
