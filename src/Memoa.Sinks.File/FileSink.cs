using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Memoa.Sinks.File;

/// <summary>
/// Writes captured HTTP requests to the local file system as JSON files.
/// </summary>
public sealed class FileSink : IRequestSink, IRequestSource
{
    private readonly FileSinkOptions _options;
    private readonly ILogger<FileSink> _logger;

    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions CompactWriteOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    public FileSink(FileSinkOptions options, ILogger<FileSink> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        var relativePath = FormatFileName(request);
        var fullPath = Path.Combine(_options.OutputDirectory, relativePath);

        var directory = Path.GetDirectoryName(fullPath);
        if (directory is not null && !Directory.Exists(directory))
        {
            Directory.CreateDirectory(directory);
        }

        var jsonOptions = _options.IndentJson ? WriteOptions : CompactWriteOptions;
        var json = JsonSerializer.SerializeToUtf8Bytes(request, jsonOptions);

        await System.IO.File.WriteAllBytesAsync(fullPath, json, cancellationToken).ConfigureAwait(false);

        _logger.LogDebug("Wrote captured request {RequestId} to {FilePath}", request.Id, fullPath);
    }

    public IAsyncEnumerable<RecordedRequest> ReadAsync(RequestQuery query, CancellationToken cancellationToken) =>
        query.ApplyAsync(ReadRecordsAsync(cancellationToken), cancellationToken);

    private async IAsyncEnumerable<RecordedRequest> ReadRecordsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var rootDir = _options.OutputDirectory;
        if (!Directory.Exists(rootDir))
        {
            yield break;
        }

        var files = Directory.EnumerateFiles(rootDir, "*.json", SearchOption.AllDirectories);

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            RecordedRequest? request;
            try
            {
                var bytes = await System.IO.File.ReadAllBytesAsync(file, cancellationToken).ConfigureAwait(false);
                request = JsonSerializer.Deserialize<RecordedRequest>(bytes, ReadOptions);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogWarning(ex, "Failed to deserialize file {FilePath}, skipping", file);
                continue;
            }

            if (request is null)
            {
                continue;
            }

            yield return request;
        }
    }

    private string FormatFileName(RecordedRequest request)
    {
        var ts = request.CapturedAtUtc;
        return _options.FileNameFormat
            .Replace("{year}", ts.Year.ToString("D4"), StringComparison.OrdinalIgnoreCase)
            .Replace("{month}", ts.Month.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{day}", ts.Day.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{hour}", ts.Hour.ToString("D2"), StringComparison.OrdinalIgnoreCase)
            .Replace("{id}", request.Id.ToString(), StringComparison.OrdinalIgnoreCase)
            .Replace("{method}", request.Method, StringComparison.OrdinalIgnoreCase);
    }
}
