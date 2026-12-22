using Memoa;
using Memoa.Replay.Api;
using Memoa.Sinks.File;

var builder = WebApplication.CreateBuilder(args);

var captureDir = Path.Combine(builder.Environment.ContentRootPath, "captured-requests");

// Configure Memoa capture with file sink
builder.Services.AddMemoa(options =>
{
    options.Filters.PathIncludePatterns = ["/api/**"];
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.Capture.IncludeBody = false;
})
.WriteTo.FileSystem(opts =>
{
    opts.OutputDirectory = captureDir;
});

// Configure replay API with file source (FileSink implements IRequestSource)
builder.Services.AddMemoaReplay(options =>
{
    options.ApiKey = !string.IsNullOrWhiteSpace(builder.Configuration["ReplayKey"])
        ? builder.Configuration["ReplayKey"]
        : throw new InvalidOperationException("Set ReplayKey before starting this sample.");
    options.TargetBaseUrl = builder.Configuration["ReplayTarget"];
});

var app = builder.Build();

app.UseMemoa();
app.MapMemoaReplay();

app.MapGet("/", () => "Hello! POST to /api/test to capture requests, then use /replay to replay them.");
app.MapPost("/api/test", () => Results.Ok(new { Status = "captured" }));

app.Run();
