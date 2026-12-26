using Cassy;
using Serilog;
using Serilog.Events;

namespace Cassy.Providers.Serilog;

/// <summary>
/// Cassy <see cref="IRequestWriter"/> that writes captured requests as structured Serilog log events.
/// Requests flow through the Cassy pipeline and are emitted to the configured Serilog destinations.
/// </summary>
public sealed class SerilogProvider : IRequestWriter
{
    private static readonly MessageTemplate Template =
        new global::Serilog.Parsing.MessageTemplateParser().Parse("HTTP {Method} {Path} captured");
    private readonly ILogger _logger;
    private readonly SerilogProviderOptions _options;

    public SerilogProvider(ILogger logger, SerilogProviderOptions? options = null)
    {
        _logger = logger.ForContext<SerilogProvider>();
        _options = options ?? new SerilogProviderOptions();
    }

    public ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        if (!_logger.IsEnabled(_options.Level))
        {
            return ValueTask.CompletedTask;
        }

        var logEvent = CreateLogEvent(request);
        _logger.Write(logEvent);

        return ValueTask.CompletedTask;
    }

    private LogEvent CreateLogEvent(RecordedRequest request)
    {
        var properties = new List<LogEventProperty>
        {
            new("RequestId", new ScalarValue(request.Id)),
            new("Method", new ScalarValue(request.Method)),
            new("Path", new ScalarValue(request.Path)),
            new("Scheme", new ScalarValue(request.Scheme)),
            new("Host", new ScalarValue(request.Host)),
            new("CapturedAtUtc", new ScalarValue(request.CapturedAtUtc)),
            new("CorrelationId", new ScalarValue(request.CorrelationId))
        };

        if (_options.IncludeQueryString && request.QueryString is not null)
        {
            properties.Add(new("QueryString", new ScalarValue(request.QueryString)));
        }

        if (request.Response is not null)
        {
            properties.Add(new("StatusCode", new ScalarValue(request.Response.StatusCode)));
            properties.Add(new("ElapsedMs", new ScalarValue(request.Response.ElapsedMs)));

            if (_options.IncludeResponseBody && request.Response.Body is not null)
            {
                properties.Add(new("ResponseBody", new ScalarValue(
                    TruncateBody(request.Response.Body.Text))));
                properties.Add(new("ResponseContentType", new ScalarValue(
                    request.Response.Body.ContentType)));
            }
        }

        if (_options.IncludeRequestBody && request.Body is not null)
        {
            properties.Add(new("RequestBody", new ScalarValue(TruncateBody(request.Body.Text))));
            properties.Add(new("RequestContentType", new ScalarValue(request.Body.ContentType)));
            properties.Add(new("RequestBodyLength", new ScalarValue(request.Body.Length)));
        }

        if (_options.IncludeHeaders && request.Headers is not null)
        {
            var headerDict = new Dictionary<ScalarValue, LogEventPropertyValue>();
            foreach (var (key, values) in request.Headers)
            {
                headerDict[new ScalarValue(key)] = new ScalarValue(string.Join(", ", values));
            }

            properties.Add(new("Headers", new DictionaryValue(headerDict)));
        }

        if (request.ClientIp is not null)
        {
            properties.Add(new("ClientIp", new ScalarValue(request.ClientIp)));
        }

        return new LogEvent(
            request.CapturedAtUtc,
            _options.Level,
            exception: null,
            Template,
            properties);
    }

    private string? TruncateBody(string? body)
    {
        if (body is null)
        {
            return null;
        }

        if (body.Length <= _options.MaxBodyLength)
        {
            return body;
        }

        return body[.._options.MaxBodyLength] + "...[truncated]";
    }
}
