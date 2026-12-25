namespace OkScript.Application.Composition;

/// <summary>
/// Minimal dependency container for the application composition. Registrations are explicit,
/// lifetimes are declared at registration, singleton construction is cycle-checked and all
/// tracked disposables are released once at central stop (reverse order of creation).
/// </summary>
public sealed class ApplicationServiceProvider : IAsyncDisposable
{
    private readonly object _gate = new();
    private readonly List<ServiceRegistration> _registrations = [];
    private readonly Dictionary<Type, object> _singletons = new();
    private readonly List<object> _disposables = [];
    private readonly HashSet<Type> _resolving = [];
    private bool _disposed;
    private bool _disposing;

    /// <summary>Registers an existing singleton instance for <typeparamref name="TService"/>.</summary>
    public void AddSingleton<TService>(TService instance) where TService : class
    {
        ArgumentNullException.ThrowIfNull(instance);
        lock (_gate)
        {
            EnsureAvailable();
            Add(ServiceRegistration.Create<TService>(ServiceLifetime.Singleton, _ => instance));
        }
    }

    /// <summary>Registers a singleton built on first resolution by <paramref name="factory"/>.</summary>
    public void AddSingleton<TService>(Func<ApplicationServiceProvider, TService> factory) where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_gate)
        {
            EnsureAvailable();
            Add(ServiceRegistration.Create(ServiceLifetime.Singleton, factory));
        }
    }

    /// <summary>Registers a transient service; a new instance is created at each resolution.</summary>
    public void AddTransient<TService>(Func<ApplicationServiceProvider, TService> factory) where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        lock (_gate)
        {
            EnsureAvailable();
            Add(ServiceRegistration.Create(ServiceLifetime.Transient, factory));
        }
    }

    private void Add(ServiceRegistration registration)
    {
        if (_registrations.Any(r => r.ServiceType == registration.ServiceType))
            throw new InvalidOperationException($"Service deja enregistre : {registration.ServiceType.Name}.");
        _registrations.Add(registration);
    }

    public bool IsRegistered<TService>() where TService : class
    {
        lock (_gate) return _registrations.Any(r => r.ServiceType == typeof(TService));
    }

    public TService GetRequiredService<TService>() where TService : class =>
        (TService)GetRequiredService(typeof(TService));

    public object GetRequiredService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetServiceCore(serviceType)
            ?? throw new InvalidOperationException($"Service non enregistre : {serviceType.Name}.");
    }

    public object? GetService(Type serviceType)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        return GetServiceCore(serviceType);
    }

    private object? GetServiceCore(Type serviceType)
    {
        lock (_gate)
        {
            EnsureAvailable();
            var registration = _registrations.LastOrDefault(r => r.ServiceType == serviceType);
            if (registration is null) return null;
            if (registration.Lifetime == ServiceLifetime.Singleton && _singletons.TryGetValue(serviceType, out var cached))
                return cached;
            if (!_resolving.Add(serviceType))
                throw new InvalidOperationException($"Dependance circulaire detectee : {serviceType.Name}.");

            object instance;
            try
            {
                instance = registration.Factory(this)
                    ?? throw new InvalidOperationException($"La fabrique de {serviceType.Name} a retourne null.");
            }
            finally { _resolving.Remove(serviceType); }

            if (registration.Lifetime == ServiceLifetime.Singleton)
            {
                _singletons[serviceType] = instance;
                if (instance is IAsyncDisposable or IDisposable) _disposables.Add(instance);
            }
            return instance;
        }
    }

    private void EnsureAvailable()
    {
        if (_disposed || _disposing) throw new ObjectDisposedException(nameof(ApplicationServiceProvider));
    }

    /// <summary>Releases tracked singletons once, in reverse order of creation. Never throws.</summary>
    public async ValueTask DisposeAsync()
    {
        List<object> toDispose;
        lock (_gate)
        {
            if (_disposed || _disposing) return;
            _disposing = true;
            toDispose = [.. _disposables];
            _disposables.Clear();
            _singletons.Clear();
        }

        for (var i = toDispose.Count - 1; i >= 0; i--)
        {
            try
            {
                if (toDispose[i] is IAsyncDisposable asyncDisposable)
                    await asyncDisposable.DisposeAsync().ConfigureAwait(false);
                else if (toDispose[i] is IDisposable disposable)
                    disposable.Dispose();
            }
            catch
            {
                // Central stop must release every remaining service.
            }
        }

        lock (_gate)
        {
            _disposed = true;
            _disposing = false;
        }
    }
}
