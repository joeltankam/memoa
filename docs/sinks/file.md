# File storage

[Documentation](../README.md) / [Compare sinks](README.md)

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

The writer creates missing directories, streams each recording to a temporary
file in the destination directory and renames it after closing. A failed
replacement leaves the previous recording intact. A process crash can leave
a `.memoa-*.tmp` file. Readers ignore these files. Rename behavior depends
on the filesystem and does not guarantee durability after power loss.

Use a relative format inside a trusted directory. Keep the tree free of
symbolic links and junctions. Readers skip reparse points and walk JSON
files recursively in filesystem order. Unreadable records are skipped with a warning. A missing
directory yields no records through the library. Use a separate directory per
application and rotate completed partitions outside Memoa.

[Local sample](../../samples/Memoa.Sample.Local/Program.cs)
