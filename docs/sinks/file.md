# File storage

Reference `Memoa.Sinks.File`. Use a private directory outside the web root.

```csharp
using Memoa;
using Memoa.Sinks.File;

builder.Services.AddMemoa().WriteTo.FileSystem("./captures", options =>
{
    options.IndentJson = false;
});
```

```bash
memoa-replay preview file --directory ./captures --take 10
```

The default `OutputDirectory` is `./memoa-requests`. `IndentJson` defaults to
true. The default `FileNameFormat` is `{year}/{month}/{day}/{hour}/{id}.json`.
Keep the ID for uniqueness and the `.json` extension for discovery. The
`{method}` token is also available.

The writer creates missing directories. The reader walks JSON files recursively
in filesystem order. Unreadable records are skipped with a warning. A missing
directory yields no records through the library. Use a separate directory per
application and rotate completed partitions outside Memoa.

[Compare sinks](README.md) · [Local sample](../../samples/Memoa.Sample.Local/Program.cs)
