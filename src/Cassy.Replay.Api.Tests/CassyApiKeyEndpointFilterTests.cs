using System.Net;
using System.Net.Http.Json;
using FluentAssertions;
using Cassy.Replay.Api;
using Cassy.Replay.Api.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Moq;
using NUnit.Framework;

namespace Cassy.Replay.Api.Tests;

/// <summary>
/// Integration tests for <see cref="CassyApiKeyEndpointFilter"/> via TestServer.
/// </summary>
[TestFixture(TestOf = typeof(CassyApiKeyEndpointFilter))]
internal class CassyApiKeyEndpointFilterTests
{
    // ── Helpers ───────────────────────────────────────────────────────────────

    private static async Task<(IHost Host, HttpClient Client)> CreateTestHost(
        Action<CassyReplayApiOptions>? configureOptions = null, IRequestReader? reader = null)
    {
        var readerMock = new Mock<IRequestReader>(MockBehavior.Strict);
        readerMock
            .Setup(s => s.ReadAsync(It.IsAny<RequestQuery>(), It.IsAny<CancellationToken>()))
            .Returns(EmptyAsyncEnumerable());

        var host = await new HostBuilder()
            .ConfigureWebHost(webBuilder =>
            {
                webBuilder
                    .UseTestServer()
                    .ConfigureServices(services =>
                    {
                        services.AddRouting();
                        services.AddAuthentication("test").AddCookie("test");
                        services.AddAuthorizationBuilder().AddPolicy("operator", p => p.RequireClaim("operator"));
                        services.AddSingleton(reader ?? readerMock.Object);

                        services.AddCassyReplay(opts =>
                        {
                            opts.TargetBaseUrl = "http://localhost";
                            opts.AllowAnonymousReplay = true;
                            configureOptions?.Invoke(opts);
                        });
                    })
                    .Configure(app =>
                    {
                        app.UseRouting();
                        app.Use(async (context, next) =>
                        {
                            var identity = new System.Security.Claims.ClaimsIdentity("test");
                            if (context.Request.Headers.ContainsKey("X-Test-Operator"))
                                identity.AddClaim(new("operator", "yes"));
                            context.User = new(identity);
                            await next();
                        });
                        app.UseAuthorization();
                        app.UseEndpoints(endpoints =>
                        {
                            endpoints.MapCassyReplay();
                        });
                    });
            })
            .StartAsync();

        return (host, host.GetTestClient());
    }

    private static async IAsyncEnumerable<RecordedRequest> EmptyAsyncEnumerable()
    {
        await Task.CompletedTask;
        yield break;
    }

    // ── Tests ─────────────────────────────────────────────────────────────────

    [Test]
    public async Task ConflictingTargetCredentialsFailAtMapping()
    {
        Func<Task> start = () => CreateTestHost(o => o.TargetAuthentication = new()
        {
            BearerToken = "token", HeaderName = "X-Key", HeaderValue = "key"
        });
        await start.Should().ThrowAsync<ArgumentException>().WithMessage("*only one*");
    }

    [Test]
    public async Task NegativeOAuthRefreshBufferFailsWhenMappingRoutes()
    {
        Func<Task> start = () => CreateTestHost(options => options.TargetAuthentication = new()
        {
            OAuthClientCredentials = new() { ExpiryBuffer = TimeSpan.FromSeconds(-1) }
        });
        await start.Should().ThrowAsync<Microsoft.Extensions.Options.OptionsValidationException>()
            .WithMessage("*ExpiryBuffer*");
    }

    [TestCase("")]
    [TestCase("Bad Name")]
    [TestCase("Bad:Name")]
    public async Task InvalidHeaderFailsAtMapping(string name)
    {
        Func<Task> start = () => CreateTestHost(o => o.ApiKeyHeaderName = name);
        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*ApiKeyHeaderName*");
    }

    [TestCase("")]
    [TestCase(" ")]
    [TestCase("key,key")]
    [TestCase("key", "key")]
    public async Task RejectsMalformedHeaders(params string[] values)
    {
        var (host, client) = await CreateTestHost(o => o.ApiKey = "key");
        using (host)
        using (client)
        {
            client.DefaultRequestHeaders.TryAddWithoutValidation("X-Api-Key", values);
            (await client.GetAsync("/replay")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        }
    }

    [Test]
    public async Task PolicyAndKeyAreBothRequired()
    {
        var (host, client) = await CreateTestHost(o =>
        {
            o.AuthorizationPolicy = "operator";
            o.ApiKey = "key";
        });
        using (host)
        using (client)
        {
            client.DefaultRequestHeaders.Add("X-Api-Key", "key");
            (await client.GetAsync("/replay")).IsSuccessStatusCode.Should().BeFalse();
            client.DefaultRequestHeaders.Remove("X-Api-Key");
            client.DefaultRequestHeaders.Add("X-Test-Operator", "yes");
            (await client.GetAsync("/replay")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
            client.DefaultRequestHeaders.Add("X-Api-Key", "key");
            (await client.GetAsync("/replay")).StatusCode.Should().Be(HttpStatusCode.OK);
        }
    }

    [TestCase(null)]
    [TestCase("https://localhost")]
    public async Task ReplayRequiresProtectionByDefault(string? target)
    {
        Func<Task> start = () => CreateTestHost(options =>
        {
            options.AllowAnonymousReplay = false;
            options.TargetBaseUrl = target;
            options.ApiKey = " ";
        });
        await start.Should().ThrowAsync<InvalidOperationException>().WithMessage("*AuthorizationPolicy*ApiKey*");
    }

    [Test]
    public async Task ListAndRunRejectOversizedSelections()
    {
        var (host, client) = await CreateTestHost(options => options.MaxRecords = 2);
        using (host)
        using (client)
        {
            var list = await client.GetAsync("/replay?take=3");
            list.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var run = await client.PostAsJsonAsync("/replay/run", new { take = 3, dryRun = true });
            run.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var allowed = await client.PostAsJsonAsync("/replay/run", new { take = 2, dryRun = true });
            allowed.StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
    }

    [Test]
    public async Task BusyServerReturns429AndReleasesCapacityAfterCancellation()
    {
        var reader = new BlockingReader();
        var (host, client) = await CreateTestHost(options => options.MaxConcurrentJobs = 1, reader);
        using (host)
        using (client)
        {
            var first = await client.PostAsJsonAsync("/replay/run", new { dryRun = true });
            first.StatusCode.Should().Be(HttpStatusCode.Accepted);
            await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            var busy = await client.PostAsJsonAsync("/replay/run", new { dryRun = true });
            busy.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

            var location = first.Headers.Location!;
            var cancel = await client.PostAsync($"{location}/cancel", null);
            cancel.StatusCode.Should().Be(HttpStatusCode.OK);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            while ((await client.GetFromJsonAsync<ReplayJobInfo>(location, timeout.Token))!.Status == "Running")
                await Task.Delay(10, timeout.Token);

            var replacement = await client.PostAsJsonAsync("/replay/run", new { take = 0, dryRun = true });
            replacement.StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
    }

    [Test]
    public async Task HostShutdownCancelsSourceRead()
    {
        var reader = new BlockingReader();
        var (host, client) = await CreateTestHost(reader: reader);
        using (host)
        using (client)
        {
            var first = await client.PostAsJsonAsync("/replay/run", new { dryRun = true });
            first.StatusCode.Should().Be(HttpStatusCode.Accepted);
            await reader.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
            await host.StopAsync();
            await reader.Stopped.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class BlockingReader : IRequestReader
    {
        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Stopped { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query,
            [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Started.TrySetResult();
            try
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            finally
            {
                Stopped.TrySetResult();
            }
            yield break;
        }
    }

    [TestCase("take=-1")]
    [TestCase("take=many")]
    [TestCase("to=invalid")]
    [TestCase("from=2025-01-02&to=2025-01-01")]
    public async Task InvalidQueriesReturnBadRequest(string query)
    {
        var (host, client) = await CreateTestHost();
        using (host)
        using (client)
        {
            var response = await client.GetAsync("/replay?" + query);
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [TestCase("targetBaseUrl", "https://other.invalid")]
    [TestCase("authBearerToken", "token")]
    [TestCase("authentication", "{}")]
    [TestCase("parallelism", "11")]
    [TestCase("parallelism", "0")]
    [TestCase("timelineMode", "99")]
    [TestCase("dryRum", "true")]
    public async Task InvalidJobOptionsAreRejected(string key, string value)
    {
        var (host, client) = await CreateTestHost();
        using (host)
        using (client)
        {
            var response = await client.PostAsJsonAsync("/replay/run", new Dictionary<string, string> { [key] = value });
            response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }
    }

    [Test]
    public async Task MissingTargetAllowsOnlyDryRuns()
    {
        var (host, client) = await CreateTestHost(opts => opts.TargetBaseUrl = null);
        using (host)
        using (client)
        {
            var live = await client.PostAsJsonAsync("/replay/run", new { dryRun = false });
            live.StatusCode.Should().Be(HttpStatusCode.BadRequest);
            var preview = await client.PostAsJsonAsync("/replay/run", new { dryRun = true });
            preview.StatusCode.Should().Be(HttpStatusCode.Accepted);
        }
    }

    [Test]
    public async Task Endpoint_ShouldReturn200_WhenNoApiKeyConfigured()
    {
        // Arrange
        var (host, client) = await CreateTestHost(); // no ApiKey set

        // Act
        var response = await client.GetAsync("/replay");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Endpoint_ShouldReturn200_WhenCorrectApiKeyProvided()
    {
        // Arrange
        var (host, client) = await CreateTestHost(opts =>
        {
            opts.AllowAnonymousReplay = false;
            opts.ApiKey = "my-secret-key";
        });

        client.DefaultRequestHeaders.Add("X-Api-Key", "my-secret-key");

        // Act
        var response = await client.GetAsync("/replay");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Endpoint_ShouldReturn401_WhenApiKeyHeaderMissing()
    {
        // Arrange
        var (host, client) = await CreateTestHost(opts =>
        {
            opts.AllowAnonymousReplay = false;
            opts.ApiKey = "my-secret-key";
        });

        // Act — no API key header
        var response = await client.GetAsync("/replay");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Endpoint_ShouldReturn401_WhenWrongApiKeyProvided()
    {
        // Arrange
        var (host, client) = await CreateTestHost(opts =>
        {
            opts.ApiKey = "correct-key";
        });

        client.DefaultRequestHeaders.Add("X-Api-Key", "wrong-key");

        // Act
        var response = await client.GetAsync("/replay");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Endpoint_ShouldReturn401_WhenWrongCustomHeaderName()
    {
        // Arrange
        var (host, client) = await CreateTestHost(opts =>
        {
            opts.ApiKey = "my-key";
            opts.ApiKeyHeaderName = "X-Custom-Auth";
        });

        // Send in the default header, not the custom one
        client.DefaultRequestHeaders.Add("X-Api-Key", "my-key");

        // Act
        var response = await client.GetAsync("/replay");

        // Assert — should be rejected because the header name is wrong
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await host.StopAsync();
        host.Dispose();
    }

    [Test]
    public async Task Endpoint_ShouldReturn200_WhenCorrectCustomHeaderProvided()
    {
        // Arrange
        var (host, client) = await CreateTestHost(opts =>
        {
            opts.ApiKey = "my-key";
            opts.ApiKeyHeaderName = "X-Custom-Auth";
        });

        client.DefaultRequestHeaders.Add("X-Custom-Auth", "my-key");

        // Act
        var response = await client.GetAsync("/replay");

        // Assert
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        await host.StopAsync();
        host.Dispose();
    }
}
