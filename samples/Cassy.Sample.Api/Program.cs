using Cassy;
using Cassy.Providers.AzureBlobStorage;

var builder = WebApplication.CreateBuilder(args);

// Register Cassy with Azure Blob Storage provider (using Azurite locally)
builder.Services
    .AddCassy(opts =>
    {
        opts.Capture.IncludeHeaders = true;
        opts.Capture.IncludeBody = true;
        opts.Capture.IncludeResponse = true;
        opts.Capture.IncludeResponseBody = true;
        opts.Pipeline.Mode = PipelineMode.Background;
    })
    .WriteTo.AzureBlobStorage(
        builder.Configuration.GetConnectionString("AzureStorage")
            ?? "UseDevelopmentStorage=true",
        opts =>
        {
            opts.ContainerName = "cassy-sample";
        });

var app = builder.Build();

app.UseCassy();

app.MapGet("/", () => "Cassy Sample API");

app.MapGet("/api/hello", () => Results.Ok(new { Message = "Hello, World!" }));

app.MapPost("/api/echo", async (HttpContext ctx) =>
{
    using var reader = new StreamReader(ctx.Request.Body);
    var body = await reader.ReadToEndAsync().ConfigureAwait(false);
    return Results.Ok(new { Echo = body });
});

app.MapGet("/health", () => Results.Ok("Healthy"));

await app.RunAsync().ConfigureAwait(false);
