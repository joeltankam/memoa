using Cassy;
using Cassy.Replay.Api;
using Cassy.Providers.File;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.ConfigureKestrel(server => server.ListenLocalhost(5081, listener => listener.UseHttps()));

var captureDir = Path.Combine(builder.Environment.ContentRootPath, "captured-requests");

// Configure Cassy capture with file provider
builder.Services.AddCassy(options =>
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

// Configure replay API with file source (FileProvider implements IRequestReader)
builder.Services.AddCassyReplay(options =>
{
    options.ApiKey = !string.IsNullOrWhiteSpace(builder.Configuration["ReplayKey"])
        ? builder.Configuration["ReplayKey"]
        : throw new InvalidOperationException("Set ReplayKey before starting this sample.");
    options.TargetBaseUrl = builder.Configuration["ReplayTarget"];
});

var app = builder.Build();

app.UseCassy();
app.MapCassyReplay();

app.MapGet("/", () => "Hello! POST to /api/test to capture requests, then use /replay to replay them.");
app.MapPost("/api/test", () => Results.Ok(new { Status = "captured" }));

app.Run();
