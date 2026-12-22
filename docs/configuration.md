# Configuration Reference

Memoa is configured through the `MemoaOptions` class, which can be bound from the `"Memoa"` section
in your application configuration.

## Registration Methods

### Programmatic configuration

```csharp
builder.Services.AddMemoa(options =>
{
    options.Enabled = true;
    options.Capture.IncludeBody = true;
    options.Pipeline.Mode = PipelineMode.Background;
});
```

### Configuration binding

```csharp
builder.Services.AddMemoa(builder.Configuration.GetSection("Memoa"));
```

### Mixed approach

```csharp
builder.Services
    .AddMemoa(builder.Configuration.GetSection("Memoa"))
    .WriteTo.AzureBlobStorage("UseDevelopmentStorage=true");
```

## Example configuration

```json
{
  "Memoa": {
    "Enabled": true,
    "CorrelationIdHeader": "X-Correlation-Id",
    "Capture": {
      "IncludeHeaders": true,
      "HeaderAllowList": [],
      "HeaderDenyList": ["Authorization", "Cookie", "Set-Cookie", "Proxy-Authorization", "X-Api-Key"],
      "IncludeQueryString": true,
      "IncludeBody": true,
      "MaxBodySizeBytes": 1048576,
      "IncludeClientIp": false,
      "IncludeRouteValues": true,
      "IncludeResponse": false
    },
    "Filters": {
      "PathIncludePatterns": ["/**"],
      "PathExcludePatterns": ["/health*", "/metrics*", "/favicon.ico"],
      "Methods": ["GET", "POST", "PUT", "PATCH", "DELETE"]
    },
    "Pipeline": {
      "Mode": "Background",
      "ChannelCapacity": 1024,
      "FullMode": "DropWrite",
      "WorkerCount": 1,
      "ShutdownTimeout": "00:00:30"
    },
    "Sampling": {
      "Rate": 1.0
    }
  }
}
```

## Options Reference

### Root Options (`MemoaOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Enabled` | `bool` | `true` | Master switch to enable/disable capture |
| `CorrelationIdHeader` | `string` | `"X-Correlation-Id"` | Header name to extract as correlation ID |

### Capture Options (`MemoaCaptureOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `IncludeHeaders` | `bool` | `true` | Capture request and response headers |
| `HeaderAllowList` | `string[]` | `[]` | If non-empty, only capture matching headers (glob) |
| `HeaderDenyList` | `string[]` | `[Authorization, Cookie, ...]` | Never capture these headers (glob) |
| `QueryParameterDenyList` | `string[]` | [Default names](../src/Memoa.Core/Configuration/MemoaCaptureOptions.cs) | Omit all occurrences of matching query parameters |
| `BodyExcludePathPatterns` | `string[]` | `/replay/run` with or without a trailing slash | Skip both bodies but retain metadata for matching paths |
| `JsonPropertyDenyList` | `string[]` | `[]` | Replace matching JSON values with `null` at any depth in both directions |
| `IncludeQueryString` | `bool` | `true` | Capture the query string |
| `IncludeBody` | `bool` | `true` | Capture the request body |
| `MaxBodySizeBytes` | `int` | `1048576` (1 MB) | Maximum body size; larger bodies are truncated |
| `IncludeClientIp` | `bool` | `false` | Capture the remote IP address |
| `IncludeRouteValues` | `bool` | `true` | Capture route values from matched endpoints |
| `IncludeResponse` | `bool` | `false` | Capture status, elapsed time and optional response headers |
| `IncludeResponseBody` | `bool` | `false` | Capture the response body when `IncludeResponse` is enabled |
| `MaxResponseBodySizeBytes` | `int` | `1048576` | Response body byte limit |
| `BinaryContentTypePatterns` | `string[]` | [Default patterns](../src/Memoa.Core/Configuration/MemoaCaptureOptions.cs) | Store matching body data as Base64 |

Request body capture requires a positive `Content-Length`. Chunked requests
without a declared length still produce metadata. Limits truncate recorded
data. They do not limit the application's HTTP payload. Binary encoding does
not conceal content.

A nonempty method or path include list in configuration replaces the built-in
allow list. Configured exclusions extend the default lists. In code, use
`options.Capture.HeaderDenyList.Add("X-Private-*")` to retain the built-in
exclusions. The correlation ID is captured independently of `IncludeHeaders`.
Set `CorrelationIdHeader` to an empty string to disable it.

### Redact JSON fields

Use `JsonPropertyDenyList` to remove selected values from stored copies of
UTF-8 JSON requests and responses. The empty default disables JSON inspection.

```csharp
builder.Services.AddMemoa(options =>
{
    options.Capture.JsonPropertyDenyList = ["password", "access_token", "paymentCard"];
    options.Capture.IncludeResponse = true;
    options.Capture.IncludeResponseBody = true;
});
```

With this configuration, `{"user":{"password":"secret","id":9}}` is stored as
`{"user":{"password":null,"id":9}}`. The application and client still receive
the original bytes. The filter compares decoded property names without regard
to case, including repeated properties and objects inside arrays. When the
matching value is an object or array the whole value becomes `null`.

The filter runs on declared `/json` and `+json` media types before binary
classification. If a body is truncated, cannot be parsed or would exceed its
size limit after filtering, Memoa retains metadata without the body content.
`RecordedBody.Redacted` marks modified or suppressed bodies. Replay rejects
redacted request bodies to avoid sending altered data. A redacted response
does not prevent status comparison.

This option does not filter plain text, form data, JSON embedded inside strings,
or data sent with a different media type. For sensitive routes where the content
type cannot be trusted, exclude the entire body with `BodyExcludePathPatterns`.

### Filter Options (`MemoaFilterOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `PathIncludePatterns` | `string[]` | `["/**"]` | Glob patterns; request path must match at least one |
| `PathExcludePatterns` | `string[]` | `["/health*", "/metrics*", "/favicon.ico"]` | Glob patterns; matching paths are excluded |
| `Methods` | `string[]` | `[GET, POST, PUT, PATCH, DELETE]` | Only capture these HTTP methods |

### Pipeline Options (`MemoaPipelineOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Mode` | `PipelineMode` | `Background` | `Background` (async, low-latency) or `Inline` (sync) |
| `ChannelCapacity` | `int` | `1024` | Bounded capacity of the background channel |
| `FullMode` | `ChannelFullMode` | `DropWrite` | Behavior when channel is full: `Wait`, `DropOldest`, `DropWrite` |
| `EnqueueTimeout` | `TimeSpan?` | `null` | Maximum wait on a full queue in `Wait` mode, from zero to 2,147,483,647 ms |
| `WorkerCount` | `int` | `1` | Number of background workers writing to sinks |
| `MaxSinkRetries` | `int` | `0` | Additional background attempts per sink (0–10) |
| `ShouldRetry` | delegate | `null` | Optional per-sink exception classifier, configured in code |
| `ShutdownTimeout` | `TimeSpan` | `30s` | Max time to drain the channel on app shutdown |

### Sampling Options (`MemoaSamplingOptions`)

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Rate` | `double` | `1.0` | Fraction of requests to capture: `0.0` = none, `1.0` = all |

Sampling is applied **after** path/method filters, so excluded requests do not consume the
sampling budget. A `Rate` of `0.5` captures approximately half of all requests that pass
the filter.

## Sink Configuration

Register each destination with `WriteTo`. Binding the `Memoa` section alone
does not register a sink. See the [storage guide](sinks/README.md).

## Environment-Specific Configuration

Use standard ASP.NET Core configuration layering:

```
appsettings.json              → base configuration
appsettings.Development.json  → dev overrides
appsettings.Production.json   → production settings
Environment variables         → MEMOA__ENABLED=false
```

Example production override that disables body capture for performance:

```json
{
  "Memoa": {
    "Capture": {
      "IncludeBody": false,
      "IncludeResponse": false
    },
    "Pipeline": {
      "ChannelCapacity": 4096,
      "WorkerCount": 2
    }
  }
}
```
