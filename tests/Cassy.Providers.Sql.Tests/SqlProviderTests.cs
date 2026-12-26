using FluentAssertions;
using Cassy.Providers.PostgreSql;
using Cassy.Providers.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Cassy.Providers.Sql.Tests;

[TestFixture]
internal sealed class SqlProviderTests
{
    [Test]
    public async Task Sqlite_RoundTripsAndDeduplicates()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cassy-{Guid.NewGuid():N}.db");
        try
        {
            var services = new ServiceCollection();
            services.AddCassy().WriteTo.Sqlite($"Data Source={path};Pooling=False");
            using var provider = services.BuildServiceProvider();
            await CheckStoreAsync(provider.GetRequiredService<IRequestWriter>());
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Test]
    [Category("PostgreSql")]
    public async Task PostgreSql_RoundTripsAndDeduplicates()
    {
        var connection = Environment.GetEnvironmentVariable("CASSY_POSTGRES");
        if (string.IsNullOrEmpty(connection)) Assert.Ignore("Set CASSY_POSTGRES to a disposable database.");
        var services = new ServiceCollection();
        services.AddCassy().WriteTo.PostgreSql(connection!);
        using var provider = services.BuildServiceProvider();
        await CheckStoreAsync(provider.GetRequiredService<IRequestWriter>());
    }

    private static async Task CheckStoreAsync(IRequestWriter writer)
    {
        var path = $"/test/{Guid.NewGuid():N}/";
        var first = new RecordedRequest
        {
            Id = Guid.NewGuid(), CapturedAtUtc = DateTimeOffset.UtcNow, Method = "POST",
            Scheme = "https", Host = "localhost", Path = path + "a", Protocol = "HTTP/2",
            Body = new() { ContentType = "text/plain", Text = "café ' & ?", Length = 11, Truncated = false }
        };
        var second = first with { Id = Guid.NewGuid(), Path = path + "b", CapturedAtUtc = first.CapturedAtUtc.AddTicks(1) };
        await writer.WriteAsync(second, CancellationToken.None);
        await writer.WriteAsync(first, CancellationToken.None);
        await writer.WriteAsync(first with { Path = path + "duplicate" }, CancellationToken.None);
        var reader = (IRequestReader)writer;
        var query = new RequestQuery { From = first.CapturedAtUtc, To = second.CapturedAtUtc, Methods = ["post"], PathPattern = path + "*" };
        var results = new List<RecordedRequest>();
        await foreach (var record in reader.ReadAsync(query, CancellationToken.None)) results.Add(record);
        results.Should().Equal(first, second);

        results.Clear();
        await foreach (var record in reader.ReadAsync(query with { Take = 1 }, CancellationToken.None)) results.Add(record);
        results.Should().Equal(first);

        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();
        Func<Task> cancelled = async () => await writer.WriteAsync(first, cancellation.Token);
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
    }
}
