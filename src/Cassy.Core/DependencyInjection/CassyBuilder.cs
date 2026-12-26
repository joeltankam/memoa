using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Cassy.Internal;

internal sealed class CassyBuilder : ICassyBuilder
{
    public IServiceCollection Services { get; }
    public IConfiguration? Configuration { get; }
    public CassyProviderBuilder WriteTo { get; }

    public CassyBuilder(IServiceCollection services, IConfiguration? configuration = null)
    {
        Services = services;
        Configuration = configuration;
        WriteTo = new CassyProviderBuilder(services, configuration?.GetSection("Providers"));
    }
}
