using System.Net;
using FluentAssertions;
using Cassy.Replay.Authentication;
using NUnit.Framework;

namespace Cassy.Replay.Tests;

[TestFixture(TestOf = typeof(OAuthClientCredentialsProvider))]
internal sealed class OAuthClientCredentialsProviderTests
{
    [TestCase(65536)]
    [TestCase(65537)]
    public async Task TokenLimitAppliesWithoutContentLength(int size)
    {
        var json = """{"access_token":"bounded"}""".PadRight(size);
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
            ClientSecret = "test-secret"
        }, client);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));

        async Task<string?> AuthenticateAsync()
        {
            using var request = new HttpRequestMessage();
            await provider.AuthenticateAsync(request, timeout.Token);
            return request.Headers.Authorization?.Parameter;
        }

        // The first token is already inside the refresh window. Hold the next
        // response until the other callers have joined the refresh.
        var first = await AuthenticateAsync();
        first.Should().Be("expiring");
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

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(refreshing
                    ? """{"access_token":"fresh","expires_in":"3600"}"""
                    : """{"access_token":"expiring","expires_in":0}""")
            };
        }
    }
}
