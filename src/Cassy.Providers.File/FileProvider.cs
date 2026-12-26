using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.Logging;

namespace Cassy.Providers.File;

/// <summary>
/// Writes captured HTTP requests to the local file system as JSON files.
/// </summary>
public sealed class FileProvider : IRequestWriter, IRequestReader
{
    private readonly FileProviderOptions _options;
    private readonly ILogger<FileProvider> _logger;

    // Concurrent replacements of the same destination can fail with access denied on Windows.
    // Bound the lock count and keep serialization and temporary file I/O outside the gate.
    private static readonly SemaphoreSlim[] PublishGates = Enumerable.Range(0, 64)
        .Select(static _ => new SemaphoreSlim(1, 1)).ToArray();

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

    public FileProvider(FileProviderOptions options, ILogger<FileProvider> logger)
    {
        _options = options;
        _logger = logger;
    }

    public async ValueTask WriteAsync(RecordedRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var relativePath = FormatFileName(request);
        var root = Path.GetFullPath(_options.OutputDirectory);
        var fullPath = Path.GetFullPath(relativePath, root);
        var local = Path.GetRelativePath(root, fullPath);
        if (Path.IsPathRooted(relativePath) || Path.IsPathRooted(local) ||
            local is "." or ".." || local.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("FileNameFormat must resolve inside the capture directory.");
        }

        var directory = Path.GetDirectoryName(fullPath)!;
        Directory.CreateDirectory(directory);
        var jsonOptions = _options.IndentJson ? WriteOptions : CompactWriteOptions;

        // Publish only closed files. A cancelled retry must not truncate an
        // earlier recording, and readers must never discover a partial JSON file.
        var temporary = Path.Combine(directory, $".cassy-{Guid.NewGuid():N}.tmp");
        var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
            bufferSize: 16384, FileOptions.Asynchronous);
        try
        {
            await using (stream.ConfigureAwait(false))
            {
                await JsonSerializer.SerializeAsync(stream, request, jsonOptions, cancellationToken).ConfigureAwait(false);
            }

            var hash = StringComparer.OrdinalIgnoreCase.GetHashCode(fullPath);
            var gate = PublishGates[(uint)hash % PublishGates.Length];
            await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                System.IO.File.Move(temporary, fullPath, overwrite: true);
            }
            finally
            {
                gate.Release();
            }
        }
        catch
        {
            try
            {
                System.IO.File.Delete(temporary);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                _logger.LogWarning(cleanupError, "Could not remove temporary recording {TemporaryPath}", temporary);
            }
            throw;
        }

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

        var files = Directory.EnumerateFiles(rootDir, "*.json", new EnumerationOptions
        {
            RecurseSubdirectories = true,
            AttributesToSkip = FileAttributes.ReparsePoint,
            IgnoreInaccessible = false
        });

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();

            RecordedRequest? request;
            try
            {
                var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete,
                    bufferSize: 16384, FileOptions.Asynchronous | FileOptions.SequentialScan);
                await using (stream.ConfigureAwait(false))
                {
                    request = await JsonSerializer.DeserializeAsync<RecordedRequest>(
                        stream, ReadOptions, cancellationToken).ConfigureAwait(false);
                }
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
