using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using Cassy;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
var count = args.Length == 0 ? 20_000 : int.Parse(args[0]);
if (count < 1000) throw new ArgumentOutOfRangeException(nameof(args), "Use at least 1000 requests.");

Console.WriteLine($"{RuntimeInformation.FrameworkDescription}, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, {Environment.ProcessorCount} logical CPUs");
Console.WriteLine("case,requests,submit/s,p50_us,p99_us,allocated_B/request,written,dropped,drain_ms");
foreach (var scenario in Enum.GetValues<Scenario>())
{
    await RunAsync(scenario, 2_000, warmup: true).ConfigureAwait(false);
    await RunAsync(scenario, count, warmup: false).ConfigureAwait(false);
}

static async Task RunAsync(Scenario scenario, int count, bool warmup)
{
    const int capacity = 256;
    var stalled = scenario == Scenario.Stalled;
    var writer = new ProbeWriter(stalled);
    var services = new ServiceCollection().AddLogging();
    services.AddSingleton<IRequestWriter>(writer);
    services.AddCassy(options =>
    {
        options.Pipeline.Mode = scenario is Scenario.Background or Scenario.Stalled
            ? PipelineMode.Background : PipelineMode.Inline;
        options.Pipeline.ChannelCapacity = capacity;
        options.Pipeline.FullMode = stalled ? ChannelFullMode.DropWrite : ChannelFullMode.Wait;
        options.Capture.IncludeBody = scenario != Scenario.Metadata;
    });

    using var provider = services.BuildServiceProvider();
    var app = new ApplicationBuilder(provider);
    if (scenario != Scenario.Baseline) app.UseCassy();
    app.Run(static _ => Task.CompletedTask);
    var invoke = app.Build();
    var worker = provider.GetRequiredService<IHostedService>();
    await worker.StartAsync(CancellationToken.None).ConfigureAwait(false);

    long drops = 0;
    using var listener = new MeterListener();
    listener.InstrumentPublished = (instrument, meter) =>
    {
        if (instrument.Meter.Name == "Cassy" && instrument.Name == "cassy.requests.dropped")
            meter.EnableMeasurementEvents(instrument);
    };
    listener.SetMeasurementEventCallback<long>((_, delta, _, _) => Interlocked.Add(ref drops, delta));
    listener.Start();

    var payload = Encoding.UTF8.GetBytes("{\"data\":\"" + new string('a', 1013) + "\"}");
    var samples = new long[count];
    var allocated = GC.GetTotalAllocatedBytes(precise: true);
    var start = Stopwatch.GetTimestamp();
    for (var i = 0; i < count; i++)
    {
        var before = Stopwatch.GetTimestamp();
        var context = new DefaultHttpContext { RequestServices = provider };
        context.Request.Method = "POST";
        context.Request.Path = "/orders";
        context.Request.ContentType = "application/json";
        context.Request.ContentLength = payload.Length;
        context.Request.Body = new MemoryStream(payload, writable: false);
        await invoke(context).ConfigureAwait(false);
        samples[i] = Stopwatch.GetTimestamp() - before;
    }
    var submitted = Stopwatch.GetTimestamp();
    writer.Release();
    await worker.StopAsync(CancellationToken.None).ConfigureAwait(false);
    var drained = Stopwatch.GetTimestamp();
    allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;

    if (scenario != Scenario.Baseline && writer.Written + drops != count)
        throw new InvalidOperationException($"Unaccounted captures in {scenario}: {writer.Written} written, {drops} dropped of {count}");
    if (stalled && writer.Written is < capacity or > capacity + 1)
        throw new InvalidOperationException("Stalled writer exceeded queue and worker bounds.");
    if (warmup) return;

    Array.Sort(samples);
    double Percentile(double p) => samples[(int)Math.Ceiling(p * count) - 1] * 1e6 / Stopwatch.Frequency;
    var rate = count / Stopwatch.GetElapsedTime(start, submitted).TotalSeconds;
    var drain = Stopwatch.GetElapsedTime(submitted, drained).TotalMilliseconds;
    Console.WriteLine($"{scenario},{count},{rate:F0},{Percentile(0.5):F2},{Percentile(0.99):F2},{allocated / count},{writer.Written},{drops},{drain:F2}");
}

internal enum Scenario { Baseline, Metadata, Inline, Background, Stalled }

internal sealed class ProbeWriter(bool stalled) : IRequestWriter
{
    private readonly TaskCompletionSource _gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _written;
    public int Written => Volatile.Read(ref _written);
    public void Release() => _gate.TrySetResult();

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        if (stalled) await _gate.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
        Interlocked.Increment(ref _written);
    }
}
