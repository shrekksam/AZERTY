namespace OkScript.Application.Composition;

/// <summary>Lifetime of a service registered in the application composition.</summary>
public enum ServiceLifetime
{
    /// <summary>One instance per provider, created on first resolution and disposed at central stop.</summary>
    Singleton,
    /// <summary>One new instance per resolution; the caller owns its disposal.</summary>
    Transient
}

/// <summary>Registration entry: service type, lifetime and factory.</summary>
public sealed record ServiceRegistration(
    Type ServiceType,
    ServiceLifetime Lifetime,
    Func<ApplicationServiceProvider, object> Factory)
{
    public static ServiceRegistration Create<TService>(
        ServiceLifetime lifetime,
        Func<ApplicationServiceProvider, TService> factory)
        where TService : class
    {
        ArgumentNullException.ThrowIfNull(factory);
        return new ServiceRegistration(typeof(TService), lifetime, provider => factory(provider));
    }
}
