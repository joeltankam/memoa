using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cassy.Internal;

/// <summary>
/// ASP.NET Core middleware that captures HTTP requests and delivers them to registered writers.
/// </summary>
internal sealed class CassyMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IRequestPipeline _pipeline;
    private readonly ILogger<CassyMiddleware> _logger;
    private readonly IOptionsMonitor<CassyOptions> _optionsMonitor;

    public CassyMiddleware(
        RequestDelegate next,
        IRequestPipeline pipeline,
        ILogger<CassyMiddleware> logger,
        IOptionsMonitor<CassyOptions> optionsMonitor)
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
            CassyDiagnostics.RequestsSkipped.Add(1);
            await _next(context).ConfigureAwait(false);
            return;
        }

        using var activity = CassyDiagnostics.ActivitySource.StartActivity("cassy.capture");
        var requestId = Guid.NewGuid();
        var capturedAt = DateTimeOffset.UtcNow;
        var capture = options.Capture;
        var correlationId = CaptureMetadata.GetCorrelationId(request.Headers, options);
        activity?.SetTag("cassy.request.id", requestId.ToString());
        activity?.SetTag("http.method", method);
        activity?.SetTag("http.path", path);
        if (correlationId is not null)
        {
            activity?.SetTag("cassy.correlation_id", correlationId);
        }

        var captureResponseBody = capture.IncludeResponse && capture.IncludeResponseBody;
        var excludeBodies = GlobMatcher.IsMatchAny(path, capture.BodyExcludePathPatterns);
        RecordedBody? body = null;
        try
        {
            if (capture.IncludeBody && !excludeBodies && request.ContentLength != 0 &&
                context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpRequestBodyDetectionFeature>()?.CanHaveBody != false)
            {
                body = await BodyCapture.ReadRequestAsync(request, request.ContentLength, capture).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (!context.RequestAborted.IsCancellationRequested)
        {
            _logger.LogWarning(ex, "Failed to capture request body for {RequestId}", requestId);
        }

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

        CassyDiagnostics.RequestsCaptured.Add(1);
        try
        {
            await _pipeline.SubmitAsync(recording, context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(ex, "Failed to submit captured request {RequestId} to pipeline", requestId);
        }
    }

    private static bool ShouldCapture(string path, string method, CassyOptions options)
    {
        var filters = options.Filters;
        if (!GlobMatcher.ShouldInclude(path, filters.PathIncludePatterns, filters.PathExcludePatterns))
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
        HttpContext context, CassyCaptureOptions options, bool captureBody)
    {
        var response = context.Response;
        Stream? originalBody = null;
        ResponseCaptureStream? wrapper = null;
        if (captureBody)
        {
            try
            {
                originalBody = response.Body;
                wrapper = new ResponseCaptureStream(originalBody, options.MaxResponseBodySizeBytes);
                response.Body = wrapper;
            }
            catch (Exception ex)
            {
                if (wrapper is not null)
                {
                    await wrapper.DisposeAsync().ConfigureAwait(false);
                }
                wrapper = null;
                originalBody = null;
                _logger.LogWarning(ex, "Failed to set up response body capture");
            }
        }

        using var stream = wrapper;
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
