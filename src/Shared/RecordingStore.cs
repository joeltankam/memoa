using System.Data.Common;
using System.Runtime.CompilerServices;
using System.Text.Json;

namespace Cassy.Providers.Internal;

// Both providers support this SQL subset. Keep the serialized recording as the
// source of truth and index UTC ticks for range scans and deterministic ordering.
internal sealed class RecordingStore(Func<DbConnection> connect, bool createTable) : IDisposable
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SemaphoreSlim _schemaLock = new(1, 1);
    private volatile bool _ready;

    public async ValueTask WriteAsync(RecordedRequest record, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var connection = connect();
        await connection.OpenAsync(token).ConfigureAwait(false);
        if (createTable && !_ready)
        {
            await EnsureTableAsync(connection, token).ConfigureAwait(false);
        }

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO cassy_requests (id, captured_ticks, payload)
            VALUES (@id, @ticks, @payload)
            ON CONFLICT (id) DO NOTHING
            """;
        Add(command, "id", record.Id.ToString("D"));
        Add(command, "ticks", record.CapturedAtUtc.UtcTicks);
        Add(command, "payload", JsonSerializer.Serialize(record, Json));
        await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    private async Task EnsureTableAsync(DbConnection connection, CancellationToken token)
    {
        await _schemaLock.WaitAsync(token).ConfigureAwait(false);
        try
        {
            if (_ready) return;
            using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE IF NOT EXISTS cassy_requests (
                    id TEXT PRIMARY KEY,
                    captured_ticks BIGINT NOT NULL,
                    payload TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS ix_cassy_requests_time ON cassy_requests (captured_ticks, id);
                """;
            await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            _ready = true;
        }
        finally
        {
            _schemaLock.Release();
        }
    }

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken token) =>
        query.ApplyAsync(SelectAsync(query, token), token);

    private async IAsyncEnumerable<RecordedRequest> SelectAsync(
        RequestQuery query, [EnumeratorCancellation] CancellationToken token)
    {
        using var connection = connect();
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT payload FROM cassy_requests
            WHERE captured_ticks BETWEEN @start AND @end
            ORDER BY captured_ticks, id
            """;
        Add(command, "start", (query.From ?? DateTimeOffset.MinValue).UtcTicks);
        Add(command, "end", (query.To ?? DateTimeOffset.MaxValue).UtcTicks);
        using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
        while (await reader.ReadAsync(token).ConfigureAwait(false))
        {
            var record = JsonSerializer.Deserialize<RecordedRequest>(reader.GetString(0), Json);
            if (record is not null) yield return record;
        }
    }

    public async Task<int> PruneAsync(DateTimeOffset before, int limit, bool apply, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(limit, 10_000);
        if (before > DateTimeOffset.UtcNow)
            throw new ArgumentOutOfRangeException(nameof(before), "Cutoff cannot be in the future.");

        // One statement per batch. Do not fetch payloads, create the schema or
        // hold a transaction open between a preview and a later deletion.
        const string candidates = """
            SELECT id FROM cassy_requests
            WHERE captured_ticks < @before
            ORDER BY captured_ticks, id
            LIMIT @limit
            """;
        using var connection = connect();
        await connection.OpenAsync(token).ConfigureAwait(false);
        using var command = connection.CreateCommand();
        Add(command, "before", before.UtcTicks);
        Add(command, "limit", limit);
        if (!apply)
        {
            command.CommandText = $"SELECT COUNT(*) FROM ({candidates}) AS batch";
            return Convert.ToInt32(await command.ExecuteScalarAsync(token).ConfigureAwait(false));
        }

        command.CommandText = $"DELETE FROM cassy_requests WHERE captured_ticks < @before AND id IN ({candidates})";
        return await command.ExecuteNonQueryAsync(token).ConfigureAwait(false);
    }

    public void Dispose() => _schemaLock.Dispose();

    private static void Add(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value;
        command.Parameters.Add(parameter);
    }
}
