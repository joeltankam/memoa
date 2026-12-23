using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Memoa.Internal;

/// <summary>
/// ASP.NET Core middleware that captures HTTP requests and delivers them to registered sinks.
/// </summary>
internal sealed class MemoaMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IRequestPipeline _pipeline;
    private readonly ILogger<MemoaMiddleware> _logger;
    private readonly IOptionsMonitor<MemoaOptions> _optionsMonitor;

    public MemoaMiddleware(
        RequestDelegate next,
        IRequestPipeline pipeline,
        ILogger<MemoaMiddleware> logger,
        IOptionsMonitor<MemoaOptions> optionsMonitor)
    {
        _next = next;
        _pipeline = pipeline;
        _logger = logger;
        _optionsMonitor = optionsMonitor;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var options = _optionsMonitor.CurrentValue;
        if (!options.Enabled)
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        var request = context.Request;
        var path = request.Path.Value ?? "/";
        var method = request.Method;
        if (!ShouldCapture(path, method, options))
        {
            MemoaDiagnostics.RequestsSkipped.Add(1);
            await _next(context).ConfigureAwait(false);
            return;
        }

        using var activity = MemoaDiagnostics.ActivitySource.StartActivity("memoa.capture");
        var requestId = Guid.NewGuid();
        var capturedAt = DateTimeOffset.UtcNow;
        var capture = options.Capture;
        var correlationId = CaptureMetadata.GetCorrelationId(request.Headers, options);
        activity?.SetTag("memoa.request.id", requestId.ToString());
        activity?.SetTag("http.method", method);
        activity?.SetTag("http.path", path);
        if (correlationId is not null)
        {
            activity?.SetTag("memoa.correlation_id", correlationId);
        }

        var bodyLength = capture.IncludeBody ? request.ContentLength.GetValueOrDefault() : 0L;
        var captureResponseBody = capture.IncludeResponse && capture.IncludeResponseBody;
        var excludeBodies = (bodyLength > 0 || captureResponseBody) && GlobMatcher.IsMatchAny(path, capture.BodyExcludePathPatterns);
        var body = bodyLength > 0 && !excludeBodies
            ? await BodyCapture.ReadRequestAsync(request, bodyLength, capture).ConfigureAwait(false)
            : null;
        var headers = capture.IncludeHeaders ? CaptureMetadata.GetHeaders(request.Headers, capture) : null;

        RecordedResponse? response = null;
        if (capture.IncludeResponse)
        {
            response = await InvokeWithResponseCaptureAsync(context, capture, captureResponseBody && !excludeBodies).ConfigureAwait(false);
        }
        else
        {
            await _next(context).ConfigureAwait(false);
        }

        var recording = new RecordedRequest
        {
            Id = requestId,
            CapturedAtUtc = capturedAt,
            CorrelationId = correlationId,
            Method = method,
            Scheme = request.Scheme,
            Host = request.Host.Value ?? string.Empty,
            PathBase = request.PathBase.Value,
            Path = path,
            QueryString = CaptureMetadata.GetQueryString(request.QueryString.Value, capture),
            Protocol = request.Protocol,
            RouteValues = capture.IncludeRouteValues ? CaptureMetadata.GetRouteValues(context) : null,
            Headers = headers,
            ClientIp = capture.IncludeClientIp ? context.Connection.RemoteIpAddress?.ToString() : null,
            Body = body,
            Response = response
        };

        MemoaDiagnostics.RequestsCaptured.Add(1);
        try
        {
            await _pipeline.SubmitAsync(recording, context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to submit captured request {RequestId} to pipeline", requestId);
        }
    }

    private static bool ShouldCapture(string path, string method, MemoaOptions options)
    {
        var filters = options.Filters;
        var pathFilter = new PathFilter(filters.PathIncludePatterns, filters.PathExcludePatterns);
        if (!pathFilter.ShouldInclude(path))
        {
            return false;
        }

        if (filters.Methods.Count > 0 && !filters.Methods.Contains(method, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        // Excluded paths and methods do not consume the sampling budget.
        if (options.Sampling.Rate < 1.0 && Random.Shared.NextDouble() >= options.Sampling.Rate)
        {
            return false;
        }

        return true;
    }

    private async Task<RecordedResponse> InvokeWithResponseCaptureAsync(
        HttpContext context, MemoaCaptureOptions options, bool captureBody)
    {
        var response = context.Response;
        var originalBody = captureBody ? response.Body : null;
        using var stream = originalBody is null ? null : new ResponseCaptureStream(originalBody, options.MaxResponseBodySizeBytes);
        if (stream is not null)
        {
            response.Body = stream;
        }

        var started = Stopwatch.GetTimestamp();
        TimeSpan elapsed;
        try
        {
            await _next(context).ConfigureAwait(false);
            elapsed = Stopwatch.GetElapsedTime(started);
        }
        finally
        {
            if (originalBody is not null)
            {
                response.Body = originalBody;
            }
        }

        return new RecordedResponse
        {
            StatusCode = response.StatusCode,
            ElapsedMs = elapsed.TotalMilliseconds,
            Headers = options.IncludeHeaders ? CaptureMetadata.GetHeaders(response.Headers, options) : new Dictionary<string, string[]>(),
            Body = stream is null ? null : BodyCapture.ReadResponse(stream, response.ContentType, options)
        };
    }
}
