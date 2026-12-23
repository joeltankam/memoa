using Microsoft.Extensions.DependencyInjection;

namespace Memoa.Sinks.Internal;

/// <summary>
/// Binds a sink to its own disposable client while keeping the first generated
/// client available through the usual unkeyed SDK interface.
/// </summary>
internal sealed class SinkClient<T>(T client) : IDisposable where T : class, IDisposable
{
    private bool _exposedAsDefault;
    private T Value { get; } = client;

    public static Func<IServiceProvider, T> Register(
        IServiceCollection services, object key, Func<T> create, bool preferHost)
    {
        var existing = services.LastOrDefault(static d => !d.IsKeyedService && d.ServiceType == typeof(T));
        if (existing is null)
        {
            // Resolve the sink through the holder even if the host later replaces the default.
            var registration = new DefaultRegistration(key);
            services.AddKeyedSingleton<SinkClient<T>>(key, (_, _) => new SinkClient<T>(create()));
            services.AddSingleton<T>(registration.GetDefault);
            return registration.GetForSink;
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
        public T GetDefault(IServiceProvider provider) => provider.GetRequiredKeyedService<SinkClient<T>>(key).ExposeAsDefault();
        public T GetForSink(IServiceProvider provider) => provider.GetRequiredKeyedService<SinkClient<T>>(key).Value;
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
