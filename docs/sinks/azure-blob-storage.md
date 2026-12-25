# Azure Blob Storage

[Documentation](../README.md) / [Compare sinks](README.md)

Reference `Memoa.Sinks.AzureBlobStorage`. For a local test, start
[Azurite](../../CONTRIBUTING.md#run-integration-tests) and use the development connection string.

```csharp
using Memoa;
using Memoa.Sinks.AzureBlobStorage;

builder.Services.AddMemoa().WriteTo.AzureBlobStorage("UseDevelopmentStorage=true",
    options => options.ContainerName = "memoa-sample");
```

```bash
memoa-replay preview azure -c 'UseDevelopmentStorage=true' --container memoa-sample --take 10
```

For a hosted service, register a `BlobServiceClient` with your chosen identity
and call `.WriteTo.AzureBlobStorage(options => { ... })`. Keep storage credentials
out of source control and logs.

- `ContainerName` defaults to `memoa-requests`. Set `CreateContainerIfNotExists`
  to false for an existing container. Readers never create containers.
- `BlobNameFormat` defaults to `{year}/{month}/{day}/{hour}/{id}.json`.
- `BlobPrefix` restricts listing and prefixes new blob names. Include a trailing
  slash to distinguish adjacent groups. Pass the same prefix with `--prefix`.

Queries filter decoded recordings by capture time across all matching dates.
Allow for listing and download costs on large containers.

[Azure sample](../../samples/Memoa.Sample.Api/Program.cs)
