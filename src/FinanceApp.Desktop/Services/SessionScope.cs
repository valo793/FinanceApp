using Microsoft.Extensions.DependencyInjection;

namespace FinanceApp.Desktop.Services;

/// <summary>
/// Holds the view models of the person signed in. Signing out drops them, so the next person starts from
/// empty view models instead of seeing the figures of the last one while their own load.
/// No WinUI dependencies: the unit tests compile this file directly.
/// </summary>
public sealed class SessionScope(IServiceProvider services)
{
    private readonly Dictionary<Type, object> _instances = [];
    private readonly Lock _gate = new();

    public T Get<T>() where T : class
    {
        lock (_gate)
        {
            if (!_instances.TryGetValue(typeof(T), out var instance))
            {
                instance = ActivatorUtilities.CreateInstance<T>(services);
                _instances[typeof(T)] = instance;
            }
            return (T)instance;
        }
    }

    public void Reset()
    {
        lock (_gate) _instances.Clear();
    }
}

public static class SessionScopeRegistration
{
    /// <summary>One instance per signed-in session, created on first use.</summary>
    public static IServiceCollection AddPerSession<T>(this IServiceCollection services) where T : class =>
        services.AddTransient(sp => sp.GetRequiredService<SessionScope>().Get<T>());
}
