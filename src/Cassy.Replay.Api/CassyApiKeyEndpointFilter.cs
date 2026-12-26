using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy.Replay.Api;

/// <summary>
/// Endpoint filter that validates the API key header on replay endpoints.
/// </summary>
internal sealed class CassyApiKeyEndpointFilter : IEndpointFilter
{
    public async ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext context, EndpointFilterDelegate next)
    {
        var options = context.HttpContext.RequestServices.GetRequiredService<CassyReplayApiOptions>();

        if (string.IsNullOrWhiteSpace(options.ApiKey) ||
            !context.HttpContext.Request.Headers.TryGetValue(options.ApiKeyHeaderName, out var values) ||
            values.Count != 1 || string.IsNullOrWhiteSpace(values[0]) || values[0]!.Contains(',') ||
            !CryptographicOperations.FixedTimeEquals(Digest(options.ApiKey), Digest(values[0]!)))
        {
            context.HttpContext.RequestServices.GetRequiredService<ILogger<CassyApiKeyEndpointFilter>>()
                .LogWarning("Replay API key authentication failed");
            return Results.Unauthorized();
        }

        return await next(context).ConfigureAwait(false);
    }

    private static byte[] Digest(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
