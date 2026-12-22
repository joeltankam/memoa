using System.CommandLine;
using Memoa.Sinks.PostgreSql;
using Memoa.Sinks.Sqlite;
using Microsoft.Data.Sqlite;

namespace Memoa.Replay.Cli.Sources;

internal sealed class SqliteSourceProvider : IReplaySourceProvider
{
    private readonly Option<string> _database = new("--database") { Description = "SQLite database file.", Required = true };
    public string Name => "sqlite";
    public string Description => "SQLite file";
    public IEnumerable<Option> GetOptions() => [_database];

    public IRequestSource CreateSource(ParseResult parseResult)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = parseResult.GetValue(_database)!,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        return new SqliteSink(connection.ConnectionString, createTable: false);
    }
}

internal sealed class PostgreSqlSourceProvider : IReplaySourceProvider
{
    private readonly Option<string> _connection = new("--connection-string", "-c")
    {
        Description = "PostgreSQL connection string. Defaults to MEMOA_POSTGRES."
    };
    public string Name => "postgres";
    public string Description => "PostgreSQL";
    public IEnumerable<Option> GetOptions() => [_connection];

    public IRequestSource CreateSource(ParseResult parseResult)
    {
        var connection = parseResult.GetValue(_connection) ?? Environment.GetEnvironmentVariable("MEMOA_POSTGRES")
            ?? throw new InvalidOperationException("Set MEMOA_POSTGRES or supply --connection-string.");
        return new PostgreSqlSink(connection, createTable: false);
    }
}
