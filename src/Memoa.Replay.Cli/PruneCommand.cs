using System.CommandLine;
using System.Globalization;
using Memoa.Replay.Cli.Sources;

namespace Memoa.Replay.Cli;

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
        var command = new Command(source.Name, source.Description);
        foreach (var option in source.GetOptions()) command.Add(option);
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
        command.Add(before);
        command.Add(limit);
        command.Add(apply);

        command.SetAction(async (ParseResult parse, CancellationToken token) =>
        {
            if (!DateTimeOffset.TryParseExact(parse.GetValue(before), TimeFormat,
                CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var cutoff) ||
                cutoff > DateTimeOffset.UtcNow)
            {
                await Console.Error.WriteLineAsync("Supply --before as a past UTC timestamp, e.g. 2025-01-01T00:00:00Z.").ConfigureAwait(false);
                return 1;
            }

            var batchSize = parse.GetValue(limit);
            if (batchSize is < 1 or > 10_000)
            {
                await Console.Error.WriteLineAsync("--limit must be between 1 and 10000.").ConfigureAwait(false);
                return 1;
            }

            var commit = parse.GetValue(apply);
            try
            {
                var store = source.OpenForRetention(parse, commit);
                using var lifetime = store as IDisposable;
                var count = await store.PruneAsync(cutoff, batchSize, commit, token).ConfigureAwait(false);
                var action = commit ? "Deleted" : "Would delete";
                Console.WriteLine($"{action} {count} recording(s) before {cutoff:O} (batch limit {batchSize}).");
                return 0;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return 130;
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"Retention failed ({ex.GetType().Name}). Check the existing database and permissions.").ConfigureAwait(false);
                return 1;
            }
        });
        return command;
    }
}
