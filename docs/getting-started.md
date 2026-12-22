# First capture

Use the .NET 10 SDK to build this checkout. Applications can reference the
libraries from .NET 8 or .NET 10.

## Run without a storage service

Start the local sample from the repository root.

```bash
dotnet run --project samples/Memoa.Sample.Local -- --urls http://127.0.0.1:5080
```

In another terminal at the same root, send one request and inspect the recording.

```bash
curl http://127.0.0.1:5080/hello
dotnet run -f net10.0 --project src/Memoa.Replay.Cli -- preview file -d samples/Memoa.Sample.Local/captures --take 1
```

Look for `[PREVIEW] GET /hello`. The sample writes a JSON file under
`samples/Memoa.Sample.Local/captures` before returning. It only records
`GET /hello`. A health check will not generate a recording.

## Add Memoa to an application

Reference `Memoa.Core` and one [sink](sinks/README.md). For example, from a
sibling web project next to a `Memoa` checkout, add the source references.

```bash
dotnet add reference ../Memoa/src/Memoa.Core/Memoa.Core.csproj
dotnet add reference ../Memoa/src/Memoa.Sinks.File/Memoa.Sinks.File.csproj
```

Copy the [minimal application](../README.md#add-capture-to-your-app) into
`Program.cs`. Register services before building the app. Place `UseMemoa()`
before your endpoints, after routing when you need route values. The default
background pipeline can finish writing after the HTTP response.

## Next steps

- [Choose routes and methods](filtering.md) and [review sensitive fields](configuration.md).
- [Tune the background queue](pipeline.md) and [configure retention](operations.md).
- [Preview more recordings](replay-cli.md) or [host a replay API](replay-api.md).
