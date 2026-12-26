# Capture and preview your first request

[Documentation](README.md) / [Samples](samples.md)

Run the [file sample](../samples/Cassy.Sample.Local/Program.cs), inspect a recording, then check whether it can be replayed.
You need Git, the .NET 10 SDK and two terminals. No cloud account, database or replay target is required.

## Run without a storage service

If you already have the repository, open its root directory. Otherwise, clone it first.

```bash
git clone https://github.com/joeltankam/Cassy.git
cd Cassy
```

**Terminal 1** — start the sample. Leave it running until you have sent the requests below.

```bash
dotnet run --project samples/Cassy.Sample.Local -- --urls http://127.0.0.1:5080
```

**Terminal 2** — from the same repository root, send two requests.

```bash
curl http://127.0.0.1:5080/health
curl http://127.0.0.1:5080/hello
```

Both should return HTTP 200. Only `GET /hello` matches the sample's filter.
The sample writes inline, so you can inspect the recording as soon as the middleware finishes.

## Inspect the recording

Open the new JSON file under `samples/Cassy.Sample.Local/captures`. The default [file layout](providers/file.md)
groups recordings by UTC year, month, day and hour. Check these fields.

| Field | What to look for |
| --- | --- |
| `id` | The unique ID also appears in the file name. |
| `capturedAtUtc` | The capture time distinguishes this request from earlier runs. |
| `method` and `path` | `GET` and `/hello`. There should be no recording for `/health`. |
| `body`, `headers` and `queryString` | The sample omits their contents. |

## Preview the request

```bash
dotnet run -f net10.0 --project src/Cassy.Replay.Cli -- preview file -d samples/Cassy.Sample.Local/captures --take 1
```

```text
[PREVIEW] GET /hello
Preview complete: 1 total, 1 succeeded, 0 failed
```

`--take 1` selects the first match in source order. It may select an older file if you ran the sample before.
Preview validates the recording without sending an HTTP request. Stop the sample with `Ctrl+C`.
Files remain on disk for later inspection. If nothing matched, see [No recordings](troubleshooting.md#no-recordings).

## Add Cassy to an application

Reference `Cassy.Core` and one [provider](providers/README.md). To try the current source with a sibling ASP.NET Core project,
run these commands in the application directory, adjusting the checkout path as needed.

```bash
dotnet add reference ../cassy/src/Cassy.Core/Cassy.Core.csproj
dotnet add reference ../cassy/src/Cassy.Providers.File/Cassy.Providers.File.csproj
```

Use the [minimal application](../README.md#add-capture-to-your-app) as `Program.cs`.
Register services before `Build()` and place `UseCassy()` before the endpoints you want to record.
Place it after routing when you need route values.

The application example enables response metadata for [status comparison](replay-cli.md#compare-deployments).
The local sample uses request metadata only. The application example also uses the default
[background pipeline](pipeline.md), so a recording can appear after the HTTP response.

## Next steps

- [Restrict capture to selected routes](filtering.md) and [review sensitive fields](configuration.md).
- [Choose storage](providers/README.md) and [plan retention](operations.md#set-a-retention-policy).
- [Run a replay](replay-cli.md) or [host a private replay API](replay-api.md).
