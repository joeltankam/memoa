using FluentAssertions;
using Memoa.Sinks.Sqlite;
using NUnit.Framework;

namespace Memoa.Replay.Cli.Tests;

[TestFixture, NonParallelizable]
internal class ProgramTests
{
    [TestCase("--help", "preview", "run")]
    [TestCase("sources", "sqlite", "postgres")]
    [TestCase("preview file --help", "--directory", "--take")]
    [TestCase("run azure --help", "--target", "--connection-string")]
    [TestCase("run redis --help", "--redis-connection", "--timeline")]
    [TestCase("run s3 --help", "--bucket", "--deduplicate")]
    public async Task Help_DescribesOnlyRelevantOptions(string args, string first, string second)
    {
        var (code, output) = await InvokeAsync(args.Split(' '));
        code.Should().Be(0);
        output.Should().Contain(first).And.Contain(second);
        if (args.StartsWith("preview", StringComparison.Ordinal))
            output.Should().NotContain("--target").And.NotContain("--auth-token").And.NotContain("--bucket");
    }

    [TestCase("preview file --directory . --take -1")]
    [TestCase("preview file --directory . --target http://localhost")]
    [TestCase("run file --directory .")]
    [TestCase("run file --directory . --target file:///tmp")]
    [TestCase("run file --directory . --target http://localhost --timeline unknown")]
    [TestCase("run file --directory . --target http://localhost --parallelism 0")]
    [TestCase("run file --directory . --target http://localhost --auth-header invalid")]
    [TestCase("run file --directory . --target http://localhost --auth-oauth-client-id incomplete")]
    [TestCase("run file --directory . --target http://localhost --auth-header X-Key:test --auth-token token")]
    [TestCase("--source file --directory . --target http://localhost")]
    public async Task RejectsInvalidCommands(string args)
    {
        var (code, _) = await InvokeAsync(args.Split(' '));
        code.Should().NotBe(0);
    }

    [Test]
    public async Task Preview_ReadsSqliteWithoutATarget()
    {
        var path = Path.Combine(Path.GetTempPath(), $"memoa-{Guid.NewGuid():N}.db");
        try
        {
            using var sink = new SqliteSink($"Data Source={path};Pooling=False");
            await sink.WriteAsync(new RecordedRequest
            {
                Id = Guid.NewGuid(), CapturedAtUtc = DateTimeOffset.UtcNow, Method = "POST",
                Scheme = "https", Host = "localhost", Path = "/hello", Protocol = "HTTP/2"
            }, CancellationToken.None);
            var (code, output) = await InvokeAsync(["preview", "sqlite", "--database", path, "--methods", "GET", "POST"]);
            code.Should().Be(0);
            output.Should().Contain("[PREVIEW] POST /hello");

            var (strictCode, strictOutput) = await InvokeAsync(["preview", "sqlite", "--database", path, "--compare-status"]);
            strictCode.Should().Be(1);
            strictOutput.Should().Contain("1 failed");
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    private static async Task<(int Code, string Output)> InvokeAsync(string[] args)
    {
        var original = Console.Out;
        using var output = new StringWriter();
        Console.SetOut(output);
        try
        {
            var code = await Program.Main(args);
            return (code, output.ToString());
        }
        finally
        {
            Console.SetOut(original);
        }
    }
}
