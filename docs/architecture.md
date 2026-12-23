# Architecture

Memoa separates request capture, persistence and playback. Applications can
use the middleware without loading a replay host or any unrelated storage SDK.

```mermaid
flowchart TD
    App[ASP.NET Core] --> Middleware[Memoa.Core]
    Middleware --> Filter[Path, method and sampling]
    Filter --> Recording[RecordedRequest]
    Recording --> Inline[Inline writes]
    Recording --> Queue[Bounded channel]
    Queue --> Workers[Background workers]
    Workers --> Sinks[IRequestSink]
    Inline --> Sinks
    Sinks --> Logs[Serilog]
    Sinks --> Store[Files, SQL, Redis, S3 or Azure]
    Store --> Source[IRequestSource]
    Source --> Engine[Memoa.Replay.Core]
    CLI[CLI] --> Engine
    API[REST API] --> Engine
    Engine --> Test[Isolated HTTP target]
```

## Capture path

The [middleware](../src/Memoa.Core/Middleware/MemoaMiddleware.cs) checks enabled
state, route, method and sampling before reading bodies. A request with positive
`Content-Length` can be buffered, truncated and rewound for the next component.
[BodyCapture](../src/Memoa.Core/Internal/BodyCapture.cs) applies size limits,
JSON redaction and binary encoding to both request and response data.
[CaptureMetadata](../src/Memoa.Core/Internal/CaptureMetadata.cs) filters headers
and query parameters. The middleware wraps the response stream only when needed
and restores the original stream even if downstream code throws. Memoa submits
a recording only after downstream code returns successfully.

## Delivery boundary

The application registers singleton sinks. The [pipeline](pipeline.md) either
awaits them inline or hands recordings to a bounded in-memory queue. Workers
call each destination independently. There is no transaction spanning sinks,
persistent queue or automatic crash recovery. The [benchmark](benchmarks.md)
measures capture overhead and saturation with a stalled destination.

## Replay path

The [CLI](replay-cli.md) constructs one provider for a selected command.
The [API](replay-api.md) resolves a source through dependency injection and
tracks jobs in memory. Both pass a filtered async sequence to
[RequestReplayer](../src/Memoa.Replay.Core/RequestReplayer.cs). It collects the
selection, optionally deduplicates IDs, sorts by capture time, then dispatches
sequentially with relative timing or through a bounded number of workers.

The recorded host is ignored. The target origin comes from CLI arguments or
server configuration. Both hosts turn off automatic redirects and cookie storage.
Library callers supplying their own `HttpClient` control its transport settings.

[Extend the pipeline](custom-sinks.md) · [Storage comparison](sinks/README.md) · [Operations](operations.md)
