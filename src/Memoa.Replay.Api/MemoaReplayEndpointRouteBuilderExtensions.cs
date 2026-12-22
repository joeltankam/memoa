using Memoa.Replay.Api.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace Memoa.Replay.Api;

/// <summary>
/// Extension methods for mapping Memoa replay REST API endpoints.
/// </summary>
public static class MemoaReplayEndpointRouteBuilderExtensions
{
    /// <summary>
    /// Maps the Memoa replay REST API endpoints at the configured route prefix.
    /// </summary>
    /// <param name="endpoints">The endpoint route builder.</param>
    /// <param name="configure">Optional action to override <see cref="MemoaReplayApiOptions"/>.</param>
    /// <returns>The endpoint route builder for chaining.</returns>
    public static IEndpointRouteBuilder MapMemoaReplay(
        this IEndpointRouteBuilder endpoints,
        Action<MemoaReplayApiOptions>? configure = null)
    {
        var options = endpoints.ServiceProvider.GetRequiredService<MemoaReplayApiOptions>();
        configure?.Invoke(options);

        if (options.CompletedJobLimit < 1 || options.MaxParallelism < 1 ||
            options.MaxRecords < 1 || options.MaxConcurrentJobs < 1 ||
            !Enum.IsDefined(options.DefaultTimelineMode))
        {
            throw new InvalidOperationException("Invalid replay job limits or default timeline mode.");
        }

        if (options.TargetBaseUrl is not null &&
            (!Uri.TryCreate(options.TargetBaseUrl, UriKind.Absolute, out var target) ||
             target.Scheme is not ("http" or "https") || target.UserInfo.Length != 0 ||
             target.PathAndQuery != "/" || target.Fragment.Length != 0))
        {
            throw new InvalidOperationException("TargetBaseUrl must be an HTTP(S) origin without credentials, path, query or fragment.");
        }

        var prefix = options.RoutePrefix.TrimEnd('/');

        var group = endpoints.MapGroup(prefix);

        if (!string.IsNullOrEmpty(options.AuthorizationPolicy))
        {
            group.RequireAuthorization(options.AuthorizationPolicy);
        }

        if (!string.IsNullOrEmpty(options.ApiKey))
        {
            group.AddEndpointFilter<MemoaApiKeyEndpointFilter>();
        }

        group.MapGet("/", (Delegate)ListRequestsAsync).WithName("MemoaReplay_ListRequests");
        group.MapPost("/run", (Delegate)RunReplayDelegate).WithName("MemoaReplay_RunReplay");
        group.MapGet("/jobs/{id:guid}", (Delegate)GetJobDelegate).WithName("MemoaReplay_GetJob");
        group.MapPost("/jobs/{id:guid}/cancel", (Delegate)CancelJobDelegate).WithName("MemoaReplay_CancelJob");

        return endpoints;
    }

    private static async Task<IResult> ListRequestsAsync(
        HttpContext context, DateTimeOffset? from, DateTimeOffset? to,
        string? path, string? methods, int? take)
    {
        var options = context.RequestServices.GetRequiredService<MemoaReplayApiOptions>();
        if (take > options.MaxRecords)
        {
            return Results.BadRequest($"take cannot exceed {options.MaxRecords} records.");
        }

        if (from > to || take < 0)
        {
            return Results.BadRequest("Use an ordered time range and a non-negative take.");
        }

        var results = new List<RecordedRequest>();
        if (take == 0)
        {
            return Results.Ok(results);
        }

        var source = context.RequestServices.GetRequiredService<IRequestSource>();
        var query = new RequestQuery
        {
            From = from,
            To = to,
            PathPattern = path,
            Methods = methods?.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            Take = take ?? Math.Min(100, options.MaxRecords)
        };

        await foreach (var request in source.ReadAsync(query, context.RequestAborted).ConfigureAwait(false))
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
        var options = context.RequestServices.GetRequiredService<MemoaReplayApiOptions>();
        if (request.Take < 0 || request.From > request.To)
        {
            return Results.BadRequest("Use an ordered time range and a non-negative take.");
        }

        if (request.Take > options.MaxRecords)
        {
            return Results.BadRequest($"take cannot exceed {options.MaxRecords} records.");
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
        return tracker.CancelJob(id) ? Results.Ok() : Results.NotFound();
    }
}
