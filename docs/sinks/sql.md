# SQLite and PostgreSQL

Both sinks write a JSON payload per recording. A unique request ID makes
repeating the same write safe. The first stored payload wins.

## SQLite

Reference `Memoa.Sinks.Sqlite`. Use an existing parent directory with write
access. The sink opens a connection per operation and requires a persistent file.

```csharp
using Memoa;
using Memoa.Sinks.Sqlite;

builder.Services.AddMemoa().WriteTo.Sqlite("Data Source=traffic.db");
```

```bash
memoa-replay preview sqlite --database ./traffic.db --take 10
```

The CLI opens the database read-only. Use an absolute path if your capture
app runs in another working directory. Start with one background writer.

## PostgreSQL

Reference `Memoa.Sinks.PostgreSql` and configure `ConnectionStrings__Memoa`
through your deployment's secret provider. Use a dedicated database or schema.

```csharp
using Memoa;
using Memoa.Sinks.PostgreSql;

var connection = builder.Configuration.GetConnectionString("Memoa")
    ?? throw new InvalidOperationException("Missing Memoa connection string.");
builder.Services.AddMemoa().WriteTo.PostgreSql(connection);
```

For the CLI, supply a read-only connection string in `MEMOA_POSTGRES`.

```bash
memoa-replay preview postgres --methods GET --take 10
```

## Schema and permissions

The first write creates the table and index by default. To provision them
through a migration, apply this schema and pass `createTable: false` to
the registration method. Reads expect an existing table.

```sql
CREATE TABLE IF NOT EXISTS memoa_requests (
    id TEXT PRIMARY KEY,
    captured_ticks BIGINT NOT NULL,
    payload TEXT NOT NULL
);
CREATE INDEX IF NOT EXISTS ix_memoa_requests_time ON memoa_requests (captured_ticks, id);
```

The [shared store](../../src/Shared/RecordingStore.cs) binds SQL parameters,
uses `DateTimeOffset.UtcTicks` for inclusive time bounds and orders results by
capture time and ID. Methods and paths are filtered after decoding JSON.
Use a separate maintenance identity to expire old rows in batches according to
your [retention policy](../operations.md). Neither sink deletes rows automatically.
