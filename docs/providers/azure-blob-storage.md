# Azure Blob Storage

[Documentation](../README.md) / [Compare providers](README.md)

Reference `Cassy.Providers.AzureBlobStorage`. For a local test, start
[Azurite](../../CONTRIBUTING.md#run-integration-tests) and use the development connection string.

```csharp
using Cassy;
using Cassy.Providers.AzureBlobStorage;

builder.Services.AddCassy().WriteTo.AzureBlobStorage("UseDevelopmentStorage=true",
    options => options.ContainerName = "cassy-sample");
```

```bash
cassy-replay preview azure -c 'UseDevelopmentStorage=true' --container cassy-sample --take 10
```

For a hosted service, register a `BlobServiceClient` with your chosen identity
and call `.WriteTo.AzureBlobStorage(options => { ... })`. Keep storage credentials
out of source control and logs.

- `ContainerName` defaults to `cassy-requests`. Set `CreateContainerIfNotExists`
  to false for an existing container. Readers never create containers.
- `BlobNameFormat` defaults to `{year}/{month}/{day}/{hour}/{id}.json`.
- `BlobPrefix` restricts listing and prefixes new blob names. Include a trailing
  slash to distinguish adjacent groups. Pass the same prefix with `--prefix`.

Queries filter decoded recordings by capture time across all matching dates.
Allow for listing and download costs on large containers.

[Azure sample](../../samples/Cassy.Sample.Api/Program.cs)
