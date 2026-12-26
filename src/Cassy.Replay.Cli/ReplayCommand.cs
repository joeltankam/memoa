using System.CommandLine;
using Microsoft.Extensions.Logging.Abstractions;

namespace Cassy.Replay.Cli;

internal static class ReplayCommand
{
    public static Command Create(IReplaySourceProvider provider, bool send)
    {
        var selection = new SelectionOptions(send);
        var destination = send ? new DestinationOptions() : null;
        var command = SourceCommand.Create(provider, (parse, token) =>
        {
            var options = destination?.Parse(parse) ?? new ReplayOptions { DryRun = true };
            var query = selection.Parse(parse, options);
            return ExecuteAsync(provider, parse, query, options, token);
        });

        selection.AddTo(command);
        destination?.AddTo(command);
        return command;
    }

    private static async Task<int> ExecuteAsync(
        IReplaySourceProvider provider, ParseResult parse, RequestQuery query, ReplayOptions options, CancellationToken token)
    {
        var reader = provider.CreateReader(parse);
        using var lifetime = reader as IDisposable;
        using var client = new HttpClient(ReplayHttp.CreateHandler());
        if (options.TargetBaseUrl is not null)
        {
            client.BaseAddress = new Uri(options.TargetBaseUrl);
        }

        var console = parse.InvocationConfiguration;
        using var replayer = new RequestReplayer(client, options, NullLogger<RequestReplayer>.Instance);
        var result = await replayer.ReplayAsync(reader.ReadAsync(query, token), outcome => PrintOutcome(console, outcome), token)
            .ConfigureAwait(false);

        var heading = options.DryRun ? "Preview" : "Replay";
        await console.Output.WriteLineAsync($"{heading} complete: {result.Total} total, {result.Succeeded} succeeded, {result.Failed} failed")
            .ConfigureAwait(false);
        return result.Failed == 0 ? 0 : 1;
    }

    private static void PrintOutcome(InvocationConfiguration console, ReplayOutcome outcome)
    {
        var request = outcome.Request;
        if (!outcome.Success)
        {
            console.Error.WriteLine($"[FAIL] {request.Method} {request.Path} ({request.Id}): {outcome.Error}");
        }
        else if (outcome.StatusCode is int status)
        {
            console.Output.WriteLine($"[HTTP {status}] {request.Method} {request.Path} ({request.Id})");
        }
        else
        {
            console.Output.WriteLine($"[PREVIEW] {request.Method} {request.Path}");
        }
    }
}
