using System.CommandLine;

namespace Memoa.Replay.Cli;

internal sealed class DestinationOptions
{
    private readonly Option<string> _target = new("--target", "-t") { Required = true, Description = "HTTP or HTTPS origin." };
    private readonly Option<string> _timeline = new("--timeline") { Description = "none (default) or relative." };
    private readonly Option<int> _parallelism = new("--parallelism") { DefaultValueFactory = _ => 1, Description = "Concurrent requests." };
    private readonly Option<int> _delay = new("--delay") { Description = "Milliseconds between dispatches." };
    private readonly Option<string> _token = new("--auth-token") { Description = "Bearer token." };
    private readonly Option<string> _header = new("--auth-header") { Description = "Custom credential in Name:Value form." };
    private readonly Option<string> _endpoint = new("--auth-oauth-endpoint") { Description = "OAuth token URL." };
    private readonly Option<string> _client = new("--auth-oauth-client-id") { Description = "OAuth client ID." };
    private readonly Option<string> _secret = new("--auth-oauth-client-secret") { Description = "OAuth client secret." };
    private readonly Option<string> _scope = new("--auth-oauth-scope") { Description = "OAuth scope." };

    public void AddTo(Command command)
    {
        command.Add(_target);
        command.Add(_timeline);
        command.Add(_parallelism);
        command.Add(_delay);
        command.Add(_token);
        command.Add(_header);
        command.Add(_endpoint);
        command.Add(_client);
        command.Add(_secret);
        command.Add(_scope);
    }

    public ReplayOptions Parse(ParseResult parse)
    {
        if (!ReplayHttp.TryOrigin(parse.GetValue(_target), out var target))
        {
            throw new UsageException("--target must be an HTTP(S) origin with no path, query, credentials or fragment.");
        }

        var mode = parse.GetValue(_timeline)?.ToLowerInvariant() switch
        {
            null or "none" => TimelineMode.None,
            "relative" => TimelineMode.Relative,
            _ => throw new UsageException("--timeline must be none or relative.")
        };
        var parallelism = parse.GetValue(_parallelism);
        var delay = parse.GetValue(_delay);
        if (parallelism < 1 || delay < 0)
        {
            throw new UsageException("Use positive --parallelism and non-negative --delay.");
        }

        if (mode == TimelineMode.Relative && (parallelism != 1 || delay != 0))
        {
            throw new UsageException("Relative timing requires --parallelism 1 and --delay 0.");
        }

        return new ReplayOptions
        {
            Mode = mode,
            Parallelism = parallelism,
            DelayMs = delay,
            TargetBaseUrl = target.AbsoluteUri,
            Authentication = ReadAuthentication(parse)
        };
    }

    private ReplayAuthentication? ReadAuthentication(ParseResult parse)
    {
        var token = parse.GetValue(_token);
        var header = parse.GetValue(_header);
        var endpoint = parse.GetValue(_endpoint);
        var client = parse.GetValue(_client);
        var secret = parse.GetValue(_secret);
        var scope = parse.GetValue(_scope);
        var oauth = endpoint is not null || client is not null || secret is not null || scope is not null;
        if ((token is not null ? 1 : 0) + (header is not null ? 1 : 0) + (oauth ? 1 : 0) > 1)
        {
            throw new UsageException("Choose one authentication method.");
        }

        if (oauth)
        {
            if (!ReplayHttp.TryUrl(endpoint, out _) || string.IsNullOrWhiteSpace(client) || string.IsNullOrWhiteSpace(secret))
            {
                throw new UsageException("OAuth requires a token URL, client ID and client secret.");
            }

            return new ReplayAuthentication
            {
                OAuthClientCredentials = new() { TokenEndpoint = endpoint!, ClientId = client, ClientSecret = secret, Scope = scope }
            };
        }

        if (header is not null)
        {
            var parts = header.Split(':', 2, StringSplitOptions.TrimEntries);
            if (parts.Length != 2 || parts.Any(string.IsNullOrWhiteSpace) || header.Contains('\r') || header.Contains('\n'))
            {
                throw new UsageException("--auth-header must be Name:Value.");
            }

            using var check = new HttpRequestMessage();
            if (!check.Headers.TryAddWithoutValidation(parts[0], parts[1]))
            {
                throw new UsageException("Invalid authentication header name.");
            }

            return new ReplayAuthentication { HeaderName = parts[0], HeaderValue = parts[1] };
        }

        return token is null ? null : new ReplayAuthentication { BearerToken = token };
    }
}
