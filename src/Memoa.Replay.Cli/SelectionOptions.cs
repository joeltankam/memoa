using System.CommandLine;

namespace Memoa.Replay.Cli;

/// <summary>Selection and validation are identical for preview and live replay.</summary>
internal sealed class SelectionOptions(bool send)
{
    private readonly Option<int?> _take = new("--take") { Description = "Maximum matches to read before sorting." };
    private readonly Option<DateTimeOffset?> _from = new("--from") { Description = "Inclusive start timestamp." };
    private readonly Option<DateTimeOffset?> _to = new("--to") { Description = "Inclusive end timestamp." };
    private readonly Option<string[]> _methods = new("--methods")
    {
        Description = "HTTP methods, separated by spaces.",
        AllowMultipleArgumentsPerToken = true,
        Arity = ArgumentArity.OneOrMore
    };
    private readonly Option<string> _path = new("--path") { Description = "Request path glob." };
    private readonly Option<bool> _deduplicate = new("--deduplicate") { Description = "Keep the first recording of each request ID." };
    private readonly Option<bool> _compareStatus = new("--compare-status")
    {
        Description = send ? "Fail on missing or mismatched recorded status codes."
                           : "Check every selection has a recorded response status."
    };

    public void AddTo(Command command)
    {
        command.Add(_take);
        command.Add(_from);
        command.Add(_to);
        command.Add(_methods);
        command.Add(_path);
        command.Add(_deduplicate);
        command.Add(_compareStatus);
    }

    public RequestQuery Parse(ParseResult parse, ReplayOptions options)
    {
        var query = new RequestQuery
        {
            Take = parse.GetValue(_take),
            From = parse.GetValue(_from),
            To = parse.GetValue(_to),
            Methods = parse.GetValue(_methods),
            PathPattern = parse.GetValue(_path)
        };

        if (query.Take is < 0)
        {
            throw new UsageException("--take must be non-negative.");
        }

        if (query.From > query.To)
        {
            throw new UsageException("--from must precede or equal --to.");
        }

        options.MaxRequests = query.Take;
        options.DeduplicateById = parse.GetValue(_deduplicate);
        options.CompareStatus = parse.GetValue(_compareStatus);
        return query;
    }
}
