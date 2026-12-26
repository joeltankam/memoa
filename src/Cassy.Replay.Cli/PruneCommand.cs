using System.CommandLine;
using System.Globalization;
using Cassy.Replay.Cli.Sources;

namespace Cassy.Replay.Cli;

internal static class PruneCommand
{
    private const string TimeFormat = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static Command Create()
    {
        var prune = new Command("prune", "Preview a retention batch. Deletion requires --apply.");
        prune.Add(CreateSource(new SqliteSourceProvider()));
        prune.Add(CreateSource(new PostgreSqlSourceProvider()));
        return prune;
    }

    private static Command CreateSource(ISqlSourceProvider source)
    {
        var before = new Option<string>("--before")
        {
            Required = true,
            Description = "Exclusive UTC cutoff, e.g. 2025-01-01T00:00:00Z."
        };
        var limit = new Option<int>("--limit")
        {
            DefaultValueFactory = _ => 1000,
            Description = "Maximum rows for this batch (1 to 10000)."
        };
        var apply = new Option<bool>("--apply") { Description = "Permanently delete the selected batch." };
        var command = SourceCommand.Create(source, async (parse, token) =>
        {
            if (!DateTimeOffset.TryParseExact(parse.GetValue(before), TimeFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var cutoff) ||
                cutoff > DateTimeOffset.UtcNow)
            {
                throw new UsageException("Supply --before as a past UTC timestamp, e.g. 2025-01-01T00:00:00Z.");
            }

            var batchSize = parse.GetValue(limit);
            if (batchSize is < 1 or > 10_000)
            {
                throw new UsageException("--limit must be between 1 and 10000.");
            }

            var commit = parse.GetValue(apply);
            var store = source.OpenForRetention(parse, commit);
            using var lifetime = store as IDisposable;
            var count = await store.PruneAsync(cutoff, batchSize, commit, token).ConfigureAwait(false);
            var action = commit ? "Deleted" : "Would delete";
            await parse.InvocationConfiguration.Output.WriteLineAsync($"{action} {count} recording(s) before {cutoff:O} (batch limit {batchSize}).")
                .ConfigureAwait(false);
            return 0;
        });

        command.Add(before);
        command.Add(limit);
        command.Add(apply);
        return command;
    }
}
