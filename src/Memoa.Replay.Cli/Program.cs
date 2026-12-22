using System.CommandLine;
using Memoa.Replay.Cli.Sources;
using Microsoft.Extensions.Logging.Abstractions;

namespace Memoa.Replay.Cli;

public static class Program
{
    public static Task<int> Main(string[] args)
    {
        var root = new RootCommand("Inspect, replay and manage HTTP requests recorded by Memoa.");
        var preview = new Command("preview", "List matching recordings without sending requests.");
        var run = new Command("run", "Send matching recordings to a test origin.");
        var sources = new Command("sources", "Show available storage backends.");
        sources.SetAction(_ =>
        {
            foreach (var provider in Providers()) Console.WriteLine($"{provider.Name,-12} {provider.Description}");
        });
        foreach (var provider in Providers()) preview.Add(CreateCommand(provider, send: false));
        foreach (var provider in Providers()) run.Add(CreateCommand(provider, send: true));
        root.Add(preview);
        root.Add(run);
        root.Add(sources);
        root.Add(PruneCommand.Create());
        return root.Parse(args.Length == 0 ? new[] { "--help" } : args).InvokeAsync();
    }

    private static IReplaySourceProvider[] Providers() =>
    [
        new FileSourceProvider(), new SqliteSourceProvider(), new PostgreSqlSourceProvider(),
        new AzureBlobSourceProvider(), new AmazonS3SourceProvider(), new RedisSourceProvider()
    ];

    private static Command CreateCommand(IReplaySourceProvider provider, bool send)
    {
        var command = new Command(provider.Name, provider.Description);
        foreach (var option in provider.GetOptions()) command.Add(option);
        var take = new Option<int?>("--take") { Description = "Maximum matches to read before sorting." };
        var from = new Option<DateTimeOffset?>("--from") { Description = "Inclusive start timestamp." };
        var to = new Option<DateTimeOffset?>("--to") { Description = "Inclusive end timestamp." };
        var methods = new Option<string[]>("--methods")
        {
            Description = "HTTP methods, separated by spaces.",
            AllowMultipleArgumentsPerToken = true,
            Arity = ArgumentArity.OneOrMore
        };
        var path = new Option<string>("--path") { Description = "Request path glob." };
        var deduplicate = new Option<bool>("--deduplicate") { Description = "Keep the first recording of each request ID." };
        command.Add(take);
        command.Add(from);
        command.Add(to);
        command.Add(methods);
        command.Add(path);
        command.Add(deduplicate);
        var compareStatus = new Option<bool>("--compare-status")
        {
            Description = send ? "Fail on missing or mismatched recorded status codes."
                               : "Check every selection has a recorded response status."
        };
        command.Add(compareStatus);

        var destination = send ? new DestinationOptions(command) : null;
        command.SetAction(async (ParseResult parse, CancellationToken token) =>
        {
            try
            {
                var query = new RequestQuery
                {
                    Take = parse.GetValue(take),
                    From = parse.GetValue(from),
                    To = parse.GetValue(to),
                    Methods = parse.GetValue(methods),
                    PathPattern = parse.GetValue(path)
                };
                if (query.Take is < 0) throw new ArgumentException("--take must be non-negative.");
                if (query.From > query.To) throw new ArgumentException("--from must precede or equal --to.");

                var options = destination?.Parse(parse) ?? new ReplayOptions { DryRun = true };
                options.MaxRequests = query.Take;
                options.DeduplicateById = parse.GetValue(deduplicate);
                options.CompareStatus = parse.GetValue(compareStatus);
                using var lifetime = provider as IDisposable;
                var source = provider.CreateSource(parse);
                using var disposable = source as IDisposable;
                using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
                if (options.TargetBaseUrl is not null) client.BaseAddress = new Uri(options.TargetBaseUrl);
                using var replayer = new RequestReplayer(client, options, NullLogger<RequestReplayer>.Instance);
                var result = await replayer.ReplayAsync(source.ReadAsync(query, token), PrintOutcome, token).ConfigureAwait(false);
                var heading = send ? "Replay" : "Preview";
                Console.WriteLine($"{heading} complete: {result.Total} total, {result.Succeeded} succeeded, {result.Failed} failed");
                return result.Failed == 0 ? 0 : 1;
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return 130;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException or IOException)
            {
                await Console.Error.WriteLineAsync($"Error: {ex.Message}").ConfigureAwait(false);
                return 1;
            }
            catch (Exception ex)
            {
                await Console.Error.WriteLineAsync($"Source error ({ex.GetType().Name}). Check the connection and permissions.").ConfigureAwait(false);
                return 1;
            }
        });
        return command;
    }

    private static void PrintOutcome(ReplayOutcome outcome)
    {
        var request = outcome.Request;
        if (!outcome.Success)
        {
            Console.Error.WriteLine($"[FAIL] {request.Method} {request.Path} ({request.Id}): {outcome.Error}");
        }
        else if (outcome.StatusCode is int status)
        {
            Console.WriteLine($"[HTTP {status}] {request.Method} {request.Path} ({request.Id})");
        }
        else
        {
            Console.WriteLine($"[PREVIEW] {request.Method} {request.Path}");
        }
    }
}
