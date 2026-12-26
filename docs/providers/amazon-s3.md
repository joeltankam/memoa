# Amazon S3

[Documentation](../README.md) / [Compare providers](README.md)

Reference `Cassy.Providers.AmazonS3`. Configure AWS credentials independently
of the capture settings. Register `IAmazonS3` before calling `AmazonS3` to share a
client. Otherwise each registration creates a client for its own endpoint.

```csharp
using Cassy;
using Cassy.Providers.AmazonS3;

builder.Services.AddCassy().WriteTo.AmazonS3(options =>
{
    options.BucketName = "example-private-captures";
    options.Region = "us-east-1";
    options.CreateBucketIfNotExists = false;
});
```

```bash
cassy-replay preview s3 --bucket example-private-captures --region us-east-1 --take 10
```

- `BucketName` defaults to `cassy-requests`. Automatic bucket creation is enabled
  on write by default. Disable it for pre-provisioned storage.
- `KeyFormat` defaults to `{year}/{month}/{day}/{hour}/{id}.json`. Set `KeyPrefix`
  to group records. End a prefix with `/` to distinguish adjacent groups.
- For compatible endpoints, set `ServiceUrl` and `ForcePathStyle`. The CLI
  uses path-style addressing when `--service-url` is supplied.

Reads list keys under the configured prefix and filter by capture time after
decoding, including ranges spanning multiple days. Listing and downloading
large buckets can be costly. Restrict access to the intended recordings.

[Replay options](../replay-cli.md)
