using FluentAssertions;
using Cassy.Providers.PostgreSql;
using Cassy.Providers.Sqlite;
using Npgsql;
using NUnit.Framework;

namespace Cassy.Providers.Sql.Tests;

[TestFixture]
internal sealed class RetentionTests
{
    [Test]
    public async Task SqlitePrunesOnlyOneBatchInAnExistingFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cassy-{Guid.NewGuid():N}.db");
        try
        {
            using var store = new SqliteProvider($"Data Source={path};Pooling=False");
            await CheckRetentionAsync(store);
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Test]
    [Category("PostgreSql")]
    public async Task PostgreSqlPrunesOnlyOneBatchInAnIsolatedSchema()
    {
        var connection = Environment.GetEnvironmentVariable("CASSY_POSTGRES");
        if (string.IsNullOrEmpty(connection)) Assert.Ignore("Set CASSY_POSTGRES to a disposable database.");
        var schema = $"cassy_test_{Guid.NewGuid():N}";
        await using var admin = new NpgsqlConnection(connection);
        await admin.OpenAsync();
        using var command = admin.CreateCommand();
        command.CommandText = $"CREATE SCHEMA {schema}";
        await command.ExecuteNonQueryAsync();
        try
        {
            var settings = new NpgsqlConnectionStringBuilder(connection)
            {
                SearchPath = schema, Pooling = false
            };
            using var store = new PostgreSqlProvider(settings.ConnectionString);
            await CheckRetentionAsync(store);
        }
        finally
        {
            command.CommandText = $"DROP TABLE IF EXISTS {schema}.cassy_requests; DROP SCHEMA {schema}";
            await command.ExecuteNonQueryAsync();
        }
    }

    private static async Task CheckRetentionAsync<T>(T store)
        where T : IRequestWriter, IRequestReader, IRecordingRetention
    {
        var cutoff = new DateTimeOffset(2024, 1, 2, 1, 0, 0, TimeSpan.FromHours(1));
        var record = new RecordedRequest
        {
            Id = Guid.NewGuid(), CapturedAtUtc = cutoff.AddTicks(-2), Method = "GET",
            Scheme = "https", Host = "localhost", Path = "/oldest", Protocol = "HTTP/2"
        };
        var older = record with { Id = Guid.NewGuid(), CapturedAtUtc = cutoff.AddTicks(-1), Path = "/older" };
        var boundary = record with { Id = Guid.NewGuid(), CapturedAtUtc = cutoff.ToUniversalTime(), Path = "/boundary" };
        await store.WriteAsync(boundary, CancellationToken.None);
        await store.WriteAsync(older, CancellationToken.None);
        await store.WriteAsync(record, CancellationToken.None);

        (await store.PruneAsync(cutoff)).Should().Be(2);
        (await store.PruneAsync(cutoff, limit: 1)).Should().Be(1);
        (await store.PruneAsync(cutoff, limit: 1, apply: true)).Should().Be(1);
        var remaining = new List<string>();
        await foreach (var item in store.ReadAsync(new RequestQuery(), CancellationToken.None))
            remaining.Add(item.Path);
        remaining.Should().Equal("/older", "/boundary");
        (await store.PruneAsync(cutoff, apply: true)).Should().Be(1);
        (await store.PruneAsync(cutoff, apply: true)).Should().Be(0);
        (await store.PruneAsync(cutoff.AddTicks(1))).Should().Be(1);
    }

    [Test]
    public async Task InvalidOrCancelledBatchNeverOpensTheDatabase()
    {
        using var store = new SqliteProvider("Data Source=absent.db;Mode=ReadWrite");
        Func<Task> zero = () => store.PruneAsync(DateTimeOffset.UnixEpoch, 0, true);
        Func<Task> excessive = () => store.PruneAsync(DateTimeOffset.UnixEpoch, 10001, true);
        Func<Task> future = () => store.PruneAsync(DateTimeOffset.MaxValue, apply: true);
        Func<Task> cancelled = () => store.PruneAsync(DateTimeOffset.UnixEpoch,
            apply: true, cancellationToken: new CancellationToken(true));
        await zero.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await excessive.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await future.Should().ThrowAsync<ArgumentOutOfRangeException>();
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
    }
}
