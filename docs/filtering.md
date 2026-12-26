# Filter recordings

[Documentation](README.md) / [Capture and storage](README.md#capture-and-storage)

Choose routes and methods before sampling. The following example records roughly one in ten matching `GET` requests.
It skips private routes entirely and omits bodies on payment routes.

```csharp
builder.Services.AddCassy(options =>
{
    options.Filters.PathIncludePatterns = ["/api/orders/**"];
    options.Filters.PathExcludePatterns.Add("/api/orders/private/**");
    options.Filters.Methods = ["GET"];
    options.Capture.HeaderAllowList = ["Accept", "Content-Type"];
    options.Capture.HeaderDenyList.Add("X-Private-*");
    options.Capture.QueryParameterDenyList.Add("invite");
    options.Capture.BodyExcludePathPatterns.Add("/api/orders/payment/**");
    options.Sampling.Rate = 0.1;
});
```

## Evaluation order

1. Check `Enabled`. A disabled middleware passes requests through.
2. Check `PathIncludePatterns`, then `PathExcludePatterns`. An exclusion wins.
3. Check `Methods` case-insensitively. Defaults are GET, POST, PUT, PATCH and DELETE.
4. Sample matching traffic. The example captures about 10% of eligible requests.
5. Apply [field-level options](configuration.md) while building the recording.

Empty method and path include lists in code allow all methods or paths.
To disable capture, set `Enabled` to false. Filtering by response status
belongs in a [custom provider](custom-providers.md).

## Glob syntax

Patterns match the entire value without regard to case. A single `*` matches
zero or more characters other than `/`. A double `**` can cross slashes.
A question mark matches one character.

| Pattern | Matches | Misses |
| --- | --- | --- |
| `/api/**` | `/api/users`, `/api/v2/orders/123` | `/api` |
| `/api/*/items` | `/api/orders/items` | `/api/orders/123/items` |
| `/health*` | `/health`, `/healthz` | `/health/live` |
| `/v?/orders` | `/v2/orders` | `/v10/orders` |

A nonempty header allow list restricts capture to matching names. The deny
list always wins. Query exclusions use exact, case-insensitive decoded names.
Body exclusions apply to both directions and retain metadata.
Use [JSON redaction](configuration.md#redact-json-fields) for individual
properties. Exclude the whole body for sensitive form submissions.

[Configuration](configuration.md) · [Operations](operations.md)
