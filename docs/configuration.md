# Capture configuration

[Documentation](README.md) / [Capture and storage](README.md#capture-and-storage)

Start with the fields you need to reproduce a problem. The defaults capture request bodies, most headers,
route values and query strings. To collect only metadata for a single route, use the example below.

[Setup](#registration-methods) · [Capture](#capture-fields) · [Redaction](#redact-json-fields) · [Filters](#route-filters) · [Delivery](#delivery-options)

## Registration methods

### Programmatic configuration

Call `AddCassy` before `Build()`. Register a destination with `WriteTo`, then call `app.UseCassy()` before the endpoints.
For the complete setup, see [Add capture to your app](../README.md#add-capture-to-your-app).

```csharp
using Cassy;
using Cassy.Providers.File;

builder.Services.AddCassy(options =>
{
    options.Filters.PathIncludePatterns = ["/orders"];
    options.Filters.Methods = ["GET"];
    options.Capture.IncludeBody = false;
    options.Capture.IncludeHeaders = false;
    options.Capture.IncludeQueryString = false;
    options.Capture.IncludeRouteValues = false;
    options.CorrelationIdHeader = string.Empty;
}).WriteTo.FileSystem("./captures");
```

### Configuration binding

For the same policy in `appsettings.json`, bind the `Cassy` section instead.
Configuration supplies options. Register the [provider](providers/README.md) separately, even when using configuration.

```csharp
builder.Services.AddCassy(builder.Configuration.GetSection("Cassy"))
    .WriteTo.FileSystem("./captures");
```

When you bind the `Cassy` section, `WriteTo.Configuration` exposes its `Providers` subsection.
To load file settings from `Cassy:Providers:File`, pass that section to the provider explicitly.

```csharp
var cassy = builder.Services.AddCassy(builder.Configuration.GetSection("Cassy"));
cassy.WriteTo.FileSystem(cassy.WriteTo.Configuration!.GetSection("File"));
```

## Example configuration

```json
{
  "Cassy": {
    "CorrelationIdHeader": "",
    "Filters": {
      "PathIncludePatterns": ["/orders"],
      "Methods": ["GET"]
    },
    "Capture": {
      "IncludeBody": false,
      "IncludeHeaders": false,
      "IncludeQueryString": false,
      "IncludeRouteValues": false
    }
  }
}
```

Use `appsettings.Development.json` for local changes. With the default ASP.NET Core configuration providers,
`Cassy__Enabled=false` disables capture and `Cassy__Sampling__Rate=0.1` samples about one in ten matching requests.
These overrides apply when binding configuration.

## Options reference

### General settings

Set these on `CassyOptions` or in the root `Cassy` configuration section.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Enabled` | `bool` | `true` | Enable capture for the application |
| `CorrelationIdHeader` | `string` | `"X-Correlation-Id"` | Header name to extract as correlation ID |

### Capture fields

Configure these under `Cassy:Capture`.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `IncludeHeaders` | `bool` | `true` | Capture request and response headers |
| `HeaderAllowList` | `List<string>` | `[]` | If non-empty, only capture matching headers (glob) |
| `HeaderDenyList` | `List<string>` | [Five excluded headers](#default-exclusions) | Omit matching header names (glob) |
| `QueryParameterDenyList` | `List<string>` | [Default names](#default-exclusions) | Omit all occurrences of matching query parameters |
| `BodyExcludePathPatterns` | `List<string>` | `/replay/run` with or without a trailing slash | Skip both bodies but retain metadata for matching paths |
| `JsonPropertyDenyList` | `List<string>` | `[]` | Replace matching JSON values with `null` at any depth in both directions |
| `IncludeQueryString` | `bool` | `true` | Capture the query string |
| `IncludeBody` | `bool` | `true` | Capture the request body |
| `MaxBodySizeBytes` | `int` | `1048576` (1 MiB) | Truncate recorded requests above this limit |
| `IncludeClientIp` | `bool` | `false` | Capture the remote IP address |
| `IncludeRouteValues` | `bool` | `true` | Capture route values from matched endpoints |
| `IncludeResponse` | `bool` | `false` | Capture status, elapsed time and optional response headers |
| `IncludeResponseBody` | `bool` | `false` | Capture the response body when `IncludeResponse` is enabled |
| `MaxResponseBodySizeBytes` | `int` | `1048576` | Response body byte limit |
| `BinaryContentTypePatterns` | `List<string>` | [Default patterns](#default-exclusions) | Store matching body data as Base64 |

### Default exclusions

Cassy excludes `Authorization`, `Cookie`, `Set-Cookie`, `Proxy-Authorization` and `X-Api-Key` headers by default.
The default query exclusions are `access_token`, `refresh_token`, `id_token`, `token`, `api_key`, `apikey`, `api-key`,
`client_secret`, `password`, `sig` and `signature`. Matching ignores case and applies to all occurrences of a decoded name.

The binary patterns are `application/octet-stream`, `image/*`, `video/*`, `audio/*` and `application/pdf`.
Cassy captures chunked uploads too. Without a declared length, it reads up to
one byte beyond the capture limit to detect truncation. For a truncated upload
with unknown length, `RecordedBody.Length` reports the number of bytes observed,
a lower bound. Otherwise it reports the declared or observed request length
or the total bytes written to the response. Capture limits leave the full payload
available to the application. Binary encoding does not conceal content.

A nonempty method or path include list in configuration replaces the built-in
allow list. Configured exclusions extend the default lists. In code, use
`options.Capture.HeaderDenyList.Add("X-Private-*")` to retain the built-in
exclusions. The correlation ID is captured independently of `IncludeHeaders` and respects the header deny list.
Set `CorrelationIdHeader` to an empty string to disable it.

### Redact JSON fields

Use `JsonPropertyDenyList` to remove selected values from stored copies of
UTF-8 JSON requests and responses. The empty default disables JSON inspection.

```csharp
builder.Services.AddCassy(options =>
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
size limit after filtering, Cassy retains metadata without the body content.
`RecordedBody.Redacted` marks modified or suppressed bodies. Replay rejects
redacted request bodies to avoid sending altered data. A redacted response
does not prevent status comparison.

This option does not filter plain text, form data, JSON embedded inside strings,
or data sent with a different media type. For sensitive routes where the content
type cannot be trusted, exclude the entire body with `BodyExcludePathPatterns`.

### Route filters

Configure these under `Cassy:Filters`. See [glob examples](filtering.md#glob-syntax).

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `PathIncludePatterns` | `List<string>` | `["/**"]` | Path must match an include glob |
| `PathExcludePatterns` | `List<string>` | `["/health*", "/metrics*", "/favicon.ico"]` | Exclude matching paths |
| `Methods` | `List<string>` | `[GET, POST, PUT, PATCH, DELETE]` | Only capture these HTTP methods |

### Delivery options

Configure these under `Cassy:Pipeline`. See [queue and retry behavior](pipeline.md).

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Mode` | `PipelineMode` | `Background` | Queue writes or await them inline |
| `ChannelCapacity` | `int` | `1024` | Bounded capacity of the background channel |
| `FullMode` | `ChannelFullMode` | `DropWrite` | Choose `Wait`, `DropOldest`, `DropWrite` |
| `EnqueueTimeout` | `TimeSpan?` | `null` | Maximum wait on a full queue in `Wait` mode, from zero to 2,147,483,647 ms |
| `WorkerCount` | `int` | `1` | Number of background workers writing to providers |
| `MaxProviderRetries` | `int` | `0` | Additional background attempts per provider (0–10) |
| `ShouldRetry` | delegate | `null` | Optional per-provider exception classifier, configured in code |
| `ShutdownTimeout` | `TimeSpan` | `30s` | Max time to drain the channel on app shutdown |

### Sampling

Configure the rate under `Cassy:Sampling`.

| Property | Type | Default | Description |
|----------|------|---------|-------------|
| `Rate` | `double` | `1.0` | Fraction of matching requests to capture |

Sampling is applied **after** path/method filters, so excluded requests do not consume the
sampling budget. A `Rate` of `0.5` captures approximately half of all requests that pass
the filter.
