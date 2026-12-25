using OkScript.Application.Devices;
using OkScript.Application.Workflows;
using OkScript.Domain.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class DeviceIsolationTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // ---- coordinator ------------------------------------------------------

    [Fact]
    public async Task Coordinator_RequiresExplicitDeviceSerial()
    {
        using var host = new CoordinatorHost();

        await Assert.ThrowsAsync<ArgumentException>(() => host.Coordinator.ExecuteAsync("", Flow(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Coordinator.ExecuteAsync("   ", Flow(), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => host.Coordinator.ExecuteAsync(null!, Flow(), CancellationToken.None));
        Assert.Empty(host.Engine.Contexts);
    }

    [Fact]
    public async Task Coordinator_SameDeviceConcurrentExecutions_AreRefusedWhenBusy()
    {
        using var host = new CoordinatorHost();
        var entered = host.Engine.Block("emu-1");

        var first = host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);
        await entered.WaitAsync(Timeout);

        var second = await host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);

        Assert.Equal(DeviceExecutionStates.Busy, second.State);
        Assert.True(second.RejectedBecauseBusy);
        Assert.Contains("execute deja", second.Error);
        Assert.Single(host.Engine.Contexts);

        host.Engine.Release("emu-1");
        var firstResult = await first.WaitAsync(Timeout);
        Assert.True(firstResult.Succeeded);
        Assert.False(host.Locks.IsLocked("emu-1"));
        Assert.Equal(0, host.Cancellations.Count);
    }

    [Fact]
    public async Task Coordinator_SameDeviceConcurrentExecutions_WaitWhenConfigured()
    {
        using var host = new CoordinatorHost(new DeviceExecutionOptions { WaitWhenBusy = true, WaitTimeout = Timeout });
        var entered = host.Engine.Block("emu-1");

        var first = host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);
        await entered.WaitAsync(Timeout);
        var second = host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);

        await Task.Delay(100);
        Assert.False(second.IsCompleted);
        Assert.Single(host.Engine.Contexts);

        host.Engine.Release("emu-1");
        var results = await Task.WhenAll(first, second).WaitAsync(Timeout);
        Assert.All(results, r => Assert.True(r.Succeeded));
        Assert.Equal(2, host.Engine.Contexts.Select(c => c.ExecutionId).Distinct().Count());
    }

    [Fact]
    public async Task Coordinator_DifferentDevicesRunInParallel()
    {
        using var host = new CoordinatorHost();
        var entered = host.Engine.Block("emu-1");

        var slow = host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);
        await entered.WaitAsync(Timeout);

        var fast = await host.Coordinator.ExecuteAsync("emu-2", Flow(), CancellationToken.None).WaitAsync(Timeout);
        Assert.True(fast.Succeeded);
        Assert.Equal("emu-2", fast.DeviceSerial);
        Assert.False(slow.IsCompleted);
        Assert.True(host.Locks.IsLocked("emu-1"));

        host.Engine.Release("emu-1");
        Assert.True((await slow.WaitAsync(Timeout)).Succeeded);
    }

    [Fact]
    public async Task Coordinator_EachExecutionGetsAnIsolatedContextAndCancellationToken()
    {
        using var host = new CoordinatorHost();

        var first = await host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);
        var second = await host.Coordinator.ExecuteAsync("emu-2", Flow(), CancellationToken.None);
        var third = await host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);

        Assert.True(first.Succeeded && second.Succeeded && third.Succeeded);
        var contexts = host.Engine.Contexts;
        Assert.Equal(3, contexts.Count);
        Assert.Equal(3, contexts.Select(c => c.ExecutionId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["emu-1", "emu-2", "emu-1"], contexts.Select(c => c.DeviceSerial));
        Assert.Equal(3, contexts.Select(c => c.Variables).Distinct().Count());
        Assert.NotEqual(contexts[0].CancellationToken, contexts[1].CancellationToken);
        Assert.Equal(contexts[0].ExecutionId, first.ExecutionId);

        contexts[0].Variables.SetValue("shared", "value-1");
        Assert.False(contexts[2].Variables.TryGetValue("shared", out _));
    }

    [Fact]
    public async Task Coordinator_ErrorOnOneDeviceStaysIsolated_AndLockIsReleased()
    {
        using var host = new CoordinatorHost();
        host.Engine.FailFor.Add("emu-bad");

        var bad = await host.Coordinator.ExecuteAsync("emu-bad", Flow(), CancellationToken.None);
        var good = await host.Coordinator.ExecuteAsync("emu-good", Flow(), CancellationToken.None);

        Assert.Equal(DeviceExecutionStates.Failed, bad.State);
        Assert.False(bad.Succeeded);
        Assert.False(bad.RejectedBecauseBusy);
        Assert.Contains("panne simulee", bad.Error);
        Assert.True(good.Succeeded);
        Assert.False(host.Locks.IsLocked("emu-bad"));
        Assert.False(host.Locks.IsLocked("emu-good"));
        Assert.Equal(0, host.Cancellations.Count);
    }

    [Fact]
    public async Task Coordinator_FailedStepResult_IsReportedAsFailed()
    {
        using var host = new CoordinatorHost();
        host.Engine.FailWithStepFor.Add("emu-1");

        var result = await host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);

        Assert.Equal(DeviceExecutionStates.Failed, result.State);
        Assert.Equal("etape en echec", result.Error);
        Assert.Single(result.Steps);
    }

    [Fact]
    public async Task Coordinator_IndividualCancellation_AffectsOnlyOneDevice()
    {
        using var host = new CoordinatorHost();
        var enteredA = host.Engine.Block("emu-a");
        var enteredB = host.Engine.Block("emu-b");

        var runA = host.Coordinator.ExecuteAsync("emu-a", Flow(), CancellationToken.None);
        await enteredA.WaitAsync(Timeout);
        var runB = host.Coordinator.ExecuteAsync("emu-b", Flow(), CancellationToken.None);
        await enteredB.WaitAsync(Timeout);

        Assert.Equal(1, host.Coordinator.CancelDevice("emu-a"));
        var resultA = await runA.WaitAsync(Timeout);

        Assert.Equal(DeviceExecutionStates.Cancelled, resultA.State);
        Assert.False(resultA.Succeeded);
        Assert.False(runB.IsCompleted);

        host.Engine.Release("emu-b");
        var resultB = await runB.WaitAsync(Timeout);
        Assert.True(resultB.Succeeded);
    }

    [Fact]
    public async Task Coordinator_CancelledCallerToken_ReturnsCancelledWithoutRunning()
    {
        using var host = new CoordinatorHost();
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        var result = await host.Coordinator.ExecuteAsync("emu-1", Flow(), cts.Token);

        Assert.Equal(DeviceExecutionStates.Cancelled, result.State);
        Assert.Empty(host.Engine.Contexts);
        Assert.False(host.Locks.IsLocked("emu-1"));
        Assert.Equal(0, host.Cancellations.Count);
    }

    [Fact]
    public async Task Coordinator_WaitTimeout_ReturnsBusy()
    {
        using var host = new CoordinatorHost(new DeviceExecutionOptions { WaitWhenBusy = true, WaitTimeout = TimeSpan.FromMilliseconds(80) });
        var entered = host.Engine.Block("emu-1");

        var first = host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None);
        await entered.WaitAsync(Timeout);
        var second = await host.Coordinator.ExecuteAsync("emu-1", Flow(), CancellationToken.None).WaitAsync(Timeout);

        Assert.Equal(DeviceExecutionStates.Busy, second.State);
        Assert.True(second.RejectedBecauseBusy);
        host.Engine.Release("emu-1");
        Assert.True((await first.WaitAsync(Timeout)).Succeeded);
    }

    // ---- lock manager -----------------------------------------------------

    [Fact]
    public async Task LockManager_IsExclusivePerSerial_AndReleasesOnce()
    {
        using var locks = new DeviceExecutionLockManager();
        Assert.Throws<ArgumentException>(() => locks.TryAcquire(""));

        var lease = locks.TryAcquire("emu-1");
        Assert.NotNull(lease);
        Assert.True(locks.IsLocked("emu-1"));
        Assert.False(locks.IsLocked("emu-2"));
        Assert.Null(locks.TryAcquire("emu-1"));
        Assert.NotNull(locks.TryAcquire("emu-2"));
        Assert.Equal(2, locks.ActiveCount);

        lease!.Dispose();
        lease.Dispose();
        Assert.False(locks.IsLocked("emu-1"));

        var next = await locks.AcquireAsync("emu-1", TimeSpan.FromMilliseconds(50));
        Assert.NotNull(next);
        next.Dispose();
        Assert.False(locks.IsLocked("emu-1"));
    }

    [Fact]
    public async Task LockManager_AcquireAsync_RespectsCancellationAndTimeout()
    {
        using var locks = new DeviceExecutionLockManager();
        using var held = locks.TryAcquire("emu-1")!;
        using var cts = new CancellationTokenSource();

        await Assert.ThrowsAsync<DeviceBusyException>(() => locks.AcquireAsync("emu-1", TimeSpan.FromMilliseconds(30)));

        var waiting = locks.AcquireAsync("emu-1", null, cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.WaitAsync(Timeout));
    }

    // ---- cancellation registry --------------------------------------------

    [Fact]
    public void CancellationRegistry_TracksCancelsAndUnregistersPerExecution()
    {
        using var registry = new DeviceCancellationRegistry();
        var tokenA = registry.Register("exec-a", "emu-1");
        var tokenB = registry.Register("exec-b", "emu-1");
        var tokenC = registry.Register("exec-c", "emu-2");

        Assert.Throws<InvalidOperationException>(() => registry.Register("exec-a", "emu-1"));
        Assert.Throws<ArgumentException>(() => registry.Register("", "emu-1"));
        Assert.Throws<ArgumentException>(() => registry.Register("exec-x", ""));
        Assert.Equal(3, registry.Count);
        Assert.Equal(["exec-a", "exec-b"], registry.GetExecutions("emu-1").OrderBy(x => x));

        Assert.True(registry.Cancel("exec-a"));
        Assert.False(registry.Cancel("unknown"));
        Assert.True(tokenA.IsCancellationRequested);
        Assert.False(tokenB.IsCancellationRequested);
        Assert.False(tokenC.IsCancellationRequested);

        // exec-a is still registered (cancelled, not unregistered): both emu-1 executions are cancelled.
        Assert.Equal(2, registry.CancelDevice("emu-1"));
        Assert.True(tokenB.IsCancellationRequested);
        Assert.False(tokenC.IsCancellationRequested);

        registry.Unregister("exec-a");
        Assert.False(registry.IsRegistered("exec-a"));
        Assert.False(registry.Cancel("exec-a"));
        registry.Unregister("exec-a");
        Assert.Equal(2, registry.Count);
    }

    [Fact]
    public void CancellationRegistry_DisposeCancelsRemainingExecutions()
    {
        var registry = new DeviceCancellationRegistry();
        var token = registry.Register("exec-a", "emu-1");

        registry.Dispose();
        registry.Dispose();

        Assert.True(token.IsCancellationRequested);
        Assert.Equal(0, registry.Count);
        Assert.Throws<ObjectDisposedException>(() => registry.Register("exec-b", "emu-1"));
    }

    // ---- context factory and failure policy -------------------------------

    [Fact]
    public void ContextFactory_RejectsEmptySerial_AndCreatesFreshContexts()
    {
        var factory = new DeviceExecutionContextFactory();

        Assert.Throws<ArgumentException>(() => factory.Create("  "));
        var first = factory.Create("emu-1");
        var second = factory.Create("emu-1", "exec-2");

        Assert.NotEqual(first.ExecutionId, second.ExecutionId);
        Assert.Equal("emu-1", first.DeviceSerial);
        Assert.Equal("exec-2", second.ExecutionId);
        Assert.NotSame(first.Variables, second.Variables);
        Assert.Equal(WorkflowExecutionState.Pending, first.State);
    }

    [Fact]
    public void FailurePolicy_RefusesAutomaticRetryAfterFailureOrUnknownState()
    {
        var policy = new DeviceFailurePolicy();
        var success = new DeviceExecutionResult("emu-1", "e1", DeviceExecutionStates.Succeeded, [], null, false, TimeSpan.Zero);
        var failed = policy.FromException("emu-1", "e1", new InvalidOperationException("boom"), TimeSpan.Zero);

        Assert.True(DeviceFailurePolicy.IsAutomaticRetryAllowed(success));
        Assert.True(DeviceFailurePolicy.IsAutomaticRetryAllowed(success, "succeeded"));
        Assert.False(DeviceFailurePolicy.IsAutomaticRetryAllowed(success, "unknown"));
        Assert.False(DeviceFailurePolicy.IsAutomaticRetryAllowed(failed));
        Assert.False(DeviceFailurePolicy.IsAutomaticRetryAllowed(policy.Busy("emu-1", "e1", "occupe", TimeSpan.Zero)));
    }

    // ---- helpers ----------------------------------------------------------

    private static WorkflowDefinition Flow() => new()
    {
        Name = "test-flow",
        MaxParallelism = 1,
        Steps = [new WorkflowStep { Id = "step-1", Worker = "okscript-task", File = @"C:\tasks\step.py" }]
    };

    private sealed class CoordinatorHost : IDisposable
    {
        public FakeEngine Engine { get; } = new();
        public DeviceExecutionLockManager Locks { get; } = new();
        public DeviceCancellationRegistry Cancellations { get; } = new();
        public DeviceExecutionCoordinator Coordinator { get; }

        public CoordinatorHost(DeviceExecutionOptions? options = null)
        {
            Coordinator = new DeviceExecutionCoordinator(
                Engine, Locks, Cancellations, new DeviceExecutionContextFactory(), new DeviceFailurePolicy(), options);
        }

        public void Dispose()
        {
            Locks.Dispose();
            Cancellations.Dispose();
        }
    }

    private sealed class FakeEngine : IWorkflowExecutionEngine
    {
        private readonly object _gate = new();
        private readonly List<WorkflowExecutionContext> _contexts = [];
        private readonly Dictionary<string, (TaskCompletionSource Entered, TaskCompletionSource Release)> _blocks =
            new(StringComparer.OrdinalIgnoreCase);

        public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);
        public HashSet<string> FailWithStepFor { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<WorkflowExecutionContext> Contexts
        {
            get { lock (_gate) return _contexts.ToArray(); }
        }

        public Task Block(string serial)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            lock (_gate) _blocks[serial] = (entered, release);
            return entered.Task;
        }

        public void Release(string serial)
        {
            TaskCompletionSource release;
            lock (_gate) release = _blocks[serial].Release;
            release.TrySetResult();
        }

        public async Task<WorkflowRunResult> ExecuteAsync(
            WorkflowDefinition definition,
            WorkflowExecutionContext context,
            IProgress<(string StepId, string State, int Attempt)>? progress = null,
            CancellationToken cancellationToken = default)
        {
            lock (_gate) _contexts.Add(context);
            if (_blocks.TryGetValue(context.DeviceSerial, out var block))
            {
                block.Entered.TrySetResult();
                await block.Release.Task.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            cancellationToken.ThrowIfCancellationRequested();
            if (FailFor.Contains(context.DeviceSerial))
                throw new InvalidOperationException("panne simulee");
            if (FailWithStepFor.Contains(context.DeviceSerial))
            {
                var steps = new[] { new WorkflowStepResult("step-1", "failed", 1, "etape en echec") };
                return new WorkflowRunResult(definition.Name, "failed", steps, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
            }
            var ok = new[] { new WorkflowStepResult("step-1", "succeeded", 1) };
            return new WorkflowRunResult(definition.Name, "succeeded", ok, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow);
        }
    }
}
