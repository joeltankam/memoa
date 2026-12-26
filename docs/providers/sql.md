# SQLite and PostgreSQL

[Documentation](../README.md) / [Compare providers](README.md)

Both providers write a JSON payload per recording. A unique request ID makes
repeating the same write safe. The first stored payload wins.

## SQLite

Reference `Cassy.Providers.Sqlite`. Use an existing parent directory with write
access. The provider opens a connection per operation and requires a persistent file.

```csharp
using Cassy;
using Cassy.Providers.Sqlite;

builder.Services.AddCassy().WriteTo.Sqlite("Data Source=traffic.db");
```

```bash
cassy-replay preview sqlite --database ./traffic.db --take 10
```

Preview and replay open the database read-only. Use an absolute path if your capture
app runs in another working directory. Start with one background writer.

## PostgreSQL

Reference `Cassy.Providers.PostgreSql` and configure `ConnectionStrings__Cassy`
through your deployment's secret provider. Use a dedicated database or schema.

```csharp
using Cassy;
using Cassy.Providers.PostgreSql;

var connection = builder.Configuration.GetConnectionString("Cassy")
    ?? throw new InvalidOperationException("Missing Cassy connection string.");
builder.Services.AddCassy().WriteTo.PostgreSql(connection);
```

For the CLI, supply a read-only connection string in `CASSY_POSTGRES`.

```bash
cassy-replay preview postgres --methods GET --take 10
```

## Schema and permissions

By default, the first write creates the table and index. To create them in advance,
apply the schema below and pass `createTable: false` when registering the provider.
Reads expect an existing table.

```sql
CREATE TABLE IF NOT EXISTS cassy_requests (
    id TEXT PRIMARY KEY,
    captured_ticks BIGINT NOT NULL,
    payload TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_cassy_requests_time ON cassy_requests (captured_ticks, id);
```

The [shared store](../../src/Shared/RecordingStore.cs) binds SQL parameters,
uses `DateTimeOffset.UtcTicks` for inclusive time bounds and orders results by
capture time and ID. Methods and paths are filtered after decoding JSON.
Use a separate maintenance identity to expire old rows in batches according to
your [retention policy](../operations.md). Neither provider deletes rows automatically.

## Expire old recordings

`prune` selects one batch across the **entire** `cassy_requests` table.
The time boundary is exclusive. Records exactly at the cutoff stay in the
database. Check the connection, cutoff and row count before deleting anything.

```bash
cassy-replay prune sqlite --database ./traffic.db --before 2025-01-01T00:00:00Z --limit 250
cassy-replay prune postgres --before 2025-01-01T00:00:00Z --limit 250
```

By default, the command only counts the oldest matching batch. Add `--apply`
to the same command to permanently delete one batch. The operation reselects
rows when it runs. Concurrent writers or other maintenance jobs can change
the selection since the preview. Preview again before repeating the command.

The SQLite database and SQL table must already exist. For PostgreSQL the
preview needs SELECT access and applying the batch also needs DELETE access.
Use a dedicated maintenance role. No deletion endpoint is exposed by the API.

Both SQL providers implement `IRecordingRetention`. Calling
`await provider.PruneAsync(cutoff, limit: 250)` returns the preview count.
Only `apply: true` deletes rows. Both modes return at most the batch limit.
