using OkScript.Application.Composition;
using OkScript.Application.Persistence;
using OkScript.Application.Recovery;
using OkScript.Application.Workflows;
using OkScript.Infrastructure;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class CompositionTests
{
    // ---- service provider -------------------------------------------------

    [Fact]
    public void Provider_SingletonIsReused_TransientIsNewEachTime()
    {
        var provider = new ApplicationServiceProvider();
        var singletonCalls = 0;
        var transientCalls = 0;
        provider.AddSingleton<ServiceA>(_ => new ServiceA(++singletonCalls));
        provider.AddTransient<ServiceB>(_ => new ServiceB(++transientCalls));

        var first = provider.GetRequiredService<ServiceA>();
        var second = provider.GetRequiredService<ServiceA>();
        var third = provider.GetRequiredService<ServiceB>();
        var fourth = provider.GetRequiredService<ServiceB>();

        Assert.Same(first, second);
        Assert.Equal(1, singletonCalls);
        Assert.NotSame(third, fourth);
        Assert.Equal(2, transientCalls);
    }

    [Fact]
    public void Provider_ResolvesRegisteredInstanceAndReportsRegistration()
    {
        var provider = new ApplicationServiceProvider();
        var instance = new ServiceA(7);
        provider.AddSingleton(instance);

        Assert.True(provider.IsRegistered<ServiceA>());
        Assert.False(provider.IsRegistered<ServiceB>());
        Assert.Same(instance, provider.GetRequiredService<ServiceA>());
        Assert.Null(provider.GetService(typeof(ServiceB)));
        Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ServiceB>());
    }

    [Fact]
    public void Provider_RejectsDuplicateRegistration()
    {
        var provider = new ApplicationServiceProvider();
        provider.AddSingleton(_ => new ServiceA(1));

        Assert.Throws<InvalidOperationException>(() => provider.AddSingleton(_ => new ServiceA(2)));
    }

    [Fact]
    public void Provider_DetectsCircularDependency()
    {
        var provider = new ApplicationServiceProvider();
        provider.AddSingleton<ICycleA>(p => new CycleA(p.GetRequiredService<ICycleB>()));
        provider.AddSingleton<ICycleB>(p => new CycleB(p.GetRequiredService<ICycleA>()));

        var error = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<ICycleA>());
        Assert.Contains("circulaire", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Provider_DisposesSingletonsInReverseCreationOrderOnce()
    {
        var events = new List<string>();
        var provider = new ApplicationServiceProvider();
        provider.AddSingleton(_ => new ServiceA(1));
        provider.AddSingleton<IDisposableProbe>(_ => new DisposableProbe("first", events));
        provider.AddSingleton(_ => new TrackedDisposable("second", events));
        // Resolve in an order that differs from creation to prove creation order is used.
        _ = provider.GetRequiredService<TrackedDisposable>();
        _ = provider.GetRequiredService<IDisposableProbe>();
        _ = provider.GetRequiredService<ServiceA>();

        await provider.DisposeAsync();
        await provider.DisposeAsync();

        Assert.Equal(new[] { "first", "second" }, events);
    }

    [Fact]
    public async Task Provider_RefusesRegistrationAndResolutionAfterDispose()
    {
        var provider = new ApplicationServiceProvider();
        await provider.DisposeAsync();

        Assert.Throws<ObjectDisposedException>(() => provider.AddSingleton(_ => new ServiceA(1)));
        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<ServiceA>());
    }

    // ---- application host -------------------------------------------------

    [Fact]
    public async Task Host_StartIsIdempotent_AndRunsHostedServicesOnce()
    {
        var events = new List<string>();
        var provider = new ApplicationServiceProvider();
        var host = new ApplicationComposition(provider);
        var first = new HostedProbe("first", events);
        var second = new HostedProbe("second", events);
        host.AddHostedService(_ => first);
        host.AddHostedService(_ => second);

        await host.StartAsync(CancellationToken.None);
        await host.StartAsync(CancellationToken.None);

        Assert.Equal(new[] { "start:first", "start:second" }, events);
        Assert.Equal(1, first.StartCount);
        Assert.Equal(1, second.StartCount);
        var snapshot = host.GetHealthSnapshot();
        Assert.Equal("running", snapshot.State);
        Assert.True(snapshot.IsStarted);
        Assert.NotNull(snapshot.StartedAt);
        Assert.Equal(new[] { "HostedProbe", "HostedProbe" }, snapshot.Services);
    }

    [Fact]
    public async Task Host_StopStopsInReverseOrder_DisposesProvider_AndIsIdempotent()
    {
        var events = new List<string>();
        var provider = new ApplicationServiceProvider();
        var host = new ApplicationComposition(provider);
        provider.AddSingleton(_ => new TrackedDisposable("tracked", events));
        var first = new HostedProbe("first", events);
        var second = new HostedProbe("second", events);
        host.AddHostedService(p => { _ = p.GetRequiredService<TrackedDisposable>(); return first; });
        host.AddHostedService(_ => second);
        await host.StartAsync(CancellationToken.None);

        await host.StopAsync(CancellationToken.None);
        await host.StopAsync(CancellationToken.None);
        await host.DisposeAsync();

        // Hosted services stop in reverse order, then the provider disposes the tracked singleton.
        Assert.Equal(new[] { "start:first", "start:second", "stop:second", "stop:first", "tracked" }, events);
        var snapshot = host.GetHealthSnapshot();
        Assert.Equal("stopped", snapshot.State);
        Assert.False(snapshot.IsStarted);
        Assert.NotNull(snapshot.StoppedAt);
        Assert.Throws<ObjectDisposedException>(() => provider.GetRequiredService<TrackedDisposable>());
    }

    [Fact]
    public async Task Host_RefusesRestartAfterStop()
    {
        var host = new ApplicationComposition(new ApplicationServiceProvider());
        await host.StartAsync(CancellationToken.None);
        await host.StopAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(CancellationToken.None));
    }

    [Fact]
    public async Task Host_CancelsStoppingToken_AndPropagatesItToHostedServices()
    {
        var events = new List<string>();
        var host = new ApplicationComposition(new ApplicationServiceProvider());
        HostedProbe? probe = null;
        host.AddHostedService(_ =>
        {
            probe = new HostedProbe("probe", events);
            return probe;
        });
        await host.StartAsync(CancellationToken.None);
        var startToken = probe!.StartToken!.Value;
        var hostToken = host.StoppingToken;

        Assert.False(startToken.IsCancellationRequested);
        Assert.False(hostToken.IsCancellationRequested);

        await host.StopAsync(CancellationToken.None);

        Assert.True(startToken.IsCancellationRequested);
        Assert.True(hostToken.IsCancellationRequested);
        Assert.True(host.StoppingToken.IsCancellationRequested);
        Assert.Equal(new[] { "start:probe", "stop:probe" }, events);
    }

    [Fact]
    public async Task Host_CallerCancellationDuringStart_CancelsTokenAndFaults()
    {
        var events = new List<string>();
        var host = new ApplicationComposition(new ApplicationServiceProvider());
        using var cts = new CancellationTokenSource();
        var probe = new HostedProbe("slow", events, onStart: token =>
        {
            cts.Cancel();
            token.ThrowIfCancellationRequested();
        });
        host.AddHostedService(_ => probe);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => host.StartAsync(cts.Token));

        var snapshot = host.GetHealthSnapshot();
        Assert.Equal("faulted", snapshot.State);
        Assert.False(snapshot.IsStarted);
        Assert.Equal(1, probe.StopCount);
        Assert.True(probe.StartToken!.Value.IsCancellationRequested);
    }

    [Fact]
    public async Task Host_StartFailure_StopsAlreadyStartedServicesAndReportsFaulted()
    {
        var events = new List<string>();
        var host = new ApplicationComposition(new ApplicationServiceProvider());
        var first = new HostedProbe("first", events);
        var failing = new HostedProbe("failing", events, onStart: _ => throw new InvalidOperationException("boom"));
        host.AddHostedService(_ => first);
        host.AddHostedService(_ => failing);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => host.StartAsync(CancellationToken.None));

        Assert.Equal("boom", error.Message);
        Assert.Equal(1, first.StopCount);
        var snapshot = host.GetHealthSnapshot();
        Assert.Equal("faulted", snapshot.State);
        Assert.Equal("boom", snapshot.LastError);
        Assert.Throws<InvalidOperationException>(() => host.AddHostedService(_ => new HostedProbe("late", events)));
    }

    // ---- recovery service -------------------------------------------------

    [Fact]
    public async Task RecoveryService_StartScansOnce_AndInitializesPersistence()
    {
        var initializer = new FakeInitializer();
        var service = new RecoveryService(
            new RecoveryEngine(new FakeExecutions(), new FakeCheckpoints(), new FakeJournal()),
            initializer);

        await service.StartAsync(CancellationToken.None);
        await service.StartAsync(CancellationToken.None);

        Assert.True(service.IsInitialized);
        Assert.Equal(1, initializer.Calls);
        var plan = Assert.Single(service.LastPlans);
        Assert.Equal("exec-1", plan.ExecutionId);
        Assert.Equal(RecoveryProposal.Restart, plan.Proposal);
    }

    [Fact]
    public async Task RecoveryService_CancellationBeforeScan_LeavesServiceUninitialized()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var service = new RecoveryService(
            new RecoveryEngine(new FakeExecutions(), new FakeCheckpoints(), new FakeJournal()),
            new FakeInitializer());

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.StartAsync(cts.Token));

        Assert.False(service.IsInitialized);
        Assert.Empty(service.LastPlans);
    }

    // ---- infrastructure lifecycles ----------------------------------------

    [Fact]
    public async Task McpClient_DisposeIsIdempotent_AndRefusesLaterCalls()
    {
        var client = new McpClient(new McpConnectionInfo
        {
            Url = "http://127.0.0.1:1/mcp",
            Token = "secret",
            ProjectDirectory = Path.GetTempPath()
        });

        await client.DisposeAsync();
        await client.DisposeAsync();

        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.InitializeAsync());
        await Assert.ThrowsAsync<ObjectDisposedException>(() => client.ListToolsAsync());
    }

    [Fact]
    public async Task WorkflowEngine_DisposeReleasesDisposableWorkers()
    {
        var disposableWorker = new DisposableWorker();
        var engine = new WorkflowEngine(new WorkerManager([disposableWorker]));

        await engine.DisposeAsync();
        await engine.DisposeAsync();

        Assert.Equal(1, disposableWorker.DisposeCount);
    }

    [Fact]
    public async Task PythonRuntimeManager_StopWithoutStartAndDispose_AreNoOps()
    {
        var manager = new PythonRuntimeManager(new McpConnectionInfoReader());

        Assert.False(manager.IsRunning);
        await manager.StopAsync(TimeSpan.FromMilliseconds(50));
        await manager.DisposeAsync();
        await manager.DisposeAsync();
        Assert.False(manager.IsRunning);
        Assert.Null(manager.Process);
    }

    // ---- helpers ----------------------------------------------------------

    private sealed record ServiceA(int Value);

    private sealed class ServiceB(int value)
    {
        public int Value { get; } = value;
    }

    private interface ICycleA;
    private interface ICycleB;
    private sealed class CycleA(ICycleB next) : ICycleA { public ICycleB Next { get; } = next; }
    private sealed class CycleB(ICycleA next) : ICycleB { public ICycleA Next { get; } = next; }

    private interface IDisposableProbe : IDisposable;

    private sealed class DisposableProbe(string name, List<string> events) : IDisposableProbe
    {
        public void Dispose() => events.Add(name);
    }

    private sealed class TrackedDisposable(string name, List<string> events) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            events.Add(name);
            return ValueTask.CompletedTask;
        }
    }

    private sealed class HostedProbe(string name, List<string> events, Action<CancellationToken>? onStart = null) : IApplicationHostedService
    {
        public int StartCount { get; private set; }
        public int StopCount { get; private set; }
        public CancellationToken? StartToken { get; private set; }

        public Task StartAsync(CancellationToken cancellationToken)
        {
            StartCount++;
            StartToken = cancellationToken;
            events.Add("start:" + name);
            onStart?.Invoke(cancellationToken);
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken)
        {
            StopCount++;
            events.Add("stop:" + name);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeInitializer : IPersistenceInitializer
    {
        public int Calls { get; private set; }
        public Task<DatabaseInitializationResult> InitializeAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Calls++;
            return Task.FromResult(new DatabaseInitializationResult("memory", 0, 4, [], 4));
        }
    }

    private sealed class FakeExecutions : IExecutionRepository
    {
        private static readonly ExecutionRecord Interrupted = new()
        {
            ExecutionId = "exec-1",
            WorkflowId = "wf",
            DeviceSerial = "emulator-5554",
            State = "running"
        };

        public Task SaveAsync(ExecutionRecord execution, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ExecutionRecord?> GetAsync(string executionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ExecutionRecord?>(executionId == Interrupted.ExecutionId ? Interrupted : null);
        public Task<IReadOnlyList<ExecutionRecord>> GetInterruptedAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExecutionRecord>>([Interrupted]);
        public Task<IReadOnlyList<ExecutionRecord>> GetByDeviceAsync(string deviceSerial, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ExecutionRecord>>([Interrupted]);
    }

    private sealed class FakeCheckpoints : ICheckpointRepository
    {
        public Task SaveAsync(CheckpointRecord checkpoint, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<CheckpointRecord?> GetLatestAsync(string executionId, string deviceSerial, CancellationToken cancellationToken = default) =>
            Task.FromResult<CheckpointRecord?>(null);
        public Task<IReadOnlyList<CheckpointRecord>> ListByExecutionAsync(string executionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<CheckpointRecord>>([]);
    }

    private sealed class FakeJournal : IActionJournalRepository
    {
        public Task AppendAsync(ActionJournalEntry entry, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<ActionJournalEntry?> GetAsync(string actionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<ActionJournalEntry?>(null);
        public Task UpdateStateAsync(string actionId, ActionState state, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<IReadOnlyList<ActionJournalEntry>> GetUnresolvedAsync(string executionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ActionJournalEntry>>([]);
        public Task<IReadOnlyList<ActionJournalEntry>> GetByExecutionAsync(string executionId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ActionJournalEntry>>([]);
    }

    private sealed class DisposableWorker : IWorkflowWorker, IDisposable
    {
        public int DisposeCount { get; private set; }
        public string Name => "test-worker";
        public Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken) =>
            Task.FromResult(new WorkerExecutionResult(true, null));
        public void Dispose() => DisposeCount++;
    }
}
