using Memoa;
using Memoa.Sinks.File;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMemoa(options =>
{
    options.Filters.Methods = ["GET"];
    options.Filters.PathIncludePatterns = ["/hello"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.CorrelationIdHeader = string.Empty;
    // Finish writing before the next command reads the recording.
    options.Pipeline.Mode = PipelineMode.Inline;
}).WriteTo.FileSystem(Path.Combine(builder.Environment.ContentRootPath, "captures"));

var app = builder.Build();
app.UseMemoa();
app.MapGet("/hello", () => "Hello from Memoa!");
await app.RunAsync().ConfigureAwait(false);
