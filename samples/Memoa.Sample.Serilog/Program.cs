using Memoa;
using Serilog;
using Serilog.Sinks.Memoa;

using var logger = new LoggerConfiguration()
    .WriteTo.Sink(new SampleConsoleSink())
    .CreateLogger();

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddMemoa(options =>
{
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.Capture.IncludeResponse = true;
}).WriteTo.Serilog(logger);

var app = builder.Build();
app.UseMemoa();
app.MapGet("/", () => "Hello, World!");
app.MapPost("/echo", () => Results.Ok(new { Message = "Echo" }));
await app.RunAsync().ConfigureAwait(false);

internal sealed class SampleConsoleSink : Serilog.Core.ILogEventSink
{
    public void Emit(Serilog.Events.LogEvent logEvent) =>
        Console.WriteLine($"{logEvent.RenderMessage()} · {logEvent.Properties["StatusCode"]}");
}
