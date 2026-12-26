using Microsoft.Extensions.DependencyInjection;

namespace Cassy.Providers.Internal;

/// <summary>
/// Binds a provider to its own disposable client while keeping the first generated
/// client available through the usual unkeyed SDK interface.
/// </summary>
internal sealed class ProviderClient<T>(T client) : IDisposable where T : class, IDisposable
{
    private bool _exposedAsDefault;
    private T Value { get; } = client;

    public static Func<IServiceProvider, T> Register(
        IServiceCollection services, object key, Func<T> create, bool preferHost)
    {
        var existing = services.LastOrDefault(static d => !d.IsKeyedService && d.ServiceType == typeof(T));
        if (existing is null)
        {
            // Resolve the provider through the holder even if the host later replaces the default.
            var registration = new DefaultRegistration(key);
            services.AddKeyedSingleton<ProviderClient<T>>(key, (_, _) => new ProviderClient<T>(create()));
            services.AddSingleton<T>(registration.GetDefault);
            return registration.GetForProvider;
        }

        if (preferHost && existing.ImplementationFactory?.Target is not DefaultRegistration)
        {
            return static sp => sp.GetRequiredService<T>();
        }

        services.AddKeyedSingleton<T>(key, (_, _) => create());
        return sp => sp.GetRequiredKeyedService<T>(key);
    }

    private sealed class DefaultRegistration(object key)
    {
        public T GetDefault(IServiceProvider provider) => provider.GetRequiredKeyedService<ProviderClient<T>>(key).ExposeAsDefault();
        public T GetForProvider(IServiceProvider provider) => provider.GetRequiredKeyedService<ProviderClient<T>>(key).Value;
    }

    private T ExposeAsDefault()
    {
        // DI tracks a disposable returned by a singleton factory. Once requested
        // through the public SDK interface, DI will dispose the client directly.
        _exposedAsDefault = true;
        return Value;
    }

    public void Dispose()
    {
        if (!_exposedAsDefault)
        {
            Value.Dispose();
        }
    }
}
