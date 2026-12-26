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
