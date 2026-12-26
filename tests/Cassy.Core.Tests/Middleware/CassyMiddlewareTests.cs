using System.Net;
using System.Text;
using FluentAssertions;
using Cassy.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using NUnit.Framework;

namespace Cassy.Tests;

[TestFixture(TestOf = typeof(CassyMiddleware))]
internal class CassyMiddlewareTests
{
    private static async Task<(IHost Host, HttpClient Client, Mock<IRequestWriter> Writer)> CreateTestHost(
        Action<CassyOptions>? configureOptions = null,
        RequestDelegate? handler = null)
    {
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Returns(ValueTask.CompletedTask);

        var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddCassy(opts =>
                        {
                            opts.Pipeline.Mode = PipelineMode.Inline;
                            configureOptions?.Invoke(opts);
                        });
                        services.AddSingleton<IRequestWriter>(writerMock.Object);
                    })
                    .Configure(app =>
                    {
                        app.UseCassy();
                        app.Run(handler ?? (static async ctx => await ctx.Response.WriteAsync("OK")));
                    });
            })
            .StartAsync();

        return (host, host.GetTestClient(), writerMock);
    }

    [Test]
    public async Task ChunkedUploadReachesApplicationInFullAfterBoundedCapture()
    {
        var (host, client, writer) = await CreateTestHost(o => o.Capture.MaxBodySizeBytes = 3,
            async context =>
            {
                context.Request.ContentLength.Should().BeNull();
                await context.Request.Body.CopyToAsync(context.Response.Body);
            });
        using (host)
        using (client)
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/upload"))
        {
            request.Headers.TransferEncodingChunked = true;
            request.Content = new StreamContent(new UploadStream());
            using var response = await client.SendAsync(request);
            (await response.Content.ReadAsStringAsync()).Should().Be("abcdef");
            var recording = writer.Invocations.Single().Arguments[0].Should().BeOfType<RecordedRequest>().Subject;
            recording.Body!.Text.Should().Be("abc");
            recording.Body.Length.Should().Be(4);
            recording.Body.Truncated.Should().BeTrue();
        }
    }

    private sealed class UploadStream() : MemoryStream("abcdef"u8.ToArray())
    {
        public override bool CanSeek => false;
    }

    [TestCase("abc", false)]
    [TestCase("abcdef", true)]
    public async Task UnknownLengthBodyPreservesPosition(string input, bool truncated)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/upload";
        using var source = new MemoryStream(Encoding.UTF8.GetBytes(input)) { Position = 1 };
        context.Request.Body = source;
        var options = new CassyOptions { Capture = new() { MaxBodySizeBytes = 3 } };
        var pipeline = new Mock<IRequestPipeline>();
        var middleware = new CassyMiddleware(ctx =>
        {
            ctx.Request.Body.Position.Should().Be(1);
            return Task.CompletedTask;
        }, pipeline.Object, NullLogger<CassyMiddleware>.Instance,
            Mock.Of<IOptionsMonitor<CassyOptions>>(m => m.CurrentValue == options));

        await middleware.InvokeAsync(context);

        var recording = pipeline.Invocations.Single().Arguments[0].Should().BeOfType<RecordedRequest>().Subject;
        recording.Body!.Text.Should().Be("abc");
        recording.Body.Truncated.Should().Be(truncated);
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CaptureFailureStillRunsApplicationOnce(bool requestFailure)
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/upload";
        using var output = new MemoryStream();
        context.Response.Body = output;
        if (requestFailure)
        {
            context.Request.Body = new FaultingStream { Position = 1 };
            context.Request.ContentLength = 5;
        }
        else
        {
            var feature = new Mock<Microsoft.AspNetCore.Http.Features.IHttpResponseBodyFeature>();
            feature.SetupSequence(f => f.Stream).Throws<IOException>().Returns(output);
            context.Features.Set(feature.Object);
        }

        var options = new CassyOptions { Capture = new() { IncludeResponse = true, IncludeResponseBody = true } };
        var middleware = new CassyMiddleware(ctx => ctx.Response.Body.WriteAsync("OK"u8.ToArray()).AsTask(),
            Mock.Of<IRequestPipeline>(), NullLogger<CassyMiddleware>.Instance,
            Mock.Of<IOptionsMonitor<CassyOptions>>(m => m.CurrentValue == options));
        await middleware.InvokeAsync(context);
        output.ToArray().Should().Equal("OK"u8.ToArray());
        if (requestFailure)
        {
            context.Request.Body.Position.Should().Be(1);
        }
    }

    private sealed class FaultingStream : MemoryStream
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            => throw new IOException();
    }

    [Test]
    public async Task HeaderOptOutAppliesToBothDirections()
    {
        var (host, client, writer) = await CreateTestHost(options =>
        {
            options.Capture.IncludeHeaders = false;
            options.Capture.IncludeResponse = true;
        }, ctx =>
        {
            ctx.Response.Headers["X-Private"] = "private";
            return ctx.Response.WriteAsync("OK");
        });
        using (host)
        using (client)
        {
            client.DefaultRequestHeaders.Add("X-Private", "private");
            await client.GetAsync("/hello");
            var capture = writer.Invocations.Single().Arguments[0].Should().BeOfType<RecordedRequest>().Subject;
            capture.Headers.Should().BeNull();
            capture.Response!.Headers.Should().BeEmpty();
        }
    }

    [Test]
    public async Task Middleware_ShouldCaptureGetRequest()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost();
        RecordedRequest? captured = null;
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        var response = await client.GetAsync("/api/test?key=value");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        captured.Should().NotBeNull();
        captured!.Method.Should().Be("GET");
        captured.Path.Should().Be("/api/test");
        captured.QueryString.Should().Be("?key=value");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCapturePostBodyAsText()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeBody = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        var content = new StringContent("{\"name\":\"test\"}", Encoding.UTF8, "application/json");

        // Act
        var response = await client.PostAsync("/api/data", content);

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        captured.Should().NotBeNull();
        captured!.Method.Should().Be("POST");
        captured.Body.Should().NotBeNull();
        captured.Body!.Text.Should().Be("{\"name\":\"test\"}");
        captured.Body.ContentType.Should().Contain("application/json");
        captured.Body.Truncated.Should().BeFalse();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldSkipRequest_WhenDisabled()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Enabled = false;
        });

        // Act
        var response = await client.GetAsync("/api/test");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        writerMock.Verify(
            s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldSkipRequest_WhenPathExcluded()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost();

        // Act — /health is excluded by default
        var response = await client.GetAsync("/health");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        writerMock.Verify(
            s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldSkipRequest_WhenMethodNotInFilter()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Filters.Methods = ["POST"];
        });

        // Act
        var response = await client.GetAsync("/api/test");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        writerMock.Verify(
            s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureHeaders()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeHeaders = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        client.DefaultRequestHeaders.Add("X-Custom-Header", "custom-value");

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Headers.Should().NotBeNull();
        captured.Headers!.Should().ContainKey("X-Custom-Header");
        captured.Headers["X-Custom-Header"].Should().Contain("custom-value");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldFilterOutDeniedHeaders()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeHeaders = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        client.DefaultRequestHeaders.Add("Authorization", "Bearer secret");

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Headers.Should().NotBeNull();
        captured.Headers!.Should().NotContainKey("Authorization");

        await host.StopAsync();
        host.Dispose();
    }

    [TestCase("?a=1&ACCESS_TOKEN=secret&a=b%2Bc&token=one&token=two", "?a=1&a=b%2Bc")]
    [TestCase("?api%2Bkey=secret&password=hidden&api_key=another", null)]
    [TestCase("?flag&ref=public&custom=secret", "?flag&ref=public")]
    public async Task Capture_ExcludesSensitiveQueryParametersAndHeaders(string query, string? expected)
    {
        var (host, client, writer) = await CreateTestHost(options =>
        {
            options.CorrelationIdHeader = "X-Api-Key";
            options.Capture.HeaderDenyList.Add("X-Tenant-Secret");
            options.Capture.QueryParameterDenyList.Add("custom");
            options.Capture.QueryParameterDenyList.Add("api+key");
        }, context => context.Response.WriteAsync(context.Request.QueryString.Value!));
        using (host)
        using (client)
        {
            RecordedRequest? captured = null;
            writer.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
                .Callback<RecordedRequest, CancellationToken>((request, _) => captured = request)
                .Returns(ValueTask.CompletedTask);
            client.DefaultRequestHeaders.Add("X-Api-Key", "secret");
            client.DefaultRequestHeaders.Add("x-tenant-secret", "never-record");
            var echoed = await client.GetStringAsync("/orders" + query);
            await host.StopAsync();
            echoed.Should().Be(query);
            captured!.QueryString.Should().Be(expected);
            captured.Headers.Should().NotContainKey("X-Api-Key");
            captured.Headers!.Keys.Should().NotContain(k => k.Equals("X-Tenant-Secret", StringComparison.OrdinalIgnoreCase));
            captured.CorrelationId.Should().BeNull();
        }
    }

    [Test]
    public async Task JsonFilterReplacesNestedEscapedAndDuplicatePropertiesInBothDirections()
    {
        const string input = """{"name":"Zoë","Password":"private","items":[{"token":[1,2],"to\u006ben":{"x":1}}],"amount":1.20}""";
        const string filtered = """{"name":"Zoë","Password":null,"items":[{"token":null,"to\u006ben":null}],"amount":1.20}""";
        var capture = await EchoJsonAsync(input, "application/problem+json", 4096);
        foreach (var body in new[] { capture.Body!, capture.Response!.Body! })
        {
            body.Text.Should().Be(filtered);
            body.Base64Bytes.Should().BeNull();
            body.Redacted.Should().BeTrue();
            body.Truncated.Should().BeFalse();
            body.Length.Should().Be(Encoding.UTF8.GetByteCount(input));
        }
    }

    [TestCase("{\"token\":\"private\"", 2048)]
    [TestCase("{\"token\":\"private\"}", 14)]
    [TestCase("{\"token\":1}", 11)]
    [TestCase("{\"token\":\"private\"} trailing", 2048)]
    public async Task JsonFilterSuppressesMalformedTruncatedOrOversizedOutput(string input, int limit)
    {
        var capture = await EchoJsonAsync(input, "application/json", limit);
        foreach (var body in new[] { capture.Body!, capture.Response!.Body! })
        {
            body.Text.Should().BeNull();
            body.Base64Bytes.Should().BeNull();
            body.Redacted.Should().BeTrue();
        }
    }

    [TestCase("application/json", "{ \"included\": 2.00 }")]
    [TestCase("text/plain", "plain text")]
    public async Task JsonFilterPreservesUnchangedContent(string type, string input)
    {
        var capture = await EchoJsonAsync(input, type, 4096);
        capture.Body!.Text.Should().Be(input);
        capture.Response!.Body!.Text.Should().Be(input);
        capture.Body.Redacted.Should().BeFalse();
    }

    private static async Task<RecordedRequest> EchoJsonAsync(string input, string mediaType, int limit)
    {
        var (host, client, writer) = await CreateTestHost(options =>
        {
            options.Capture.IncludeResponse = true;
            options.Capture.IncludeResponseBody = true;
            options.Capture.MaxBodySizeBytes = limit;
            options.Capture.MaxResponseBodySizeBytes = limit;
            options.Capture.BinaryContentTypePatterns.Add("application/*");
            options.Capture.JsonPropertyDenyList = ["password", "token"];
        }, context =>
        {
            context.Response.ContentType = context.Request.ContentType;
            return context.Request.Body.CopyToAsync(context.Response.Body);
        });
        using (host)
        using (client)
        using (var content = new StringContent(input, Encoding.UTF8, mediaType))
        {
            var response = await client.PostAsync("/echo", content);
            var echoed = await response.Content.ReadAsStringAsync();
            echoed.Should().Be(input);
            return writer.Invocations.Single().Arguments[0].Should().BeOfType<RecordedRequest>().Subject;
        }
    }

    [TestCase("/replay/run")]
    [TestCase("/REPLAY/run/")]
    [TestCase("/account/login")]
    public async Task BodyExclusions_KeepMetadataWithoutRecordingEitherBody(string path)
    {
        var (host, client, writer) = await CreateTestHost(options =>
        {
            options.Capture.IncludeResponse = true;
            options.Capture.IncludeResponseBody = true;
            options.Capture.BodyExcludePathPatterns.Add("/account/**");
        }, context => context.Request.Body.CopyToAsync(context.Response.Body));
        using (host)
        using (client)
        using (var body = new StringContent("sensitive"))
        {
            RecordedRequest? captured = null;
            writer.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
                .Callback<RecordedRequest, CancellationToken>((request, _) => captured = request)
                .Returns(ValueTask.CompletedTask);
            using var response = await client.PostAsync(path, body);
            var echoed = await response.Content.ReadAsStringAsync();
            await host.StopAsync();
            echoed.Should().Be("sensitive");
            captured!.Body.Should().BeNull();
            captured.Response!.StatusCode.Should().Be(200);
            captured.Response.Body.Should().BeNull();
        }
    }

    [Test]
    public async Task Middleware_ShouldCaptureCorrelationId()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost();
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        client.DefaultRequestHeaders.Add("X-Correlation-Id", "abc-123");

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.CorrelationId.Should().Be("abc-123");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureResponse_WhenEnabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeResponse = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        var response = await client.GetAsync("/api/test");

        // Assert
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Be("OK");

        captured.Should().NotBeNull();
        captured!.Response.Should().NotBeNull();
        captured.Response!.StatusCode.Should().Be(200);
        captured.Response.ElapsedMs.Should().BeGreaterThanOrEqualTo(0);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureQueryString_WhenDisabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeQueryString = false;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test?key=value");

        // Assert
        captured.Should().NotBeNull();
        captured!.QueryString.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureHeaders_WhenDisabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeHeaders = false;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Headers.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureAllMethods_WhenFilterEmpty()
    {
        // Arrange
        var callCount = 0;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Filters.Methods = [];
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) => Interlocked.Increment(ref callCount))
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");
        await client.SendAsync(new HttpRequestMessage(HttpMethod.Options, "/api/test"));

        // Assert — both captured since filter is empty (all methods)
        callCount.Should().Be(2);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldPassRequestThroughToDownstream()
    {
        // Arrange
        var downstreamCalled = false;
        var (host, client, _) = await CreateTestHost(handler: async ctx =>
        {
            downstreamCalled = true;
            await ctx.Response.WriteAsync("downstream");
        });

        // Act
        var response = await client.GetAsync("/api/test");
        var body = await response.Content.ReadAsStringAsync();

        // Assert
        downstreamCalled.Should().BeTrue();
        body.Should().Be("downstream");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldSkipAllRequests_WhenSamplingRateIsZero()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Sampling.Rate = 0.0;
        });

        // Act
        for (var i = 0; i < 10; i++)
        {
            await client.GetAsync("/api/test");
        }

        // Assert — nothing should be captured when rate is 0
        writerMock.Verify(
            s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureAllRequests_WhenSamplingRateIsFull()
    {
        // Arrange
        var callCount = 0;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Sampling.Rate = 1.0;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((_, _) => Interlocked.Increment(ref callCount))
            .Returns(ValueTask.CompletedTask);

        // Act
        for (var i = 0; i < 5; i++)
        {
            await client.GetAsync("/api/test");
        }

        // Assert — all 5 requests captured when rate is 1.0
        callCount.Should().Be(5);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureBinaryBody_WhenIncludeBodyEnabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeBody = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        var bytes = new byte[] { 0x89, 0x50, 0x4E, 0x47 }; // PNG magic bytes
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("image/png");

        // Act
        await client.PostAsync("/api/upload", content);

        // Assert
        captured.Should().NotBeNull();
        captured!.Body.Should().NotBeNull();
        captured.Body!.Base64Bytes.Should().NotBeNullOrEmpty();
        captured.Body.Text.Should().BeNull();
        Convert.FromBase64String(captured.Body.Base64Bytes!).Should().Equal(bytes);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureBody_WhenBodyIsEmpty()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeBody = true;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act — GET with no body
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Body.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldTruncateBody_WhenExceedingMaxSize()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeBody = true;
            opts.Capture.MaxBodySizeBytes = 5;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        var content = new StringContent("Hello, World!", System.Text.Encoding.UTF8, "text/plain");

        // Act
        await client.PostAsync("/api/test", content);

        // Assert
        captured.Should().NotBeNull();
        captured!.Body.Should().NotBeNull();
        captured.Body!.Truncated.Should().BeTrue();
        captured.Body.Text!.Length.Should().BeLessThanOrEqualTo(5);

        await host.StopAsync();
        host.Dispose();
    }

    [TestCase(0, 100)]
    [TestCase(5, 5)]
    [TestCase(81921, 100000)]
    [TestCase(int.MaxValue, 100000)]
    public async Task Capture_RespectsLimitAndRewindsForDownstream(int limit, int size)
    {
        var payload = new string('a', size);
        string? downstream = null;
        var (host, client, writer) = await CreateTestHost(options =>
        {
            options.Capture.IncludeBody = true;
            options.Capture.MaxBodySizeBytes = limit;
        }, async context =>
        {
            using var reader = new StreamReader(context.Request.Body, leaveOpen: true);
            downstream = await reader.ReadToEndAsync();
        });
        using (host)
        using (client)
        using (var body = new StringContent(payload))
        {
            RecordedRequest? captured = null;
            writer.Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
                .Callback<RecordedRequest, CancellationToken>((request, _) => captured = request)
                .Returns(ValueTask.CompletedTask);
            using var response = await client.PostAsync("/orders", body);
            response.EnsureSuccessStatusCode();
            await host.StopAsync();
            downstream.Should().Be(payload);
            captured!.Body!.Text.Should().Be(payload[..Math.Min(limit, size)]);
            captured.Body.Length.Should().Be(size);
            captured.Body.Truncated.Should().Be(size > limit);
        }
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureClientIp_WhenDisabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeClientIp = false;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.ClientIp.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldRecordSchemeAndHost()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost();
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Scheme.Should().NotBeNullOrEmpty();
        captured.Host.Should().NotBeNullOrEmpty();
        captured.Protocol.Should().NotBeNullOrEmpty();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldAssignUniqueRequestIds()
    {
        // Arrange
        var ids = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        var (host, client, writerMock) = await CreateTestHost();
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => ids.Add(r.Id))
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");
        await client.GetAsync("/api/test");
        await client.GetAsync("/api/test");

        // Assert
        ids.Should().HaveCount(3);
        ids.Distinct().Should().HaveCount(3);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureResponseBody_WhenResponseBodyCaptureEnabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(
            opts =>
            {
                opts.Capture.IncludeResponse = true;
                opts.Capture.IncludeResponseBody = true;
            },
            handler: static async ctx =>
            {
                ctx.Response.ContentType = "text/plain";
                await ctx.Response.WriteAsync("response-body");
            });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        var response = await client.GetAsync("/api/test");

        // Assert
        var body = await response.Content.ReadAsStringAsync();
        body.Should().Be("response-body");

        captured.Should().NotBeNull();
        captured!.Response.Should().NotBeNull();
        captured.Response!.Body.Should().NotBeNull();
        captured.Response.Body!.Text.Should().Be("response-body");
        captured.Response.Body.Truncated.Should().BeFalse();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldTruncateResponseBody_WhenExceedingMaxResponseBodySize()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(
            opts =>
            {
                opts.Capture.IncludeResponse = true;
                opts.Capture.IncludeResponseBody = true;
                opts.Capture.MaxResponseBodySizeBytes = 3;
            },
            handler: static async ctx =>
            {
                ctx.Response.ContentType = "text/plain";
                await ctx.Response.WriteAsync("Hello, World!");
            });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Response!.Body.Should().NotBeNull();
        captured.Response.Body!.Truncated.Should().BeTrue();
        captured.Response.Body.Text!.Length.Should().BeLessThanOrEqualTo(3);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldFilterHeadersByAllowList_WhenAllowListConfigured()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeHeaders = true;
            opts.Capture.HeaderAllowList = ["X-Custom-*"];
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        client.DefaultRequestHeaders.Add("X-Custom-Allowed", "yes");
        client.DefaultRequestHeaders.Add("X-Other-Header", "no");

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.Headers.Should().NotBeNull();
        captured.Headers!.Should().ContainKey("X-Custom-Allowed");
        captured.Headers.Should().NotContainKey("X-Other-Header");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldCaptureCorrelationId_WhenCustomHeaderConfigured()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.CorrelationIdHeader = "X-Request-Id";
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        client.DefaultRequestHeaders.Add("X-Request-Id", "req-xyz-789");

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.CorrelationId.Should().Be("req-xyz-789");

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureCorrelationId_WhenHeaderAbsent()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost();
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act — no correlation ID header sent
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.CorrelationId.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotCaptureRouteValues_WhenDisabled()
    {
        // Arrange
        RecordedRequest? captured = null;
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Capture.IncludeRouteValues = false;
        });
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .Callback<RecordedRequest, CancellationToken>((r, _) => captured = r)
            .Returns(ValueTask.CompletedTask);

        // Act
        await client.GetAsync("/api/test");

        // Assert
        captured.Should().NotBeNull();
        captured!.RouteValues.Should().BeNull();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldSkipRequest_WhenPathNotMatchingIncludePattern()
    {
        // Arrange
        var (host, client, writerMock) = await CreateTestHost(opts =>
        {
            opts.Filters.PathIncludePatterns = ["/api/v2/**"];
            opts.Filters.PathExcludePatterns = [];
        });

        // Act — path doesn't match /api/v2/**
        await client.GetAsync("/api/test");

        // Assert
        writerMock.Verify(
            s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()),
            Times.Never);

        await host.StopAsync();
        host.Dispose();
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task Middleware_RestoresOriginalStreamAndDisposesWrapper(bool downstreamThrows)
    {
        using var original = new MemoryStream();
        var context = new DefaultHttpContext();
        context.Request.Method = "GET";
        context.Request.Path = "/orders";
        context.Response.Body = original;
        Stream? wrapper = null;
        var options = new CassyOptions { Capture = new() { IncludeResponse = true, IncludeResponseBody = true } };
        var monitor = Mock.Of<IOptionsMonitor<CassyOptions>>(m => m.CurrentValue == options);
        var pipeline = new Mock<IRequestPipeline>();
        var middleware = new CassyMiddleware(async ctx =>
        {
            wrapper = ctx.Response.Body;
            await ctx.Response.WriteAsync("hello");
            if (downstreamThrows)
            {
                throw new InvalidOperationException("downstream failure");
            }
        }, pipeline.Object, NullLogger<CassyMiddleware>.Instance, monitor);

        if (downstreamThrows)
        {
            Func<Task> invoke = () => middleware.InvokeAsync(context);
            await invoke.Should().ThrowAsync<InvalidOperationException>().WithMessage("downstream failure");
            pipeline.VerifyNoOtherCalls();
        }
        else
        {
            await middleware.InvokeAsync(context);
            pipeline.Verify(p => p.SubmitAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()), Times.Once);
        }

        context.Response.Body.Should().BeSameAs(original);
        wrapper.Should().BeOfType<ResponseCaptureStream>();
        wrapper!.CanWrite.Should().BeFalse();
        original.CanWrite.Should().BeTrue();
        original.ToArray().Should().Equal("hello"u8.ToArray());
    }

    [Test]
    public async Task Middleware_ShouldNotSwallowDownstreamExceptions()
    {
        // Arrange
        var (host, client, _) = await CreateTestHost(handler: static _ => throw new InvalidOperationException("boom"));

        // Act — downstream exception propagates through the middleware
        var act = async () => await client.GetAsync("/api/test");

        // Assert — exception is not swallowed; it reaches the client
        await act.Should().ThrowAsync<Exception>();

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Middleware_ShouldNotAffectResponse_WhenPipelineSubmitThrows()
    {
        // Arrange
        var writerMock = new Mock<IRequestWriter>(MockBehavior.Strict);
        writerMock
            .Setup(s => s.WriteAsync(It.IsAny<RecordedRequest>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("writer blew up"));

        var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddCassy(opts => opts.Pipeline.Mode = PipelineMode.Inline);
                        services.AddSingleton<IRequestWriter>(writerMock.Object);
                    })
                    .Configure(app =>
                    {
                        app.UseCassy();
                        app.Run(static async ctx => await ctx.Response.WriteAsync("OK"));
                    });
            })
            .StartAsync();

        var client = host.GetTestClient();

        // Act — writer throws but pipeline error should be swallowed
        var response = await client.GetAsync("/api/test");
        var body = await response.Content.ReadAsStringAsync();

        // Assert — response is still OK despite writer failure
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        body.Should().Be("OK");

        await host.StopAsync();
        host.Dispose();
    }
}

