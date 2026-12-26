using Cassy.Providers.Internal;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy.Providers.Sqlite;

/// <summary>Persists one JSON recording per request ID in SQLite.</summary>
public sealed class SqliteProvider : IRequestWriter, IRequestReader, IRecordingRetention, IDisposable
{
    private readonly RecordingStore _store;

    public SqliteProvider(string connectionString, bool createTable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        var settings = new SqliteConnectionStringBuilder(connectionString);
        if (settings.Mode == SqliteOpenMode.Memory || settings.DataSource is "" or ":memory:")
        {
            throw new ArgumentException("Use a persistent SQLite database file.", nameof(connectionString));
        }
        _store = new RecordingStore(() => new SqliteConnection(connectionString), createTable);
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

public static class SqliteProviderExtensions
{
    /// <summary>Register SQLite storage. Set createTable to false for an existing schema.</summary>
    public static CassyProviderBuilder Sqlite(this CassyProviderBuilder builder, string connectionString, bool createTable = true)
    {
        builder.Services.AddSingleton<IRequestWriter>(_ => new SqliteProvider(connectionString, createTable));
        return builder;
    }
}
