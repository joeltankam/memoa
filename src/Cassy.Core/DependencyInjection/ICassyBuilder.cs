using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy;

/// <summary>
/// Builder for configuring Cassy services and writers.
/// </summary>
public interface ICassyBuilder
{
    /// <summary>
    /// The service collection being configured.
    /// </summary>
    IServiceCollection Services { get; }

    /// <summary>
    /// The configuration section used to configure Cassy, if available.
    /// May be <c>null</c> when programmatic configuration is used.
    /// </summary>
    IConfiguration? Configuration { get; }

    /// <summary>
    /// Fluent entry point for registering writers (e.g., <c>builder.WriteTo.AzureBlobStorage(...)</c>).
    /// </summary>
    CassyProviderBuilder WriteTo { get; }
}
