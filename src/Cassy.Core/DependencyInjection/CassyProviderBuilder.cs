using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy;

/// <summary>
/// Fluent builder for registering request writers.
/// Provider extension methods should target this class.
/// </summary>
public sealed class CassyProviderBuilder
{
    /// <summary>
    /// The service collection being configured.
    /// </summary>
    public IServiceCollection Services { get; }

    /// <summary>
    /// The "Providers" configuration section, if available.
    /// Provider extensions can use this to bind their options from appsettings.
    /// </summary>
    public IConfiguration? Configuration { get; }

    internal CassyProviderBuilder(IServiceCollection services, IConfiguration? configuration = null)
    {
        Services = services;
        Configuration = configuration;
    }
}
