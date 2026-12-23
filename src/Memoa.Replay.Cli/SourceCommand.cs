using System.CommandLine;

namespace Memoa.Replay.Cli;

/// <summary>Only messages authored by the CLI are safe to display verbatim.</summary>
internal sealed class UsageException(string message) : Exception(message);

internal static class SourceCommand
{
    public static Command Create(IReplaySourceProvider provider, Func<ParseResult, CancellationToken, Task<int>> execute)
    {
        var command = new Command(provider.Name, provider.Description);
        foreach (var option in provider.GetOptions())
        {
            command.Add(option);
        }

        command.SetAction(async (ParseResult parse, CancellationToken token) =>
        {
            var error = parse.InvocationConfiguration.Error;
            try
            {
                using var lifetime = provider as IDisposable;
                return await execute(parse, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return 130;
            }
            catch (UsageException ex)
            {
                await error.WriteLineAsync($"Error: {ex.Message}")
                    .ConfigureAwait(false);
                return 1;
            }
            catch (Exception ex)
            {
                // Storage SDKs can include connection strings in exception messages.
                await error.WriteLineAsync($"Source error ({ex.GetType().Name}). Check the connection and permissions.")
                    .ConfigureAwait(false);
                return 1;
            }
        });
        return command;
    }
}
