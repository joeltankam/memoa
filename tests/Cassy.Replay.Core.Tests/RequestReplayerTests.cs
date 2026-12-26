using System.Net;
using System.Net.Http.Headers;
using FluentAssertions;
using Cassy.Replay.Authentication;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework;

namespace Cassy.Replay.Tests;

[TestFixture(TestOf = typeof(RequestReplayer))]
internal class RequestReplayerTests
{
    // ── Fake HTTP handler ─────────────────────────────────────────────────────

    private sealed class FakeHttpMessageHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _statusCode;
        private readonly Exception? _exception;

        public List<HttpRequestMessage> CapturedRequests { get; } = [];
        /// <summary>Bodies captured before the message is disposed, keyed by request index.</summary>
        public List<byte[]?> CapturedBodies { get; } = [];

        public FakeHttpMessageHandler(HttpStatusCode statusCode = HttpStatusCode.OK, Exception? exception = null)
        {
            _statusCode = statusCode;
            _exception = exception;
        }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            // Eagerly read content before the caller disposes the message
            byte[]? body = request.Content is not null
                ? await request.Content.ReadAsByteArrayAsync(cancellationToken)
                : null;

            lock (CapturedRequests)
            {
                CapturedRequests.Add(request);
                CapturedBodies.Add(body);
            }

            if (_exception is not null) throw _exception;
            return new HttpResponseMessage(_statusCode);
        }
    }

    // ── Helpers ───────────────────────────────────────────────────────────────

    private static RecordedRequest CreateRequest(
        string method = "GET",
        string path = "/api/test",
        string? queryString = null,
        DateTimeOffset? capturedAt = null,
        RecordedBody? body = null,
        IReadOnlyDictionary<string, string[]>? headers = null) => new()
    {
        Id = Guid.NewGuid(),
        CapturedAtUtc = capturedAt ?? DateTimeOffset.UtcNow,
        Method = method,
        Scheme = "http",
        Host = "localhost",
        Path = path,
        QueryString = queryString,
        Protocol = "HTTP/1.1",
        Body = body,
        Headers = headers
    };

    private static async IAsyncEnumerable<RecordedRequest> ToAsyncEnumerable(
        IEnumerable<RecordedRequest> items)
    {
        foreach (var item in items)
        {
            yield return item;
        }

        await Task.CompletedTask;
    }

    private static RequestReplayer CreateReplayer(
        FakeHttpMessageHandler handler,
        ReplayOptions? options = null)
    {
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        return new RequestReplayer(
            httpClient,
            options ?? new ReplayOptions(),
            NullLogger<RequestReplayer>.Instance);
    }

    [TestCase(TimelineMode.None, 0, 0, "Parallelism")]
    [TestCase(TimelineMode.None, 1, -1, "DelayMs")]
    [TestCase(TimelineMode.Relative, 2, 0, "Relative")]
    [TestCase(TimelineMode.Relative, 1, 1, "Relative")]
    public void RejectsInvalidScheduling(TimelineMode mode, int workers, int delay, string field)
    {
        Action create = () => CreateReplayer(new FakeHttpMessageHandler(),
            new ReplayOptions { Mode = mode, Parallelism = workers, DelayMs = delay });
        create.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>().WithMessage($"*{field}*");
    }

    [Test]
    public async Task ConfiguredOriginWorksWithoutClientBaseAddress()
    {
        var handler = new FakeHttpMessageHandler();
        using var client = new HttpClient(handler);
        using var replay = new RequestReplayer(client, new ReplayOptions { TargetBaseUrl = "https://target.test" },
            NullLogger<RequestReplayer>.Instance);
        await replay.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);
        handler.CapturedRequests.Single().RequestUri!.AbsoluteUri.Should().Be("https://target.test/api/test");
        client.BaseAddress.Should().BeNull();
    }

    [TestCase("https://other.test", "https://target.test")]
    [TestCase(null, null)]
    public void LiveReplayRejectsAmbiguousOrMissingOrigin(string? address, string? target)
    {
        using var client = new HttpClient { BaseAddress = address is null ? null : new Uri(address) };
        Action create = () => new RequestReplayer(client, new ReplayOptions { TargetBaseUrl = target },
            NullLogger<RequestReplayer>.Instance);
        create.Should().Throw<ArgumentException>().WithMessage("*TargetBaseUrl*");
    }

    // ── Empty source ──────────────────────────────────────────────────────────

    [TestCase(true, 1)]
    [TestCase(false, 2)]
    public async Task Deduplication_UsesSourceOrderWithinTheReadLimit(bool enabled, int expected)
    {
        var record = CreateRequest(path: "/first");
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions { MaxRequests = 2, DeduplicateById = enabled });
        var result = await sut.ReplayAsync(ToAsyncEnumerable([
            record, record with { Path = "/copy" }, CreateRequest(path: "/beyond-limit")
        ]), null, CancellationToken.None);
        result.Total.Should().Be(expected);
        if (enabled) handler.CapturedRequests.Single().RequestUri!.AbsolutePath.Should().Be("/first");
    }

    [Test]
    public async Task ReplayAsync_StopsReadingBeforeSortingTheSelectedRecords()
    {
        static async IAsyncEnumerable<RecordedRequest> ReadAsync()
        {
            await Task.CompletedTask;
            yield return CreateRequest(path: "/later", capturedAt: DateTimeOffset.UnixEpoch.AddDays(1));
            yield return CreateRequest(path: "/first", capturedAt: DateTimeOffset.UnixEpoch);
            throw new InvalidOperationException("Source was read beyond the limit.");
        }

        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions { MaxRequests = 2 });
        var result = await sut.ReplayAsync(ReadAsync(), null, CancellationToken.None);
        result.Total.Should().Be(2);
        handler.CapturedRequests.Select(m => m.RequestUri!.AbsolutePath).Should().Equal("/first", "/later");
    }

    [Test]
    public async Task ReplayAsync_ShouldReturnZero_WhenSourceIsEmpty()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        var result = await sut.ReplayAsync(
            ToAsyncEnumerable([]),
            onOutcome: null,
            CancellationToken.None);

        // Assert
        result.Total.Should().Be(0);
        result.Succeeded.Should().Be(0);
        result.Failed.Should().Be(0);
        handler.CapturedRequests.Should().BeEmpty();
    }

    // ── Dry run ───────────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldSucceedWithoutHttpCalls_WhenDryRun()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler, new ReplayOptions { DryRun = true });
        var requests = new[] { CreateRequest(), CreateRequest("POST", "/api/orders") };

        // Act
        var result = await sut.ReplayAsync(
            ToAsyncEnumerable(requests),
            onOutcome: null,
            CancellationToken.None);

        // Assert
        result.Total.Should().Be(2);
        result.Succeeded.Should().Be(2);
        result.Failed.Should().Be(0);
        handler.CapturedRequests.Should().BeEmpty();
    }

    // ── Success and failure counting ──────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldCountSucceeded_WhenHttpResponseReceived()
    {
        // Arrange — any HTTP response (even 4xx/5xx) is a success (got a response)
        var handler = new FakeHttpMessageHandler(HttpStatusCode.InternalServerError);
        var sut = CreateReplayer(handler);

        // Act
        var result = await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest()]),
            onOutcome: null,
            CancellationToken.None);

        // Assert
        result.Total.Should().Be(1);
        result.Succeeded.Should().Be(1);
        result.Failed.Should().Be(0);
    }

    [Test]
    public async Task ReplayAsync_ShouldCountFailed_WhenHttpThrows()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler(exception: new HttpRequestException("connection refused"));
        var sut = CreateReplayer(handler);

        // Act
        var result = await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest()]),
            onOutcome: null,
            CancellationToken.None);

        // Assert
        result.Total.Should().Be(1);
        result.Succeeded.Should().Be(0);
        result.Failed.Should().Be(1);
    }

    [Test]
    public async Task ReplayAsync_ShouldAccumulateCounts_ForMixedResults()
    {
        // Arrange — first request succeeds, second throws
        var callCount = 0;
        var mixedHandler = new MixedResultHandler(
            () => ++callCount == 1
                ? (HttpStatusCode.OK, null)
                : (HttpStatusCode.OK, new HttpRequestException("fail")));
        var httpClient = new HttpClient(mixedHandler) { BaseAddress = new Uri("http://localhost") };
        var sut = new RequestReplayer(httpClient, new ReplayOptions(), NullLogger<RequestReplayer>.Instance);

        // Act
        var result = await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(), CreateRequest()]),
            onOutcome: null,
            CancellationToken.None);

        // Assert
        result.Total.Should().Be(2);
        result.Succeeded.Should().Be(1);
        result.Failed.Should().Be(1);
    }

    private sealed class MixedResultHandler(Func<(HttpStatusCode Status, Exception? Exception)> factory)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var (status, ex) = factory();
            if (ex is not null) throw ex;
            return Task.FromResult(new HttpResponseMessage(status));
        }
    }

    // ── Replay header ─────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldAddReplayHeader_ToEveryRequest()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);
        var requests = new[] { CreateRequest(), CreateRequest("POST", "/api/orders") };

        // Act
        await sut.ReplayAsync(ToAsyncEnumerable(requests), null, CancellationToken.None);

        // Assert
        handler.CapturedRequests.Should().HaveCount(2);
        foreach (var msg in handler.CapturedRequests)
        {
            msg.Headers.TryGetValues(RequestReplayer.ReplayHeader, out var vals).Should().BeTrue();
            vals.Should().Contain("true");
        }
    }

    // ── Header forwarding ─────────────────────────────────────────────────────

    [TestCase("https://other.invalid/orders")]
    [TestCase("//other.invalid/orders")]
    [TestCase("/\\other.invalid/orders")]
    public async Task ReplayAsync_RejectsOffTargetPathsBeforeAuthentication(string path)
    {
        var handler = new FakeHttpMessageHandler();
        var authenticated = false;
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            Authentication = new() { ConfigureRequest = _ => authenticated = true }
        });
        var result = await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest(path: path)]), null, CancellationToken.None);
        result.Failed.Should().Be(1);
        authenticated.Should().BeFalse();
        handler.CapturedRequests.Should().BeEmpty();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task TargetCredentialsReplaceRecordedCustomAuthAndConnectionHeadersAreOmitted(bool useProvider)
    {
        var request = CreateRequest(headers: new Dictionary<string, string[]>
        {
            ["X-Tenant-Key"] = ["captured-secret", "another-secret"],
            ["connection"] = ["keep-alive, X-Transient", "Other"],
            ["X-Transient"] = ["internal"],
            ["other"] = ["private"]
        });
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            Authentication = useProvider
                ? new() { Provider = new StaticHeaderProvider("x-tenant-key", "staging") }
                : new() { HeaderName = "x-tenant-key", HeaderValue = "staging" }
        });
        await sut.ReplayAsync(ToAsyncEnumerable([request]), null, CancellationToken.None);

        var headers = handler.CapturedRequests.Single().Headers;
        headers.GetValues("X-Tenant-Key").Should().Equal("staging");
        headers.Contains("X-Transient").Should().BeFalse();
        headers.Contains("Other").Should().BeFalse();
    }

    [TestCase(false)]
    [TestCase(true)]
    public async Task RejectsTruncatedBodiesAndInvalidPathsInPreviewAndRun(bool dryRun)
    {
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            DryRun = dryRun,
            Authentication = new() { ConfigureRequest = _ => Assert.Fail("Unexpected auth callback") }
        });
        var partial = CreateRequest("POST", body: new RecordedBody
        {
            Text = "part", ContentType = "text/plain", Length = 9, Truncated = true
        });
        var outcomes = new List<ReplayOutcome>();
        var result = await sut.ReplayAsync(ToAsyncEnumerable(
            [partial, partial with { Body = partial.Body! with { Truncated = false, Redacted = true } },
                CreateRequest(path: "//other.invalid")]),
            outcomes.Add, CancellationToken.None);

        result.Failed.Should().Be(3);
        outcomes.Should().Contain(o => o.Error!.Contains("truncated"));
        outcomes.Should().Contain(o => o.Error!.Contains("redacted"));
        outcomes.Should().Contain(o => o.Error!.Contains("configured target"));
        handler.CapturedRequests.Should().BeEmpty();
    }

    [TestCase(200, 200, true)]
    [TestCase(404, 404, true)]
    [TestCase(201, 200, false)]
    [TestCase(200, 500, false)]
    public async Task CompareStatusReportsExactMatchesAndActualResponse(int expected, int actual, bool success)
    {
        var handler = new FakeHttpMessageHandler((HttpStatusCode)actual);
        using var sut = CreateReplayer(handler, new ReplayOptions { CompareStatus = true });
        var request = CreateRequest() with { Response = new() { StatusCode = expected, ElapsedMs = 1 } };
        var outcomes = new List<ReplayOutcome>();
        var result = await sut.ReplayAsync(ToAsyncEnumerable([request]), outcomes.Add, CancellationToken.None);

        result.Succeeded.Should().Be(success ? 1 : 0);
        result.Failed.Should().Be(success ? 0 : 1);
        outcomes.Single().StatusCode.Should().Be(actual);
        if (!success) outcomes.Single().Error.Should().Contain($"Expected HTTP {expected}, received HTTP {actual}");
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task CompareStatusRejectsMissingResponseWithoutSending(bool dryRun)
    {
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions { CompareStatus = true, DryRun = dryRun });
        var result = await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);
        result.Failed.Should().Be(1);
        handler.CapturedRequests.Should().BeEmpty();
    }

    [Test]
    public async Task ReplayAsync_ShouldForwardCustomHeaders()
    {
        // Arrange
        var headers = new Dictionary<string, string[]>
        {
            ["X-Custom-Header"] = ["custom-value"],
            ["Accept"] = ["application/json"]
        };
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(headers: headers)]),
            null,
            CancellationToken.None);

        // Assert
        var msg = handler.CapturedRequests.Single();
        msg.Headers.TryGetValues("X-Custom-Header", out var custom).Should().BeTrue();
        custom.Should().Contain("custom-value");
        msg.Headers.TryGetValues("Accept", out var accept).Should().BeTrue();
        accept.Should().Contain("application/json");
    }

    // Host and Transfer-Encoding live on request headers; Content-* live on content headers
    // so we test only the request-header-level blocks here.
    [TestCase("Host")]
    [TestCase("Transfer-Encoding")]
    [TestCase("Authorization")]
    [TestCase("pRoXy-AuThOrIzAtIoN")]
    [TestCase("cookie")]
    [TestCase("X-Api-Key")]
    [TestCase("Connection")]
    [TestCase("Keep-Alive")]
    [TestCase("Proxy-Connection")]
    [TestCase("TE")]
    [TestCase("Trailer")]
    [TestCase("Upgrade")]
    public async Task ReplayAsync_ShouldNotForwardBlockedHeader(string blockedHeader)
    {
        // Arrange
        var headers = new Dictionary<string, string[]>
        {
            [blockedHeader] = ["some-value"],
            ["X-Keep"] = ["keep-value"]
        };
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(headers: headers)]),
            null,
            CancellationToken.None);

        // Assert
        var msg = handler.CapturedRequests.Single();
        msg.Headers.GetValues("X-Keep").Should().Equal("keep-value");
        msg.Headers.Contains(blockedHeader).Should().BeFalse(
            because: $"{blockedHeader} should be stripped from replayed requests");
    }

    // ── Body forwarding ───────────────────────────────────────────────────────

    [TestCase(true)]
    [TestCase(false)]
    public async Task ReplayAsync_RejectsMalformedContentBeforeAuthenticationAndContinues(bool dryRun)
    {
        var invalidType = new RecordedBody { Text = "body", ContentType = "invalid type", Length = 4 };
        var invalidBytes = new RecordedBody { Base64Bytes = "?", ContentType = "application/octet-stream", Length = 1 };
        var handler = new FakeHttpMessageHandler();
        var authenticated = 0;
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            DryRun = dryRun,
            Authentication = new() { ConfigureRequest = _ => authenticated++ }
        });

        var records = ToAsyncEnumerable([
            CreateRequest("POST", body: invalidType),
            CreateRequest("POST", body: invalidBytes),
            CreateRequest()
        ]);
        var result = await sut.ReplayAsync(records, null, CancellationToken.None);

        result.Should().Be(new ReplayResult(3, 1, 2));
        authenticated.Should().Be(dryRun ? 0 : 1);
        handler.CapturedRequests.Should().HaveCount(dryRun ? 0 : 1);
    }

    [Test]
    public async Task ReplayAsync_ShouldForwardTextBody()
    {
        // Arrange
        var body = new RecordedBody { Text = "{\"key\":\"value\"}", ContentType = "application/json", Length = 15, Truncated = false };
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(method: "POST", body: body)]),
            null,
            CancellationToken.None);

        // Assert — body was captured inside the handler before message disposal
        handler.CapturedBodies.Should().HaveCount(1);
        var text = System.Text.Encoding.UTF8.GetString(handler.CapturedBodies[0]!);
        text.Should().Contain("{\"key\":\"value\"}");
    }

    [Test]
    public async Task ReplayAsync_ShouldForwardBinaryBody()
    {
        // Arrange
        var bytes = new byte[] { 1, 2, 3, 4 };
        var body = new RecordedBody { Base64Bytes = Convert.ToBase64String(bytes), ContentType = "application/octet-stream", Length = 4, Truncated = false };
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(method: "POST", body: body)]),
            null,
            CancellationToken.None);

        // Assert
        handler.CapturedBodies.Should().HaveCount(1);
        handler.CapturedBodies[0].Should().Equal(bytes);
    }

    [Test]
    public async Task ReplayAsync_ShouldNotSetContent_WhenNoBody()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(method: "GET", body: null)]),
            null,
            CancellationToken.None);

        // Assert
        handler.CapturedBodies.Single().Should().BeNull();
    }

    [TestCase(1)]
    [TestCase(2)]
    [TestCase(4)]
    [TestCase(8)]
    [TestCase(3)]
    [TestCase(5)]
    [TestCase(9)]
    [TestCase(6)]
    [TestCase(10)]
    [TestCase(12)]
    public void AuthenticationAcceptsEachMethodAndRejectsEachPair(int methods)
    {
        var auth = new ReplayAuthentication
        {
            Provider = (methods & 1) == 0 ? null : new StaticBearerTokenProvider("token"),
            OAuthClientCredentials = (methods & 2) == 0 ? null : new()
            {
                TokenEndpoint = "https://issuer.invalid/token", ClientId = "client", ClientSecret = "secret"
            },
            BearerToken = (methods & 4) == 0 ? null : "token",
            HeaderName = (methods & 8) == 0 ? null : "X-Key",
            HeaderValue = (methods & 8) == 0 ? null : "key",
            ConfigureRequest = _ => { }
        };
        Action validate = auth.Validate;
        if (methods is 1 or 2 or 4 or 8) validate.Should().NotThrow();
        else validate.Should().Throw<ArgumentException>().WithMessage("*only one*");
    }

    [TestCase(null, "value")]
    [TestCase("X-Key", null)]
    [TestCase("Bad Name", "value")]
    [TestCase("X-Key", "value\r\nInjected: yes")]
    public void RejectsInvalidCredentialsBeforeReplay(string? name, string? value)
    {
        Action create = () => CreateReplayer(new FakeHttpMessageHandler(), new ReplayOptions
        {
            Authentication = new() { HeaderName = name, HeaderValue = value }
        });
        create.Should().Throw<ArgumentException>();
    }

    // ── Authentication ────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_CallbackRunsAfterCustomProvider()
    {
        var handler = new FakeHttpMessageHandler();
        string? configuredToken = null;
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            Authentication = new ReplayAuthentication
            {
                Provider = new StaticBearerTokenProvider("provider-token"),
                ConfigureRequest = message =>
                {
                    configuredToken = message.Headers.Authorization?.Parameter;
                    message.Headers.Authorization = new AuthenticationHeaderValue("Bearer", "callback-token");
                }
            }
        });

        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);

        configuredToken.Should().Be("provider-token");
        var headers = handler.CapturedRequests.Single().Headers;
        headers.Authorization!.Parameter.Should().Be("callback-token");
        headers.Contains("X-Credential").Should().BeFalse();
    }

    [Test]
    public async Task ReplayAsync_DisposesContentAfterAuthenticationFailure()
    {
        var handler = new FakeHttpMessageHandler();
        HttpContent? captured = null;
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            Authentication = new ReplayAuthentication
            {
                ConfigureRequest = message =>
                {
                    captured = message.Content;
                    throw new InvalidOperationException("private-provider-token");
                }
            }
        });
        var body = new RecordedBody { Text = "payload", ContentType = "text/plain", Length = 7 };
        var outcomes = new List<ReplayOutcome>();
        var result = await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest("POST", body: body)]), outcomes.Add, CancellationToken.None);

        result.Failed.Should().Be(1);
        outcomes.Single().Error.Should().Contain("authentication failed").And.NotContain("private-provider-token");
        handler.CapturedRequests.Should().BeEmpty();
        captured.Should().NotBeNull();
        Func<Task> read = () => captured!.ReadAsStringAsync();
        await read.Should().ThrowAsync<ObjectDisposedException>();
    }

    [Test]
    public async Task ReplayAsync_ShouldApplyBearerToken_WhenAuthenticationConfigured()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var options = new ReplayOptions
        {
            Authentication = new ReplayAuthentication { BearerToken = "my-secret-token" }
        };
        var sut = CreateReplayer(handler, options);

        // Act
        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);

        // Assert
        var msg = handler.CapturedRequests.Single();
        msg.Headers.Authorization.Should().NotBeNull();
        msg.Headers.Authorization!.Scheme.Should().Be("Bearer");
        msg.Headers.Authorization!.Parameter.Should().Be("my-secret-token");
    }

    [Test]
    public async Task ReplayAsync_ShouldApplyCustomHeader_WhenAuthenticationConfigured()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var options = new ReplayOptions
        {
            Authentication = new ReplayAuthentication { HeaderName = "X-Api-Key", HeaderValue = "key-value" }
        };
        var sut = CreateReplayer(handler, options);

        // Act
        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);

        // Assert
        var msg = handler.CapturedRequests.Single();
        msg.Headers.TryGetValues("X-Api-Key", out var values).Should().BeTrue();
        values.Should().Contain("key-value");
    }

    [Test]
    public async Task ReplayAsync_ShouldInvokeConfigureRequest_WhenAuthenticationConfigured()
    {
        // Arrange
        var configureInvoked = false;
        var handler = new FakeHttpMessageHandler();
        var options = new ReplayOptions
        {
            Authentication = new ReplayAuthentication
            {
                ConfigureRequest = _ => configureInvoked = true
            }
        };
        var sut = CreateReplayer(handler, options);

        // Act
        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);

        // Assert
        configureInvoked.Should().BeTrue();
    }

    [Test]
    public async Task ReplayAsync_ShouldNotSetAuthHeader_WhenNoAuthentication()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler, new ReplayOptions { Authentication = null });

        // Act
        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, CancellationToken.None);

        // Assert
        handler.CapturedRequests.Single().Headers.Authorization.Should().BeNull();
    }

    // ── Outcome callback ──────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldInvokeOnOutcome_ForEachRequest()
    {
        // Arrange
        var outcomes = new List<ReplayOutcome>();
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);
        var requests = new[] { CreateRequest(), CreateRequest("POST", "/api/orders") };

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable(requests),
            onOutcome: o => outcomes.Add(o),
            CancellationToken.None);

        // Assert
        outcomes.Should().HaveCount(2);
        outcomes.Should().AllSatisfy(o => o.Success.Should().BeTrue());
    }

    [Test]
    public async Task ReplayAsync_DryRun_ShouldInvokeOnOutcome_WithNoStatusCode()
    {
        // Arrange
        var outcomes = new List<ReplayOutcome>();
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler, new ReplayOptions { DryRun = true });

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest()]),
            onOutcome: o => outcomes.Add(o),
            CancellationToken.None);

        // Assert
        outcomes.Should().HaveCount(1);
        outcomes[0].StatusCode.Should().BeNull();
        outcomes[0].Success.Should().BeTrue();
    }

    // ── Sorting ───────────────────────────────────────────────────────────────

    [TestCase(TimelineMode.None)]
    [TestCase(TimelineMode.Relative)]
    public async Task ReplayAsync_PreservesSourceOrderForTiedTimestamps(TimelineMode mode)
    {
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler, new ReplayOptions
        {
            Mode = mode
        });
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var records = Enumerable.Range(0, 40)
            .Select(i => CreateRequest(path: $"/{i}", capturedAt: DateTimeOffset.UnixEpoch.AddTicks(i % 2)))
            .ToArray();

        await sut.ReplayAsync(ToAsyncEnumerable(records), null, timeout.Token);

        var expected = records.Where((_, index) => index % 2 == 0)
            .Concat(records.Where((_, index) => index % 2 != 0));
        handler.CapturedRequests.Select(m => m.RequestUri!.AbsolutePath).Should().Equal(expected.Select(r => r.Path));
    }

    [Test]
    public async Task ReplayAsync_ShouldSortRequestsByTimestamp_BeforeSending()
    {
        // Arrange
        var t0 = DateTimeOffset.UtcNow;
        var req1 = CreateRequest(path: "/first", capturedAt: t0.AddSeconds(2));
        var req2 = CreateRequest(path: "/second", capturedAt: t0);
        var req3 = CreateRequest(path: "/third", capturedAt: t0.AddSeconds(1));
        var sentPaths = new List<string>();

        var handler = new CapturingPathHandler(sentPaths);
        var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://localhost") };
        var sut = new RequestReplayer(httpClient, new ReplayOptions(), NullLogger<RequestReplayer>.Instance);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([req1, req2, req3]),
            onOutcome: null,
            CancellationToken.None);

        // Assert — sent in chronological order (req2 → req3 → req1)
        sentPaths.Should().Equal("/second", "/third", "/first");
    }

    private sealed class CapturingPathHandler(List<string> paths) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            paths.Add(request.RequestUri!.PathAndQuery);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        }
    }

    // ── Parallel mode ─────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldSendAllRequests_InParallelMode()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler, new ReplayOptions { Mode = TimelineMode.None, Parallelism = 3 });
        var requests = Enumerable.Range(0, 5).Select(i => CreateRequest(path: $"/api/item/{i}")).ToArray();

        // Act
        var result = await sut.ReplayAsync(ToAsyncEnumerable(requests), null, CancellationToken.None);

        // Assert
        result.Total.Should().Be(5);
        result.Succeeded.Should().Be(5);
        handler.CapturedRequests.Should().HaveCount(5);
    }

    [TestCase(1)]
    [TestCase(3)]
    public async Task ReplayAsync_SpacesDispatchesAcrossWorkers(int parallelism)
    {
        var times = new System.Collections.Concurrent.ConcurrentQueue<TimeSpan>();
        var timer = System.Diagnostics.Stopwatch.StartNew();
        using var sut = CreateReplayer(new FakeHttpMessageHandler(), new ReplayOptions
        {
            DelayMs = 100,
            Parallelism = parallelism,
            Authentication = new() { ConfigureRequest = _ => times.Enqueue(timer.Elapsed) }
        });
        await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest(), CreateRequest(), CreateRequest()]),
            null, CancellationToken.None);

        var starts = times.ToArray();
        starts.Should().HaveCount(3);
        (starts[1] - starts[0]).Should().BeGreaterThan(TimeSpan.FromMilliseconds(70));
        (starts[2] - starts[1]).Should().BeGreaterThan(TimeSpan.FromMilliseconds(70));
    }

    [Test]
    public async Task ReplayAsync_DoesNotWaitAfterLastRequest()
    {
        using var sut = CreateReplayer(new FakeHttpMessageHandler(), new ReplayOptions { DelayMs = 60000 });
        using var cancellation = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var result = await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest()]), null, cancellation.Token);
        result.Succeeded.Should().Be(1);
    }

    [Test]
    public async Task ReplayAsync_RecordsIndividualTimeoutAndContinues()
    {
        var calls = 0;
        using var client = new HttpClient(new MixedResultHandler(() =>
            (HttpStatusCode.OK, ++calls == 1 ? new TaskCanceledException("timeout") : null)))
            { BaseAddress = new Uri("http://localhost") };
        using var sut = new RequestReplayer(client, new ReplayOptions(), NullLogger<RequestReplayer>.Instance);
        var result = await sut.ReplayAsync(ToAsyncEnumerable([CreateRequest(), CreateRequest()]), null, CancellationToken.None);
        result.Should().Be(new ReplayResult(2, 1, 1));
    }

    // ── Relative timeline mode ────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldSendAllRequests_InRelativeMode()
    {
        // Arrange — all at same timestamp so no waiting
        var now = DateTimeOffset.UtcNow;
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler, new ReplayOptions { Mode = TimelineMode.Relative });
        var requests = Enumerable.Range(0, 3)
            .Select(i => CreateRequest(path: $"/api/{i}", capturedAt: now))
            .ToArray();

        // Act
        var result = await sut.ReplayAsync(ToAsyncEnumerable(requests), null, CancellationToken.None);

        // Assert
        result.Total.Should().Be(3);
        result.Succeeded.Should().Be(3);
        handler.CapturedRequests.Should().HaveCount(3);
    }

    // ── Cancellation ──────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_StopsCollectingWhenSourceIgnoresCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        var handler = new FakeHttpMessageHandler();
        using var sut = CreateReplayer(handler);

        async IAsyncEnumerable<RecordedRequest> ReadAsync()
        {
            yield return CreateRequest();
            await cancellation.CancelAsync();
            yield return CreateRequest();
            throw new InvalidOperationException("Read continued after cancellation");
        }

        var replay = () => sut.ReplayAsync(ReadAsync(), null, cancellation.Token);

        await replay.Should().ThrowAsync<OperationCanceledException>();
        handler.CapturedRequests.Should().BeEmpty();
    }

    [Test]
    public async Task ReplayAsync_ShouldThrow_WhenCancelledBeforeStart()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // Act & Assert
        var act = async () => await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest()]),
            null,
            cts.Token);

        await act.Should().ThrowAsync<OperationCanceledException>();
    }

    // ── Query string ──────────────────────────────────────────────────────────

    [Test]
    public async Task ReplayAsync_ShouldAppendQueryString_WhenPresent()
    {
        // Arrange
        var handler = new FakeHttpMessageHandler();
        var sut = CreateReplayer(handler);

        // Act
        await sut.ReplayAsync(
            ToAsyncEnumerable([CreateRequest(queryString: "?foo=bar&baz=1")]),
            null,
            CancellationToken.None);

        // Assert
        handler.CapturedRequests.Single().RequestUri!.Query.Should().Be("?foo=bar&baz=1");
    }
}
