using Memoa.Internal;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Memoa;

/// <summary>
/// Extension methods for registering Memoa services in the dependency injection container.
/// </summary>
public static class MemoaServiceCollectionExtensions
{
    /// <summary>
    /// Adds Memoa HTTP request capture services with programmatic configuration.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configure">An action to configure <see cref="MemoaOptions"/>.</param>
    /// <returns>A builder for further Memoa configuration (e.g., registering sinks).</returns>
    public static IMemoaBuilder AddMemoa(this IServiceCollection services, Action<MemoaOptions>? configure = null)
    {
        if (configure is not null)
        {
            services.Configure(configure);
        }

        return AddCoreServices(services, configuration: null);
    }

    /// <summary>
    /// Adds Memoa HTTP request capture services with configuration from an <see cref="IConfiguration"/> section.
    /// </summary>
    /// <param name="services">The service collection.</param>
    /// <param name="configuration">The configuration section (typically bound to "Memoa").</param>
    /// <returns>A builder for further Memoa configuration (e.g., registering sinks).</returns>
    public static IMemoaBuilder AddMemoa(this IServiceCollection services, IConfiguration configuration)
    {
        // The configuration binder appends to initialized lists. An explicit
        // allow list must narrow capture, even when the default is "/**".
        services.Configure<MemoaOptions>(options =>
        {
            var filters = configuration.GetSection(nameof(MemoaOptions.Filters));
            if (filters.GetSection(nameof(MemoaFilterOptions.Methods)).GetChildren().Any())
            {
                options.Filters.Methods.Clear();
            }

            if (filters.GetSection(nameof(MemoaFilterOptions.PathIncludePatterns)).GetChildren().Any())
            {
                options.Filters.PathIncludePatterns.Clear();
            }
        });
        services.Configure<MemoaOptions>(configuration);
        return AddCoreServices(services, configuration);
    }

    private static IMemoaBuilder AddCoreServices(IServiceCollection services, IConfiguration? configuration)
    {
        services.TryAddSingleton<IRequestPipeline>(static provider =>
        {
            var options = provider.GetRequiredService<IOptions<MemoaOptions>>().Value;
            return options.Pipeline.Mode == PipelineMode.Inline
                ? ActivatorUtilities.CreateInstance<InlineRequestPipeline>(provider)
                : ActivatorUtilities.CreateInstance<BackgroundRequestPipeline>(provider);
        });

        // AddHostedService registers the adapter once even when AddMemoa is
        // called by multiple modules. DI owns the selected pipeline only once.
        services.AddHostedService<PipelineHost>();
        return new MemoaBuilder(services, configuration);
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
