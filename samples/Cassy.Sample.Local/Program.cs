using Cassy;
using Cassy.Providers.File;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

var metrics = builder.Configuration.GetValue<bool>("Demo:Metrics");
if (metrics)
{
    builder.Services.AddOpenTelemetry()
        .WithMetrics(meter => meter.AddMeter("Cassy").AddPrometheusExporter());
}

builder.Services.AddCassy(options =>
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
app.UseCassy();
if (metrics)
{
    app.MapPrometheusScrapingEndpoint();
}

app.MapGet("/health", () => Results.Ok());
app.MapGet("/hello", () => "Hello from Cassy!");
await app.RunAsync().ConfigureAwait(false);
