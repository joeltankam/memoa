using Cassy.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Cassy;

/// <summary>
/// Extension methods for registering Cassy services in the dependency injection container.
/// </summary>
public static class CassyServiceCollectionExtensions
{
    /// <summary>
    /// Adds Cassy HTTP request capture services with programmatic configuration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">An action to configure <see cref="CassyOptions"/>.</param>
    /// <returns>A builder for further Cassy configuration (e.g., registering writers).</returns>
    public static ICassyBuilder AddCassy(this IServiceCollection services, Action<CassyOptions>? configure = null)
    {
        if (configure is not null)
        {
            services.Configure(configure);
        }

        return AddCoreServices(services, configuration: null);
    }

    /// <summary>
    /// Adds Cassy HTTP request capture services with configuration from an <see cref="IConfiguration"/> section.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration section (typically bound to "Cassy").</param>
    /// <returns>A builder for further Cassy configuration (e.g., registering writers).</returns>
    public static ICassyBuilder AddCassy(this IServiceCollection services, IConfiguration configuration)
    {
        // The configuration binder appends to initialized lists. An explicit
        // allow list must narrow capture, even when the default is "/**".
        services.Configure<CassyOptions>(options =>
        {
            var filters = configuration.GetSection(nameof(CassyOptions.Filters));
            if (filters.GetSection(nameof(CassyFilterOptions.Methods)).GetChildren().Any())
            {
                options.Filters.Methods.Clear();
            }

            if (filters.GetSection(nameof(CassyFilterOptions.PathIncludePatterns)).GetChildren().Any())
            {
                options.Filters.PathIncludePatterns.Clear();
            }
        });
        services.Configure<CassyOptions>(configuration);
        return AddCoreServices(services, configuration);
    }

    private static ICassyBuilder AddCoreServices(IServiceCollection services, IConfiguration? configuration)
    {
        services.AddOptions<CassyOptions>()
            .Validate(o => o.Sampling.Rate is >= 0 and <= 1, "Sampling.Rate must be between 0 and 1.")
            .Validate(o => o.Capture.MaxBodySizeBytes >= 0, "Capture.MaxBodySizeBytes cannot be negative.")
            .Validate(o => o.Capture.MaxResponseBodySizeBytes >= 0, "Capture.MaxResponseBodySizeBytes cannot be negative.")
            .Validate(o => Enum.IsDefined(o.Pipeline.Mode), "Pipeline.Mode must be Background or Inline.")
            .Validate(o => Enum.IsDefined(o.Pipeline.FullMode), "Pipeline.FullMode must be Wait, DropWrite or DropOldest.")
            .Validate(o => o.Pipeline.ChannelCapacity > 0, "Pipeline.ChannelCapacity must be positive.")
            .Validate(o => o.Pipeline.WorkerCount > 0, "Pipeline.WorkerCount must be positive.")
            .Validate(o => o.Pipeline.MaxProviderRetries is >= 0 and <= 10, "Pipeline.MaxProviderRetries must be between 0 and 10.")
            .Validate(o => o.Pipeline.EnqueueTimeout is null || o.Pipeline.EnqueueTimeout.Value.TotalMilliseconds is >= 0 and <= int.MaxValue,
                "Pipeline.EnqueueTimeout must be between 0 and 2147483647 milliseconds.")
            .Validate(o => o.Pipeline.EnqueueTimeout is null || o.Pipeline.FullMode == ChannelFullMode.Wait,
                "Pipeline.EnqueueTimeout requires Pipeline.FullMode = Wait.")
            .Validate(o => o.Pipeline.ShutdownTimeout.TotalMilliseconds is >= 0 and <= 4294967294,
                "Pipeline.ShutdownTimeout must be between 0 and 4294967294 milliseconds.")
            .ValidateOnStart();

        services.TryAddSingleton<IRequestPipeline>(static provider =>
        {
            var options = provider.GetRequiredService<IOptions<CassyOptions>>().Value;
            return options.Pipeline.Mode == PipelineMode.Inline
                ? ActivatorUtilities.CreateInstance<InlineRequestPipeline>(provider)
                : ActivatorUtilities.CreateInstance<BackgroundRequestPipeline>(provider);
        });

        // AddHostedService registers the adapter once even when AddCassy is
        // called by multiple modules. DI owns the selected pipeline only once.
        services.AddHostedService<PipelineHost>();
        return new CassyBuilder(services, configuration);
    }

    private sealed class PipelineHost(IRequestPipeline pipeline) : IHostedService
    {
        private readonly IHostedService? _worker = pipeline as IHostedService;

        public Task StartAsync(CancellationToken cancellationToken)
        {
            return _worker?.StartAsync(cancellationToken) ?? Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            return _worker?.StopAsync(cancellationToken) ?? Task.CompletedTask;
        }
    }
}
