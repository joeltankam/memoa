# Architecture

[Documentation](README.md) / [Development](README.md#development)

Cassy separates request capture, persistence and playback. Applications can
use the middleware without loading a replay host or any unrelated storage SDK.

```mermaid
flowchart TD
    App[ASP.NET Core] --> Middleware[Cassy.Core]
    Middleware --> Filter[Path, method and sampling]
    Filter --> Recording[RecordedRequest]
    Recording --> Inline[Inline writes]
    Recording --> Queue[Bounded channel]
    Queue --> Workers[Background workers]
    Workers --> Providers[IRequestWriter]
    Inline --> Providers
    Providers --> Logs[Serilog]
    Providers --> Store[Files, SQL, Redis, S3 or Azure]
    Store --> Reader[IRequestReader]
    Reader --> Engine[Cassy.Replay.Core]
    CLI[CLI] --> Engine
    API[REST API] --> Engine
    Engine --> Test[Isolated HTTP target]
```

## Capture path

The [middleware](../src/Cassy.Core/Middleware/CassyMiddleware.cs) checks enabled
state, route, method and sampling before reading bodies. Cassy buffers a bounded prefix
even for chunked uploads and restores the stream position before invoking the next component.
[BodyCapture](../src/Cassy.Core/Internal/BodyCapture.cs) applies size limits,
JSON redaction and binary encoding to both request and response data.
[CaptureMetadata](../src/Cassy.Core/Internal/CaptureMetadata.cs) filters headers
and query parameters. The middleware wraps the response stream only when needed
and restores the original stream even if downstream code throws. Cassy submits
a recording only after downstream code returns successfully.

## Delivery boundary

The application registers singleton providers. The [pipeline](pipeline.md) either
awaits them inline or hands recordings to a bounded in-memory queue. Both modes use
[RequestDispatcher](../src/Cassy.Core/Internal/RequestDispatcher.cs) to deliver each recording
and track each provider independently. There is no transaction spanning providers,
persistent queue or automatic crash recovery. The [benchmark](benchmarks.md)
measures capture overhead and saturation with a stalled destination.

## Replay path

The [CLI](replay-cli.md) binds the selected source's options before opening it.
[ReplayCommand](../src/Cassy.Replay.Cli/ReplayCommand.cs) handles both preview
and live replay. Only live replay accepts destination and authentication options.
The [API](replay-api.md) resolves an `IRequestReader` through dependency injection and
tracks jobs in memory. Both pass a filtered async sequence to
[RequestReplayer](../src/Cassy.Replay.Core/RequestReplayer.cs). It collects the
selection, optionally deduplicates IDs, sorts by capture time, then dispatches
sequentially with relative timing or through a bounded number of workers.

[ReplayRequestBuilder](../src/Cassy.Replay.Core/ReplayRequestBuilder.cs) validates
each recording and rebuilds its headers and body. It ignores the recorded host.
The target origin comes from CLI arguments or server configuration. Both hosts
use [ReplayHttp](../src/Shared/ReplayHttp.cs) to validate the origin and disable
automatic redirects and cookie storage.
Library callers supplying their own `HttpClient` control its transport settings.

[Extend the pipeline](custom-providers.md) · [Storage comparison](providers/README.md) · [Operations](operations.md)

## Design history

Record significant changes in [architecture decision records](adr/0001-record-architecture-decisions.md).
