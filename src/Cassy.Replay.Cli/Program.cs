using System.CommandLine;
using Cassy.Replay.Cli.Sources;

namespace Cassy.Replay.Cli;

public static class Program
{
    public static Task<int> Main(string[] args) => InvokeAsync(args, new InvocationConfiguration());

    internal static Task<int> InvokeAsync(string[] args, InvocationConfiguration configuration)
    {
        var root = new RootCommand("Inspect, replay and manage HTTP requests recorded by Cassy.");
        var preview = new Command("preview", "List matching recordings without sending requests.");
        var run = new Command("run", "Send matching recordings to a test origin.");
        var sources = new Command("sources", "Show available storage backends.");

        // Each subcommand owns its options and the client it opens.
        var providers = Providers();
        foreach (var provider in providers)
        {
            preview.Add(ReplayCommand.Create(provider, send: false));
        }

        foreach (var provider in Providers())
        {
            run.Add(ReplayCommand.Create(provider, send: true));
        }

        sources.SetAction(parse =>
        {
            foreach (var provider in providers)
            {
                parse.InvocationConfiguration.Output.WriteLine($"{provider.Name,-12} {provider.Description}");
            }
        });

        root.Add(preview);
        root.Add(run);
        root.Add(sources);
        root.Add(PruneCommand.Create());
        return root.Parse(args.Length == 0 ? new[] { "--help" } : args).InvokeAsync(configuration);
    }

    private static IReplaySourceProvider[] Providers() =>
    [
        new FileSourceProvider(), new SqliteSourceProvider(), new PostgreSqlSourceProvider(),
        new AzureBlobSourceProvider(), new AmazonS3SourceProvider(), new RedisSourceProvider()
    ];
}
