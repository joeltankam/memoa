# Sample applications

[Documentation](README.md) / [First capture](getting-started.md)

Run commands from the repository root with the .NET 10 SDK. Use synthetic
traffic. Each example below assumes you stop the previous app or use another port.

| Try | Local port | Prerequisite |
| --- | --- | --- |
| [File capture](#local-capture) | 5080 | Writable sample directory |
| [Replay API](#replay-api) | 5081 | `ReplayKey` environment variable |
| [Blob storage](#azure-blob-storage) | 5082 | Azurite |
| [Serilog](#serilog) | 5083 | Console access |

## Local capture

Follow the [first capture guide](getting-started.md) for a file-based preview.
The [local sample](../samples/Cassy.Sample.Local/Program.cs) also powers the
[Kubernetes and monitoring demo](../deploy/demo/README.md).

## Replay API

The [replay sample](../samples/Cassy.Sample.Replay/Program.cs) requires a
`ReplayKey` environment variable. Supply a private value through your shell
or secret provider. Trust the local ASP.NET Core development certificate with `dotnet dev-certs https --trust`. Leave `ReplayTarget` unset for preview-only operation.

```bash
dotnet run --project samples/Cassy.Sample.Replay
```

Send a request from another terminal, then use the [API examples](replay-api.md)
to list recordings and preview the job.

```bash
curl -X POST https://localhost:5081/api/test
```

The sample stores files in `samples/Cassy.Sample.Replay/captured-requests`.
Only `/api/**` is captured. Wait for the background write before listing.

## Azure Blob Storage

Start [Azurite](../CONTRIBUTING.md#run-integration-tests) before running the
[Azure sample](../samples/Cassy.Sample.Api/Program.cs). It enables both request
and response bodies. Use only disposable test data.

```bash
dotnet run --project samples/Cassy.Sample.Api -- --urls http://127.0.0.1:5082
```

```bash
curl http://127.0.0.1:5082/api/hello
dotnet run -f net10.0 --project src/Cassy.Replay.Cli -- preview azure -c 'UseDevelopmentStorage=true' --container cassy-sample --take 1
```

## Serilog

The [Serilog sample](../samples/Cassy.Sample.Serilog/Program.cs) sends captured
events to a console logger. Visit `http://127.0.0.1:5083/` and look for the
method, path and status in the terminal.

```bash
dotnet run --project samples/Cassy.Sample.Serilog -- --urls http://127.0.0.1:5083
```
