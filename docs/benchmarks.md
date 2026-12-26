# Capture benchmark

[Documentation](README.md) / [Development](README.md#development)

Run from the repository root with .NET 10. Use a Release build outside the debugger.
For comparable results, disable tiered compilation for the benchmark process.

```bash
dotnet build benchmarks/Cassy.Benchmarks -c Release
for trial in 1 2 3; do
  DOTNET_TieredCompilation=0 dotnet artifacts/bin/Cassy.Benchmarks/release/Cassy.Benchmarks.dll 20000
done
```

In PowerShell, set `$env:DOTNET_TieredCompilation = '0'` and run the same DLL
with `dotnet`. The argument is the sample count per case. The minimum is 1,000.

## Workload and interpretation

Each case starts with 2,000 warm-up requests in a separate pipeline. One producer
creates a fresh ASP.NET Core context for each POST to `/orders`, with a seekable
1,024-byte JSON body and a no-op endpoint. The in-memory provider counts writes.
Background cases have one worker and 256 queue slots.

| Case | What it measures |
| --- | --- |
| Baseline | Context setup and endpoint without Cassy |
| Metadata | Inline capture with request body capture off |
| Inline | Capture including body, awaiting the provider |
| Background | Capture including body, waiting for queue space when necessary |
| Stalled | Background capture with DropWrite while the provider waits on a gate |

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

## Body capture results

Three fresh processes per revision on an AMD Ryzen 7 5800X (16 logical CPUs),
Docker Desktop, Ubuntu 24.04.5 x64, .NET 10.0.16, 20,000 submissions per case.
Each cell is the median of three trials. The baseline revision is `f7e2214`.
The optimized revision is the commit introducing this table. It sizes the read
buffer to the known body length and capture limit and decodes directly from it.

| Scenario | Submissions/s | p50 µs | p99 µs | Allocated bytes/submission |
| --- | ---: | ---: | ---: | ---: |
| No middleware, optimized run | 816,787 | 0.58 | 8.51 | 1,392 |
| Metadata only, optimized run | 161,718 | 5.70 | 11.56 | 3,256 |
| Inline before | 82,664 | 10.53 | 36.19 | 90,129 |
| Inline after | 110,965 | 8.24 | 19.63 | 7,104 |
| Background before | 67,484 | 11.62 | 39.56 | 90,226 |
| Background after | 104,694 | 8.50 | 24.76 | 7,199 |
| Stalled before | 69,234 | 11.57 | 34.16 | 90,129 |
| Stalled after | 113,579 | 8.25 | 18.97 | 7,104 |

Inline allocation fell by 92.1% for this payload. The old path allocated an
81,920-byte scratch buffer even for short requests and copied the captured
bytes twice. Inline p99 varied from 29.38 to 43.52 µs before and 18.58 to
31.69 µs after. Timing is sensitive to host load.

Healthy providers delivered all 20,000 captures per trial. Each stalled run
delivered 257 after release and counted 19,743 drops. The optimized stalled
case drained in 0.24–0.46 ms. This illustrates the configured loss policy
under complete blockage. It does not predict outage loss at a particular
production arrival rate.

## Delivery refactor results

A second comparison used the same request size and workload on .NET 10.0.16, Linux x64 and 16 logical CPUs.
Each value below is the median managed allocation in bytes per submission across three separate runs of 20,000 submissions per case.

| Scenario | [Before](https://github.com/joeltankam/Cassy/commit/8abe56b) | [After](https://github.com/joeltankam/Cassy/commit/d1cae07) |
| --- | ---: | ---: |
| No middleware | 1,392 | 1,392 |
| Metadata only | 2,736 | 2,624 |
| Inline | 6,448 | 6,336 |
| Background | 6,543 | 6,431 |
| Stalled | 6,448 | 6,407 |

Inline capture allocated 112 fewer bytes per submission. Each healthy provider delivered all 20,000 recordings.
Each stalled run delivered 257 and reported 19,743 drops. The configured queue held 256 records, with one more in flight.
Use these results to compare the two revisions under this workload. Production sizing requires measurements with your provider and concurrency.
