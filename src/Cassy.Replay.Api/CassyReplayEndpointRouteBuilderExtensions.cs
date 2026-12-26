using Cassy.Replay.Api.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Cassy.Replay.Api;

/// <summary>
/// Extension methods for mapping Cassy replay REST API endpoints.
/// </summary>
public static class CassyReplayEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the Cassy replay REST API endpoints at the configured route prefix.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="configure">Optional action to override <see cref="CassyReplayApiOptions"/>.</param>
    /// <returns>The endpoint route builder for chaining.</returns>
    public static IEndpointRouteBuilder MapCassyReplay(
        this IEndpointRouteBuilder endpoints,
        Action<CassyReplayApiOptions>? configure = null)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<CassyReplayApiOptions>();
        configure?.Invoke(options);

        options.TargetAuthentication?.Validate();

        var errors = new List<string>();
        if (options.CompletedJobLimit < 1) errors.Add("CompletedJobLimit must be positive.");
        if (options.MaxParallelism < 1) errors.Add("MaxParallelism must be positive.");
        if (options.MaxRecords < 1) errors.Add("MaxRecords must be positive.");
        if (options.MaxConcurrentJobs < 1) errors.Add("MaxConcurrentJobs must be positive.");
        if (!Enum.IsDefined(options.DefaultTimelineMode)) errors.Add("DefaultTimelineMode must be None or Relative.");
        if (errors.Count > 0)
            throw new Microsoft.Extensions.Options.OptionsValidationException(string.Empty, typeof(CassyReplayApiOptions), errors);

        if (options.TargetBaseUrl is not null && !ReplayHttp.TryOrigin(options.TargetBaseUrl, out _))
        {
            throw new InvalidOperationException("TargetBaseUrl must be an HTTP(S) origin without credentials, path, query or fragment.");
        }

        if (!options.AllowAnonymousReplay &&
            string.IsNullOrWhiteSpace(options.AuthorizationPolicy) && string.IsNullOrWhiteSpace(options.ApiKey))
        {
            throw new InvalidOperationException("Mapping replay routes requires AuthorizationPolicy or ApiKey. Set AllowAnonymousReplay only when the host protects these routes.");
        }

        if (string.IsNullOrWhiteSpace(options.ApiKeyHeaderName) ||
            options.ApiKeyHeaderName.Any(c => !char.IsAsciiLetterOrDigit(c) && !"!#$%&'*+-.^_`|~".Contains(c)))
        {
            throw new InvalidOperationException("ApiKeyHeaderName must be a valid HTTP header name.");
        }

        var prefix = options.RoutePrefix.TrimEnd('/');

        var group = endpoints.MapGroup(prefix);

        if (!string.IsNullOrWhiteSpace(options.AuthorizationPolicy))
        {
            group.RequireAuthorization(options.AuthorizationPolicy);
        }

        if (!string.IsNullOrWhiteSpace(options.ApiKey))
        {
            group.AddEndpointFilter<CassyApiKeyEndpointFilter>();
        }

        group.MapGet("/", (Delegate)ListRequestsAsync).WithName("CassyReplay_ListRequests");
        group.MapPost("/run", (Delegate)RunReplayDelegate).WithName("CassyReplay_RunReplay");
        group.MapGet("/jobs/{id:guid}", (Delegate)GetJobDelegate).WithName("CassyReplay_GetJob");
        group.MapPost("/jobs/{id:guid}/cancel", (Delegate)CancelJobDelegate).WithName("CassyReplay_CancelJob");

        return endpoints;
    }

    private static async Task<IResult> ListRequestsAsync(
        HttpContext context, DateTimeOffset? from, DateTimeOffset? to,
        string? path, string? methods, int? take)
    {
        var options = context.RequestServices.GetRequiredService<CassyReplayApiOptions>();
        if (take > options.MaxRecords)
        {
            return Results.BadRequest($"take cannot exceed {options.MaxRecords} records.");
        }

        if (from > to || take < 0)
        {
            return Results.BadRequest("Use an ordered time range and a non-negative take.");
        }

        Audit(context).LogInformation("Replay recordings list requested, trace {TraceId}", context.TraceIdentifier);
        var results = new List<RecordedRequest>();
        if (take == 0)
        {
            return Results.Ok(results);
        }

        var reader = context.RequestServices.GetRequiredService<IRequestReader>();
        var query = new RequestQuery
        {
            From = from,
            To = to,
            PathPattern = path,
            Methods = methods?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Take = take ?? Math.Min(100, options.MaxRecords)
        };

        await foreach (var request in reader.ReadAsync(query, context.RequestAborted).ConfigureAwait(false))
        {
            results.Add(request);
            if (results.Count >= query.Take)
            {
                break;
            }
        }

        return Results.Ok(results);
    }

    private static IResult RunReplayDelegate(ReplayRunRequest request, HttpContext context)
    {
        var options = context.RequestServices.GetRequiredService<CassyReplayApiOptions>();
        if (request.Take < 0 || request.From > request.To)
        {
            return Results.BadRequest("Use an ordered time range and a non-negative take.");
        }

        if (request.Take > options.MaxRecords)
        {
            return Results.BadRequest($"take cannot exceed {options.MaxRecords} records.");
        }

        if (request.Parallelism > options.MaxParallelism)
        {
            return Results.BadRequest($"Parallelism cannot exceed {options.MaxParallelism}.");
        }

        var mode = request.TimelineMode ?? options.DefaultTimelineMode;
        if (!Enum.IsDefined(mode) || request.Parallelism < 1 ||
            (mode == TimelineMode.Relative && request.Parallelism > 1))
        {
            return Results.BadRequest("Use a valid timeline and positive parallelism. Relative timing is sequential.");
        }

        if (!request.DryRun && options.TargetBaseUrl is null)
        {
            return Results.BadRequest("Live replay requires a server-configured target.");
        }

        var prefix = options.RoutePrefix.TrimEnd('/');
        var tracker = context.RequestServices.GetRequiredService<ReplayJobTracker>();
        var jobInfo = tracker.TryStartJob(request);
        if (jobInfo is null)
        {
            return Results.StatusCode(StatusCodes.Status429TooManyRequests);
        }

        Audit(context).LogInformation("Started replay job {JobId}, dry run {DryRun}, trace {TraceId}",
            jobInfo.JobId, request.DryRun, context.TraceIdentifier);
        return Results.Accepted($"{prefix}/jobs/{jobInfo.JobId}", jobInfo);
    }

    private static IResult GetJobDelegate(Guid id, HttpContext context)
    {
        var tracker = context.RequestServices.GetRequiredService<ReplayJobTracker>();
        var jobInfo = tracker.GetJob(id);
        return jobInfo is null ? Results.NotFound() : Results.Ok(jobInfo);
    }

    private static IResult CancelJobDelegate(Guid id, HttpContext context)
    {
        var tracker = context.RequestServices.GetRequiredService<ReplayJobTracker>();
        if (!tracker.CancelJob(id)) return Results.NotFound();

        Audit(context).LogInformation("Requested cancellation of replay job {JobId}, trace {TraceId}", id, context.TraceIdentifier);
        return Results.Ok();
    }

    private static ILogger Audit(HttpContext context) =>
        context.RequestServices.GetRequiredService<ILoggerFactory>().CreateLogger("Cassy.Replay.Api.Audit");
}
