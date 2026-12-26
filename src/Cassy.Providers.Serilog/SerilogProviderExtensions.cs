using Cassy;
using Microsoft.Extensions.DependencyInjection;
using Serilog;

namespace Cassy.Providers.Serilog;

/// <summary>
/// Extension methods for registering the Cassy Serilog provider.
/// </summary>
public static class SerilogProviderExtensions
{
    /// <summary>
    /// Writes captured requests to Serilog as structured log events.
    /// </summary>
    /// <param name="builder">The Cassy provider builder.</param>
    /// <param name="logger">The Serilog logger to write events to.</param>
    /// <param name="configure">Optional action to configure <see cref="SerilogProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder Serilog(
        this CassyProviderBuilder builder,
        ILogger logger,
        Action<SerilogProviderOptions>? configure = null)
    {
        var options = new SerilogProviderOptions();
        configure?.Invoke(options);

        builder.Services.AddSingleton<IRequestWriter>(new SerilogProvider(logger, options));
        return builder;
    }

    /// <summary>
    /// Writes captured requests to Serilog as structured log events using the static <see cref="Log.Logger"/>.
    /// </summary>
    /// <param name="builder">The Cassy provider builder.</param>
    /// <param name="configure">Optional action to configure <see cref="SerilogProviderOptions"/>.</param>
    /// <returns>The provider builder for chaining.</returns>
    public static CassyProviderBuilder Serilog(
        this CassyProviderBuilder builder,
        Action<SerilogProviderOptions>? configure = null)
    {
        var options = new SerilogProviderOptions();
        configure?.Invoke(options);

        builder.Services.AddSingleton<IRequestWriter>(sp => new SerilogProvider(Log.Logger, options));
        return builder;
    }
}
