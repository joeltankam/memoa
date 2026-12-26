using Cassy;
using Serilog;
using Cassy.Providers.Serilog;

using var logger = new LoggerConfiguration()
    .WriteTo.Sink(new SampleConsoleWriter())
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddCassy(options =>
{
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.Capture.IncludeResponse = true;
}).WriteTo.Serilog(logger);

var app = builder.Build();
app.UseCassy();
app.MapGet("/", () => "Hello, World!");
app.MapPost("/echo", () => Results.Ok(new { Message = "Echo" }));
await app.RunAsync().ConfigureAwait(false);

internal sealed class SampleConsoleWriter : Serilog.Core.ILogEventSink
{
    public void Emit(Serilog.Events.LogEvent logEvent) =>
        Console.WriteLine($"{logEvent.RenderMessage()} · {logEvent.Properties["StatusCode"]}");
}
