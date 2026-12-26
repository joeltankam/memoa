# Implement a custom provider

[Documentation](README.md) / [Development](README.md#development)

Implement `IRequestWriter` to receive each captured `RecordedRequest` asynchronously. For example,
to log server errors without storing request contents, enable response
metadata and register the provider as a singleton.

```csharp
using Cassy;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCassy(o =>
{
    o.Capture.IncludeResponse = true;
    o.Capture.IncludeHeaders = false;
    o.Capture.IncludeQueryString = false;
    o.Capture.IncludeBody = false;
});
builder.Services.AddSingleton<IRequestWriter, ServerErrorProvider>();

var app = builder.Build();
app.UseCassy();
app.MapGet("/example", () => Results.StatusCode(503));
await app.RunAsync();

public sealed class ServerErrorProvider(ILogger<ServerErrorProvider> logger) : IRequestWriter
{
    public ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (request.Response?.StatusCode is >= 500 and < 600)
        {
            logger.LogWarning("Server error on request {RequestId}", request.Id);
        }

        return ValueTask.CompletedTask;
    }
}
```

Multiple workers and inline requests can call a provider concurrently. Keep shared
state thread-safe. Propagate storage failures so the [pipeline](pipeline.md)
can count them and apply its configured retry policy. For durable writes,
use the request ID as a unique key.

## Support replay

Implement `IRequestReader` to expose an async stream of recordings. Apply
indexed restrictions in storage first. Then call `query.ApplyAsync(records,
cancellationToken)` to apply the common filters and stop at the match limit.
See the [file reader](../src/Cassy.Providers.File/FileProvider.cs) and
[shared SQL reader](../src/Shared/RecordingStore.cs) for complete examples.

[Register a replay source](replay-api.md) · [Compare built-in providers](providers/README.md)
