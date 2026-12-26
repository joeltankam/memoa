using System.CommandLine;

namespace Cassy.Replay.Cli;

/// <summary>One instance per source subcommand owns its options and any client it opens.</summary>
internal interface IReplaySourceProvider
{
    string Name { get; }
    string Description { get; }
    IEnumerable<Option> GetOptions();
    IRequestReader CreateReader(ParseResult parseResult);
}
