using System.CommandLine;
using FluentAssertions;
using Cassy.Replay.Cli.Sources;
using Cassy.Providers.Sqlite;
using NUnit.Framework;

namespace Cassy.Replay.Cli.Tests;

[TestFixture(TestOf = typeof(Program))]
internal class ProgramTests
{
    [TestCase("--help", "preview", "run")]
    [TestCase("sources", "sqlite", "postgres")]
    [TestCase("prune sqlite --help", "--before", "--apply")]
    [TestCase("prune postgres --help", "--connection-string", "--limit")]
    [TestCase("preview file --help", "--directory", "--take")]
    [TestCase("run azure --help", "--target", "--connection-string")]
    [TestCase("run redis --help", "--redis-connection", "--timeline")]
    [TestCase("run s3 --help", "--bucket", "--deduplicate")]
    public async Task Help_DescribesOnlyRelevantOptions(string args, string first, string second)
    {
        var (code, output, _) = await InvokeAsync(args.Split(' '));
        code.Should().Be(0);
        output.Should().Contain(first).And.Contain(second);
        output.Should().NotContain("source=");
        if (args.StartsWith("preview", StringComparison.Ordinal))
        {
            output.Should().NotContain("--target").And.NotContain("--auth-token").And.NotContain("--bucket");
        }
    }

    [TestCase("preview file --directory . --take -1")]
    [TestCase("preview file --directory . --target http://localhost")]
    [TestCase("run file --directory .")]
    [TestCase("run file --directory . --target file:///tmp")]
    [TestCase("run file --directory . --target http://localhost --timeline unknown")]
    [TestCase("run file --directory . --target http://localhost --parallelism 0")]
    [TestCase("run file --directory . --target http://localhost --auth-oauth-endpoint http://localhost/token --auth-oauth-client-id id --auth-oauth-client-secret test")]
    [TestCase("run file --directory . --target http://localhost --auth-oauth-client-secret-env CASSY_MISSING_TEST_SECRET")]
    [TestCase("run file --directory . --target http://localhost --auth-oauth-client-secret-env PATH --auth-oauth-client-secret test")]
    [TestCase("run file --directory . --target http://localhost --auth-header invalid")]
    [TestCase("run file --directory . --target http://localhost --auth-oauth-client-id incomplete")]
    [TestCase("run file --directory . --target http://localhost --auth-header X-Key:test --auth-token token")]
    [TestCase("--source file --directory . --target http://localhost")]
    public async Task RejectsInvalidCommands(string args)
    {
        var (code, _, _) = await InvokeAsync(args.Split(' '));
        code.Should().NotBe(0);
    }

    [Test]
    public void ReadsClientSecretFromEnvironmentWithExplicitHttpOptIn()
    {
        var variable = $"CASSY_TEST_{Guid.NewGuid():N}";
        Environment.SetEnvironmentVariable(variable, "test-secret");
        try
        {
            var destination = new DestinationOptions();
            var command = new Command("run");
            destination.AddTo(command);
            var parsed = command.Parse(["--target", "https://target.invalid", "--auth-oauth-client-id", "id",
                "--auth-oauth-client-secret-env", variable, "--auth-oauth-endpoint", "http://localhost/token",
                "--auth-oauth-allow-http"]);
            parsed.Errors.Should().BeEmpty();
            destination.Parse(parsed).Authentication!.OAuthClientCredentials!.ClientSecret.Should().Be("test-secret");
        }
        finally
        {
            Environment.SetEnvironmentVariable(variable, null);
        }
    }

    [Test]
    public async Task PruneDoesNotCreateAMissingDatabase()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cassy-{Guid.NewGuid():N}.db");
        var (code, _, _) = await InvokeAsync(["prune", "sqlite", "--database", path, "--before", "2024-01-02T00:00:00Z", "--apply"]);
        code.Should().Be(1);
        System.IO.File.Exists(path).Should().BeFalse();
    }

    [Test]
    public async Task PruneIsReadOnlyUntilExplicitlyApplied()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cassy-{Guid.NewGuid():N}.db");
        try
        {
            using var provider = new SqliteProvider($"Data Source={path};Pooling=False");
            await provider.WriteAsync(new RecordedRequest
            {
                Id = Guid.NewGuid(), CapturedAtUtc = DateTimeOffset.UnixEpoch, Method = "POST",
                Scheme = "https", Host = "localhost", Path = "/hello", Protocol = "HTTP/2"
            }, CancellationToken.None);
            string[] args = ["prune", "sqlite", "--database", path, "--before", "2024-01-02T00:00:00Z"];
            foreach (var invalid in new[] { "2024-01-02", "2024-01-02T00:00:00", "9999-12-31T23:59:59Z" })
            {
                var (badCode, _, _) = await InvokeAsync([.. args[..^1], invalid, "--apply"]);
                badCode.Should().NotBe(0);
            }
            var (badLimit, _, _) = await InvokeAsync([.. args, "--apply", "--limit", "0"]);
            badLimit.Should().NotBe(0);
            var (previewCode, preview, _) = await InvokeAsync(args);
            previewCode.Should().Be(0);
            preview.Should().Contain("Would delete 1");
            var (applyCode, applied, _) = await InvokeAsync([.. args, "--apply"]);
            applyCode.Should().Be(0);
            applied.Should().Contain("Deleted 1");
            var (_, after, _) = await InvokeAsync(args);
            after.Should().Contain("Would delete 0");
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [Test]
    public async Task Preview_ReadsSqliteWithoutATarget()
    {
        var path = Path.Combine(Path.GetTempPath(), $"cassy-{Guid.NewGuid():N}.db");
        try
        {
            using var provider = new SqliteProvider($"Data Source={path};Pooling=False");
            await provider.WriteAsync(new RecordedRequest
            {
                Id = Guid.NewGuid(), CapturedAtUtc = DateTimeOffset.UtcNow, Method = "POST",
                Scheme = "https", Host = "localhost", Path = "/hello", Protocol = "HTTP/2"
            }, CancellationToken.None);
            var (code, output, _) = await InvokeAsync(["preview", "sqlite", "--database", path, "--methods", "GET", "POST"]);
            code.Should().Be(0);
            output.Should().Contain("[PREVIEW] POST /hello");

            var (strictCode, strictOutput, _) = await InvokeAsync(["preview", "sqlite", "--database", path, "--compare-status"]);
            strictCode.Should().Be(1);
            strictOutput.Should().Contain("1 failed");
        }
        finally
        {
            System.IO.File.Delete(path);
        }
    }

    [TestCase("file", "--directory")]
    [TestCase("azure", "--connection-string")]
    [TestCase("s3", "--bucket")]
    [TestCase("redis", "--redis-connection")]
    [TestCase("sqlite", "--database")]
    public async Task RequiredSourceOptionsAreCheckedBeforeExecution(string source, string option)
    {
        var (code, _, error) = await InvokeAsync(["preview", source]);

        code.Should().NotBe(0);
        error.Should().Contain(option).And.NotContain("Source error");
    }

    [TestCase("https://user:password@example.invalid")]
    [TestCase("https://example.invalid/path")]
    [TestCase("https://example.invalid/?filter=1")]
    [TestCase("https://example.invalid/#fragment")]
    public async Task InvalidTargetsAreRejectedBeforeOpeningStorage(string target)
    {
        var (code, output, error) = await InvokeAsync(["run", "file", "-d", "missing-directory", "-t", target]);

        code.Should().Be(1);
        output.Should().BeEmpty();
        error.Should().Contain("--target").And.NotContain(target);
    }

    [Test]
    public async Task InvalidTimeWindowIsRejectedBeforeOpeningStorage()
    {
        var (code, _, error) = await InvokeAsync([
            "preview", "file", "-d", "missing-directory", "--from", "2025-02-01T00:00:00Z", "--to", "2025-01-01T00:00:00Z"
        ]);

        code.Should().Be(1);
        error.Should().Contain("--from").And.Contain("--to");
    }

    [Test]
    public async Task StorageErrorsDoNotExposeConnectionDetails()
    {
        var command = SourceCommand.Create(new FileSourceProvider(), (_, _) =>
            throw new ArgumentException("Connection failed. Password=do-not-log"));
        using var errors = new StringWriter();
        var result = command.Parse(["-d", "."]);

        var code = await result.InvokeAsync(new InvocationConfiguration { Error = errors });

        code.Should().Be(1);
        errors.ToString().Should().Contain("ArgumentException").And.NotContain("do-not-log");
    }

    private static async Task<(int Code, string Output, string Error)> InvokeAsync(string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await Program.InvokeAsync(args, new InvocationConfiguration
        {
            Output = output,
            Error = error,
            EnableDefaultExceptionHandler = false
        });

        return (code, output.ToString(), error.ToString());
    }
}
