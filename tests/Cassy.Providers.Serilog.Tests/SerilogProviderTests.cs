using FluentAssertions;
using Cassy;
using NUnit.Framework;
using Serilog;
using Serilog.Events;
using Cassy.Providers.Serilog;

namespace Cassy.Providers.Serilog.Tests;

[TestFixture]
public sealed class SerilogProviderTests
{
    private List<LogEvent> _logEvents = null!;
    private ILogger _logger = null!;

    [SetUp]
    public void SetUp()
    {
        _logEvents = [];
        _logger = new LoggerConfiguration()
            .WriteTo.Sink(new DelegatingWriter(e => _logEvents.Add(e)))
            .CreateLogger();
    }

    [TearDown]
    public void TearDown()
    {
        (_logger as IDisposable)?.Dispose();
    }

    [Test]
    public async Task WriteAsync_EmitsLogEvent_WithRequestProperties()
    {
        var provider = new SerilogProvider(_logger);
        var request = CreateRequest();

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents.Should().HaveCount(1);
        var logEvent = _logEvents[0];
        logEvent.Level.Should().Be(LogEventLevel.Information);
        logEvent.Properties["Method"].ToString().Should().Contain("POST");
        logEvent.Properties["Path"].ToString().Should().Contain("/api/test");
    }

    [Test]
    public async Task SensitivePropertiesRequireOptIn()
    {
        var request = CreateRequest(body: "private");
        await new SerilogProvider(_logger).WriteAsync(request, CancellationToken.None);
        _logEvents[0].Properties.Should().NotContainKey("Headers")
            .And.NotContainKey("QueryString").And.NotContainKey("RequestBody");

        var options = new SerilogProviderOptions { IncludeQueryString = true };
        await new SerilogProvider(_logger, options).WriteAsync(request, CancellationToken.None);
        _logEvents[1].Properties.Should().ContainKey("QueryString");
    }

    [Test]
    public async Task WriteAsync_IncludesRequestBody_WhenEnabled()
    {
        var provider = new SerilogProvider(_logger, new SerilogProviderOptions { IncludeRequestBody = true });
        var request = CreateRequest(body: "hello world");

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents[0].Properties.Should().ContainKey("RequestBody");
        _logEvents[0].Properties["RequestBody"].ToString().Should().Contain("hello world");
    }

    [Test]
    public async Task WriteAsync_ExcludesRequestBody_WhenDisabled()
    {
        var provider = new SerilogProvider(_logger, new SerilogProviderOptions { IncludeRequestBody = false });
        var request = CreateRequest(body: "hello world");

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents[0].Properties.Should().NotContainKey("RequestBody");
    }

    [Test]
    public async Task WriteAsync_TruncatesBody_WhenExceedingMaxLength()
    {
        var provider = new SerilogProvider(_logger, new SerilogProviderOptions { IncludeRequestBody = true, MaxBodyLength = 10 });
        var request = CreateRequest(body: "this is a very long body");

        await provider.WriteAsync(request, CancellationToken.None);

        var bodyValue = _logEvents[0].Properties["RequestBody"].ToString();
        bodyValue.Should().Contain("[truncated]");
    }

    [Test]
    public async Task WriteAsync_IncludesHeaders_WhenEnabled()
    {
        var provider = new SerilogProvider(_logger, new SerilogProviderOptions { IncludeHeaders = true });
        var request = CreateRequest();

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents[0].Properties.Should().ContainKey("Headers");
    }

    [Test]
    public async Task WriteAsync_ExcludesHeaders_WhenDisabled()
    {
        var provider = new SerilogProvider(_logger, new SerilogProviderOptions { IncludeHeaders = false });
        var request = CreateRequest();

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents[0].Properties.Should().NotContainKey("Headers");
    }

    [Test]
    public async Task WriteAsync_IncludesResponse_WhenPresent()
    {
        var provider = new SerilogProvider(_logger);
        var request = CreateRequest(includeResponse: true);

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents[0].Properties.Should().ContainKey("StatusCode");
        _logEvents[0].Properties["StatusCode"].ToString().Should().Be("200");
    }

    [Test]
    public async Task WriteAsync_DoesNotEmit_WhenLevelDisabled()
    {
        var logger = new LoggerConfiguration()
            .MinimumLevel.Fatal()
            .WriteTo.Sink(new DelegatingWriter(e => _logEvents.Add(e)))
            .CreateLogger();

        var provider = new SerilogProvider(logger, new SerilogProviderOptions { Level = LogEventLevel.Information });
        var request = CreateRequest();

        await provider.WriteAsync(request, CancellationToken.None);

        _logEvents.Should().BeEmpty();
    }

    private static RecordedRequest CreateRequest(string? body = null, bool includeResponse = false)
    {
        return new RecordedRequest
        {
            Id = Guid.NewGuid(),
            CapturedAtUtc = DateTimeOffset.UtcNow,
            Method = "POST",
            Scheme = "https",
            Host = "localhost",
            Path = "/api/test",
            QueryString = "?q=1",
            Protocol = "HTTP/2",
            Headers = new Dictionary<string, string[]>
            {
                ["Content-Type"] = ["application/json"],
                ["X-Request-Id"] = ["abc-123"]
            },
            ClientIp = "127.0.0.1",
            Body = body is not null
                ? new RecordedBody { ContentType = "application/json", Length = body.Length, Text = body }
                : null,
            Response = includeResponse
                ? new RecordedResponse { StatusCode = 200, ElapsedMs = 42.5 }
                : null
        };
    }

    /// <summary>
    /// A simple Serilog provider that delegates to an action for test assertions.
    /// </summary>
    private sealed class DelegatingWriter : global::Serilog.Core.ILogEventSink
    {
        private readonly Action<LogEvent> _write;

        public DelegatingWriter(Action<LogEvent> write) => _write = write;

        public void Emit(LogEvent logEvent) => _write(logEvent);
    }
}
