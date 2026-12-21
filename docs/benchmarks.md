# Capture benchmark

Run from the repository root with .NET 10. Use a Release build outside the debugger.
For comparable results, disable tiered compilation for the benchmark process.

```bash
dotnet build benchmarks/Memoa.Benchmarks -c Release
for trial in 1 2 3; do
  DOTNET_TieredCompilation=0 dotnet artifacts/bin/Memoa.Benchmarks/release/Memoa.Benchmarks.dll 20000
done
```

In PowerShell, set `$env:DOTNET_TieredCompilation = '0'` and run the same DLL
with `dotnet`. The argument is the sample count per case. The minimum is 1,000.

## Workload and interpretation

Each case starts with 2,000 warm-up requests in a separate pipeline. One producer
creates a fresh ASP.NET Core context for each POST to `/orders`, with a seekable
1,024-byte JSON body and a no-op endpoint. The in-memory sink counts writes.
Background cases have one worker and 256 queue slots.

| Case | What it measures |
| --- | --- |
| Baseline | Context setup and endpoint without Memoa |
| Metadata | Inline capture with request body capture off |
| Inline | Capture including body, awaiting the sink |
| Background | Capture including body, waiting for queue space when necessary |
| Stalled | Background capture with DropWrite while the sink waits on a gate |

Submission throughput and nearest-rank p50 and p99 include context creation and
middleware completion. Drain time runs from the last submission through hosted
service shutdown. Allocation is the process-wide managed allocation delta through
drain divided by submissions. It includes worker allocations and excludes the
preallocated timing array. It does not measure resident memory.

The stalled case releases storage after the last submission. The program fails
if writes plus observed drops differ from submissions or if recovery delivers
outside the 256 queued records plus up to one in-flight write. Throughput here
counts attempted submissions, including dropped records.

This is an in-process microbenchmark. It excludes Kestrel, network I/O, real
storage latency, concurrent clients and non-seekable request buffering. Compare
runs on the same host and inspect variance before drawing conclusions.
