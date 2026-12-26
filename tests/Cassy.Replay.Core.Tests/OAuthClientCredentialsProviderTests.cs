using System.Net;
using FluentAssertions;
using Cassy.Replay.Authentication;
using NUnit.Framework;

namespace Cassy.Replay.Tests;

[TestFixture(TestOf = typeof(OAuthClientCredentialsProvider))]
internal sealed class OAuthClientCredentialsProviderTests
{
    private static OAuthClientCredentialsOptions Options() => new()
    {
        TokenEndpoint = "https://issuer.invalid/token", ClientId = "client", ClientSecret = "secret"
    };

    [Test]
    public void HttpRequiresExplicitDevelopmentOptIn()
    {
        var options = Options();
        options.TokenEndpoint = "http://localhost/token";
        Action validate = options.Validate;
        validate.Should().Throw<ArgumentException>().WithMessage("*HTTPS*");
        options.AllowInsecureHttp = true;
        validate.Should().NotThrow();
        options.ExpiryBuffer = TimeSpan.MaxValue;
        validate.Should().Throw<Microsoft.Extensions.Options.OptionsValidationException>();
    }

    [TestCase("{")]
    [TestCase("[]")]
    [TestCase("{}")]
    [TestCase("""{"access_token":42,"expires_in":120}""")]
    [TestCase("""{"access_token":" ","expires_in":120}""")]
    [TestCase("""{"access_token":"a","token_type":"Basic","expires_in":120}""")]
    [TestCase("""{"access_token":"a"}""")]
    [TestCase("""{"access_token":"a","expires_in":null}""")]
    [TestCase("""{"access_token":"a","expires_in":"abc"}""")]
    [TestCase("""{"access_token":"a","expires_in":1.5}""")]
    [TestCase("""{"access_token":"a","expires_in":-1}""")]
    [TestCase("""{"access_token":"a","expires_in":0}""")]
    [TestCase("""{"access_token":"a","expires_in":60}""")]
    [TestCase("""{"access_token":"a","expires_in":2147483648}""")]
    public async Task InvalidResponseCannotAuthenticate(string json)
    {
        using var client = new HttpClient(new TokenHandler(json));
        using var provider = new OAuthClientCredentialsProvider(Options(), client);
        using var message = new HttpRequestMessage();
        Func<Task> send = () => provider.AuthenticateAsync(message, CancellationToken.None).AsTask();
        await send.Should().ThrowAsync<InvalidDataException>();
        message.Headers.Authorization.Should().BeNull();
    }

    [Test]
    public async Task FailedAndCancelledRefreshCanBeRetried()
    {
        using var handler = new RefreshHandler();
        using var client = new HttpClient(handler);
        var options = Options();
        options.ExpiryBuffer = TimeSpan.Zero;
        using var provider = new OAuthClientCredentialsProvider(options, client);
        using var message = new HttpRequestMessage();
        await provider.AuthenticateAsync(message, CancellationToken.None);
        await Task.Delay(1100);
        using var next = new HttpRequestMessage();
        using var cancellation = new CancellationTokenSource();
        Func<Task> cancelled = async () =>
        {
            var pending = provider.AuthenticateAsync(next, cancellation.Token);
            cancellation.Cancel();
            await pending;
        };
        await cancelled.Should().ThrowAsync<OperationCanceledException>();
        handler.AllowRefresh.TrySetResult();
        handler.Fail = true;
        Func<Task> refresh = () => provider.AuthenticateAsync(next, CancellationToken.None).AsTask();
        await refresh.Should().ThrowAsync<HttpRequestException>();
        next.Headers.Authorization.Should().BeNull();
        handler.Fail = false;
        await refresh();
        next.Headers.Authorization!.Parameter.Should().Be("fresh");
    }

    [TestCase(65536)]
    [TestCase(65537)]
    public async Task TokenLimitAppliesWithoutContentLength(int size)
    {
        var json = """{"access_token":"bounded","expires_in":3600}""".PadRight(size);
        using var client = new HttpClient(new TokenHandler(json));
        using var provider = new OAuthClientCredentialsProvider(new OAuthClientCredentialsOptions
        {
            TokenEndpoint = "https://issuer.invalid/token", ClientId = "client", ClientSecret = "secret"
        }, client);
        using var request = new HttpRequestMessage();
        Func<Task> authenticate = () => provider.AuthenticateAsync(request, CancellationToken.None).AsTask();
        if (size > 65536)
        {
            await authenticate.Should().ThrowAsync<InvalidDataException>().WithMessage("*64 KiB*");
        }
        else
        {
            await authenticate();
            request.Headers.Authorization!.Parameter.Should().Be("bounded");
        }
    }

    private sealed class NonSeekableStream(string json) : MemoryStream(System.Text.Encoding.UTF8.GetBytes(json))
    {
        public override bool CanSeek => false;
    }

    private sealed class TokenHandler(string json) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => Task.FromResult(new HttpResponseMessage { Content = new StreamContent(new NonSeekableStream(json)) });
    }

    [Test]
    public async Task AuthenticateAsync_ConcurrentCallersShareOneRefreshAndReuseTheNewToken()
    {
        using var handler = new RefreshHandler();
        using var client = new HttpClient(handler);
        using var provider = new OAuthClientCredentialsProvider(new OAuthClientCredentialsOptions
        {
            TokenEndpoint = "https://issuer.invalid/token",
            ClientId = "test-client",
            ClientSecret = "test-secret",
            ExpiryBuffer = TimeSpan.Zero
        }, client);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        async Task<string?> AuthenticateAsync()
        {
            using var request = new HttpRequestMessage();
            await provider.AuthenticateAsync(request, timeout.Token);
            return request.Headers.Authorization?.Parameter;
        }

        // Let the short-lived token expire. Hold the next
        // response until the other callers have joined the refresh.
        var first = await AuthenticateAsync();
        first.Should().Be("expiring");
        await Task.Delay(TimeSpan.FromMilliseconds(1100), timeout.Token);
        var pending = Enumerable.Range(0, 8).Select(_ => AuthenticateAsync()).ToArray();
        handler.AllowRefresh.TrySetResult();

        var tokens = await Task.WhenAll(pending);
        tokens.Should().OnlyContain(token => token == "fresh");
        var cached = await AuthenticateAsync();
        cached.Should().Be("fresh");
        handler.Requests.Should().Be(2);
    }

    private sealed class RefreshHandler : HttpMessageHandler
    {
        public bool Fail { get; set; }
        private int _requests;

        public TaskCompletionSource AllowRefresh { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Requests => Volatile.Read(ref _requests);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var refreshing = Interlocked.Increment(ref _requests) > 1;
            if (refreshing)
            {
                await AllowRefresh.Task.WaitAsync(cancellationToken);
            }

            if (Fail) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(refreshing
                    ? """{"access_token":"fresh","expires_in":"3600"}"""
                    : """{"access_token":"expiring","expires_in":1}""")
            };
        }
    }
}
