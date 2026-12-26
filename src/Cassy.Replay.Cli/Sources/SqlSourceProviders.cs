using System.CommandLine;
using Cassy.Providers.PostgreSql;
using Cassy.Providers.Sqlite;
using Microsoft.Data.Sqlite;

namespace Cassy.Replay.Cli.Sources;

internal interface ISqlSourceProvider : IReplaySourceProvider
{
    IRecordingRetention OpenForRetention(ParseResult parseResult, bool apply);
}

internal sealed class SqliteSourceProvider : ISqlSourceProvider
{
    private readonly Option<string> _database = new("--database") { Description = "SQLite database file.", Required = true };
    public string Name => "sqlite";
    public string Description => "SQLite file";
    public IEnumerable<Option> GetOptions() => [_database];

    public IRequestReader CreateReader(ParseResult parseResult) => Open(parseResult, false);
    public IRecordingRetention OpenForRetention(ParseResult parseResult, bool apply) => Open(parseResult, apply);

    private SqliteProvider Open(ParseResult parseResult, bool apply)
    {
        var connection = new SqliteConnectionStringBuilder
        {
            DataSource = parseResult.GetRequiredValue(_database),
            Mode = apply ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadOnly,
            Pooling = false
        };
        return new SqliteProvider(connection.ConnectionString, createTable: false);
    }
}

internal sealed class PostgreSqlSourceProvider : ISqlSourceProvider
{
    private readonly Option<string> _connection = new("--connection-string", "-c")
    {
        Description = "PostgreSQL connection string. Defaults to CASSY_POSTGRES."
    };
    public string Name => "postgres";
    public string Description => "PostgreSQL";
    public IEnumerable<Option> GetOptions() => [_connection];

    public IRequestReader CreateReader(ParseResult parseResult) => Open(parseResult);
    public IRecordingRetention OpenForRetention(ParseResult parseResult, bool apply) => Open(parseResult);

    private PostgreSqlProvider Open(ParseResult parseResult)
    {
        var connection = parseResult.GetValue(_connection) ?? Environment.GetEnvironmentVariable("CASSY_POSTGRES")
            ?? throw new UsageException("Set CASSY_POSTGRES or supply --connection-string.");
        return new PostgreSqlProvider(connection, createTable: false);
    }
}
