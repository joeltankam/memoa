using System.Net;
using FluentAssertions;
using Memoa.Replay.Authentication;
using NUnit.Framework;

namespace Memoa.Replay.Tests;

[TestFixture(TestOf = typeof(OAuthClientCredentialsProvider))]
internal sealed class OAuthClientCredentialsProviderTests
{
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
                    ? """{"access_token":"fresh","expires_in":3600}"""
                    : """{"access_token":"expiring","expires_in":0}""")
            };
        }
    }
}
