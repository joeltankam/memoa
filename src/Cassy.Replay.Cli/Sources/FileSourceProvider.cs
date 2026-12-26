using System.CommandLine;
using Cassy.Providers.File;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cassy.Replay.Cli.Sources;

internal sealed class FileSourceProvider : IReplaySourceProvider
{
    private readonly Option<string> _directory = new("--directory", "-d") { Required = true, Description = "Existing directory containing recordings." };

    public string Name => "file";
    public string Description => "Local file system";

    public IEnumerable<Option> GetOptions() => [_directory];

    public IRequestReader CreateReader(ParseResult parseResult)
    {
        var directory = parseResult.GetRequiredValue(_directory);

        if (!Directory.Exists(directory))
        {
            throw new UsageException("Capture directory does not exist.");
        }

        var options = new FileProviderOptions { OutputDirectory = directory };
        return new FileProvider(options, NullLogger<FileProvider>.Instance);
    }
}
