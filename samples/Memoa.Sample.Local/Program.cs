using Memoa;
using Memoa.Sinks.File;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

var metrics = builder.Configuration.GetValue<bool>("Demo:Metrics");
if (metrics)
{
    builder.Services.AddOpenTelemetry()
        .WithMetrics(meter => meter.AddMeter("Memoa").AddPrometheusExporter());
}

builder.Services.AddMemoa(options =>
{
    options.Filters.Methods = ["GET"];
    options.Filters.PathIncludePatterns = ["/hello"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.CorrelationIdHeader = string.Empty;
    // Finish writing before the next command reads the recording.
    options.Pipeline.Mode = builder.Configuration.GetValue<bool>("Demo:Background")
        ? PipelineMode.Background : PipelineMode.Inline;
}).WriteTo.FileSystem(Path.Combine(builder.Environment.ContentRootPath, "captures"));

var app = builder.Build();
app.UseMemoa();
if (metrics)
{
    app.MapPrometheusScrapingEndpoint();
}

app.MapGet("/health", () => Results.Ok());
app.MapGet("/hello", () => "Hello from Memoa!");
await app.RunAsync().ConfigureAwait(false);
