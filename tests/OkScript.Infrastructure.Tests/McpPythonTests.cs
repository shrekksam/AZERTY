using System.Text.Json;
using OkScript.Application;
using OkScript.Infrastructure.Mcp;
using OkScript.Infrastructure.Python;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class McpPythonTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    // ---- MCP discovery ----------------------------------------------------

    [Fact]
    public void Discovery_FindsValidConnectionFile_AndIgnoresInvalidOnes()
    {
        using var project = new TempProject();
        project.WriteRaw("1234-4567.json", JsonSerializer.Serialize(new
        {
            url = "http://127.0.0.1:4567/mcp",
            token = "tok-secret",
            project_directory = project.Root
        }));
        project.WriteRaw("notes.json", "{}");
        project.WriteRaw("1111-2222.json", JsonSerializer.Serialize(new
        {
            url = "http://127.0.0.1:9999/mcp", // port different from the file name
            token = "tok",
            project_directory = project.Root
        }));
        project.WriteRaw("2222-3333.json", "{ pas du json");
        project.WriteRaw("3333-4444.json", JsonSerializer.Serialize(new
        {
            url = "http://192.168.1.5:4444/mcp", // not loopback
            token = "tok",
            project_directory = project.Root
        }));
        project.WriteRaw("4444-5555.json", JsonSerializer.Serialize(new
        {
            url = "http://127.0.0.1:5555/mcp",
            token = "tok",
            project_directory = @"C:\autre-projet"
        }));
        project.WriteRaw("5555-6666.json", JsonSerializer.Serialize(new
        {
            url = "http://127.0.0.1:6666/mcp",
            project_directory = project.Root
        })); // token absent

        var discovery = new McpConnectionDiscovery(project.Root);

        var candidates = discovery.Discover();
        var only = Assert.Single(candidates);
        Assert.Equal(1234, only.ProcessId);
        Assert.Equal(4567, only.Port);
        Assert.Equal("tok-secret", only.Info.Token);
        Assert.Equal("http://127.0.0.1:4567/mcp", only.Info.Url);
        Assert.Equal(1234, discovery.DiscoverLatest()!.ProcessId);
        Assert.Equal("tok-secret", discovery.ReadLatest()!.Token);
    }

    [Fact]
    public async Task Discovery_ReturnsEmptyWhenDirectoryMissing_AndRejectsBlankProject()
    {
        var discovery = new McpConnectionDiscovery(Path.Combine(Path.GetTempPath(), "okscript-missing-" + Guid.NewGuid().ToString("N")));

        Assert.Empty(discovery.Discover());
        Assert.Null(discovery.DiscoverLatest());
        Assert.Null(await discovery.ReadLatestAsync());

        Assert.Throws<ArgumentException>(() => new McpConnectionDiscovery(" "));
        Assert.Throws<ArgumentException>(() => new McpConnectionDiscovery("C:/tmp", " "));
    }

    // ---- MCP health monitor -----------------------------------------------

    [Fact]
    public async Task HealthMonitor_NoConnectionFile_ReportsUnavailable()
    {
        using var project = new TempProject();
        using var monitor = new McpHealthMonitor(new McpConnectionDiscovery(project.Root));

        var snapshot = await monitor.CheckAsync(CancellationToken.None);

        Assert.False(snapshot.IsHealthy);
        Assert.Equal("unavailable", snapshot.State);
        Assert.Equal(1, snapshot.ConsecutiveFailures);
        Assert.Contains("Aucune connexion", snapshot.LastError);
        Assert.Equal(0, snapshot.ToolCount);
        Assert.NotNull(snapshot.LastFailureAt);
        Assert.Null(snapshot.LastSuccessAt);
    }

    [Fact]
    public async Task HealthMonitor_HealthyProbe_ExposesCapabilities_AndMasksSecretsOnFailure()
    {
        using var project = new TempProject();
        project.WriteConnection(pid: 1234, port: 4567, token: "super-secret-token");
        var discovery = new McpConnectionDiscovery(project.Root);
        IReadOnlyList<McpTool> tools =
        [
            new McpTool { Name = "tap", Description = "Tape sur l'ecran" },
            new McpTool { Name = "screenshot" }
        ];
        Exception? nextError = null;
        using var monitor = new McpHealthMonitor(discovery, probe: (_, _) =>
            nextError is null ? Task.FromResult(tools) : Task.FromException<IReadOnlyList<McpTool>>(nextError));

        var healthy = await monitor.CheckAsync(CancellationToken.None);

        Assert.True(healthy.IsHealthy);
        Assert.Equal("healthy", healthy.State);
        Assert.Equal("http://127.0.0.1:4567/mcp", healthy.Endpoint);
        Assert.Equal(1234, healthy.ProcessId);
        Assert.Equal(2, healthy.ToolCount);
        Assert.Equal(["screenshot", "tap"], healthy.Capabilities);
        Assert.Equal(0, healthy.ConsecutiveFailures);
        Assert.NotNull(healthy.LastSuccessAt);
        Assert.True(monitor.Capabilities.Has("TAP"));
        Assert.NotNull(monitor.Capabilities.Find("tap")!.Description);

        nextError = new InvalidOperationException("401 avec Bearer super-secret-token sur token=super-secret-token");
        var unhealthy = await monitor.CheckAsync(CancellationToken.None);

        Assert.False(unhealthy.IsHealthy);
        Assert.Equal("unhealthy", unhealthy.State);
        Assert.Equal(1, unhealthy.ConsecutiveFailures);
        Assert.NotNull(unhealthy.LastError);
        Assert.DoesNotContain("super-secret-token", unhealthy.LastError);
        Assert.Contains("[REDACTED]", unhealthy.LastError);
        Assert.NotNull(unhealthy.LastSuccessAt);
        Assert.Equal("http://127.0.0.1:4567/mcp", unhealthy.Endpoint);

        nextError = null;
        var recovered = await monitor.CheckAsync(CancellationToken.None);
        Assert.True(recovered.IsHealthy);
        Assert.Equal(0, recovered.ConsecutiveFailures);
        Assert.Null(recovered.LastError);
    }

    [Fact]
    public async Task HealthMonitor_ProbeTimeout_ReportsDelayExceeded()
    {
        using var project = new TempProject();
        project.WriteConnection(pid: 10, port: 4567, token: "tok");
        using var monitor = new McpHealthMonitor(
            new McpConnectionDiscovery(project.Root),
            new McpRequestTimeoutPolicy(toolCallTimeout: TimeSpan.FromMilliseconds(60)),
            probe: async (_, ct) =>
            {
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return [];
            });

        var snapshot = await monitor.CheckAsync(CancellationToken.None).WaitAsync(Timeout);

        Assert.False(snapshot.IsHealthy);
        Assert.Equal("unhealthy", snapshot.State);
        Assert.StartsWith("Delai MCP depasse", snapshot.LastError);
        Assert.Equal(1, snapshot.ConsecutiveFailures);
    }

    [Fact]
    public async Task HealthMonitor_CallerCancellation_Propagates()
    {
        using var project = new TempProject();
        project.WriteConnection(pid: 10, port: 4567, token: "tok");
        using var cts = new CancellationTokenSource();
        using var monitor = new McpHealthMonitor(
            new McpConnectionDiscovery(project.Root),
            probe: async (_, ct) =>
            {
                cts.Cancel();
                await Task.Delay(TimeSpan.FromSeconds(30), ct);
                return [];
            });

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => monitor.CheckAsync(cts.Token).WaitAsync(Timeout));
    }

    // ---- MCP timeout, reconnect and capabilities --------------------------

    [Fact]
    public async Task TimeoutPolicy_MapsMethodTimeouts_AndAppliesThem()
    {
        var policy = new McpRequestTimeoutPolicy(
            initializeTimeout: TimeSpan.FromSeconds(2),
            toolCallTimeout: TimeSpan.FromMilliseconds(80),
            defaultTimeout: TimeSpan.FromSeconds(7));

        Assert.Equal(TimeSpan.FromSeconds(2), policy.GetTimeout("initialize"));
        Assert.Equal(TimeSpan.FromMilliseconds(80), policy.GetTimeout("tools/list"));
        Assert.Equal(TimeSpan.FromMilliseconds(80), policy.GetTimeout("tools/call"));
        Assert.Equal(TimeSpan.FromSeconds(7), policy.GetTimeout("ping"));
        Assert.Equal(TimeSpan.FromSeconds(7), policy.GetTimeout(null));
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpRequestTimeoutPolicy(defaultTimeout: TimeSpan.Zero));

        var value = await policy.ExecuteAsync("ping", ct => Task.FromResult(42), CancellationToken.None);
        Assert.Equal(42, value);

        await Assert.ThrowsAsync<TimeoutException>(() =>
            policy.ExecuteAsync("tools/list", async ct => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return 1; }, CancellationToken.None));

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            policy.ExecuteAsync("ping", async ct => { await Task.Delay(TimeSpan.FromSeconds(30), ct); return 1; }, cts.Token));
    }

    [Fact]
    public void ReconnectPolicy_BackoffIsCapped_AndArgumentsAreValidated()
    {
        var policy = new McpReconnectPolicy(maxAttempts: 5, initialDelay: TimeSpan.FromMilliseconds(100), maxDelay: TimeSpan.FromMilliseconds(350), backoffFactor: 2);

        Assert.Equal(TimeSpan.FromMilliseconds(100), policy.GetDelay(1));
        Assert.Equal(TimeSpan.FromMilliseconds(200), policy.GetDelay(2));
        Assert.Equal(TimeSpan.FromMilliseconds(350), policy.GetDelay(3));
        Assert.Equal(TimeSpan.FromMilliseconds(350), policy.GetDelay(10));
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.GetDelay(0));
        Assert.True(policy.ShouldRetry(0));
        Assert.True(policy.ShouldRetry(4));
        Assert.False(policy.ShouldRetry(5));
        Assert.False(policy.ShouldRetry(-1));

        Assert.Throws<ArgumentOutOfRangeException>(() => new McpReconnectPolicy(maxAttempts: 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpReconnectPolicy(maxDelay: TimeSpan.FromMilliseconds(1), initialDelay: TimeSpan.FromSeconds(1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => new McpReconnectPolicy(backoffFactor: 0.5));
    }

    [Fact]
    public async Task ReconnectPolicy_RetriesBoundedUntilSuccess()
    {
        var policy = new McpReconnectPolicy(maxAttempts: 4, initialDelay: TimeSpan.FromMilliseconds(5), maxDelay: TimeSpan.FromMilliseconds(10));
        var attempts = 0;
        var retries = 0;

        var result = await policy.ExecuteAsync(
            _ =>
            {
                attempts++;
                return attempts < 3 ? throw new IOException("connexion perdue") : Task.FromResult("ok");
            },
            value => value == "ok",
            (_, _) => retries++);

        Assert.Equal("ok", result);
        Assert.Equal(3, attempts);
        Assert.Equal(2, retries);

        var failing = 0;
        var ex = await Assert.ThrowsAsync<McpReconnectException>(() =>
            policy.ExecuteAsync<string>(
                _ => { failing++; throw new IOException("toujours en panne"); },
                _ => true));
        Assert.Equal(4, failing);
        Assert.IsType<IOException>(ex.InnerException);

        var refused = 0;
        var noInner = await Assert.ThrowsAsync<McpReconnectException>(() =>
            policy.ExecuteAsync(_ => { refused++; return Task.FromResult("incomplet"); }, value => value == "ok"));
        Assert.Equal(4, refused);
        Assert.Null(noInner.InnerException);

        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            policy.ExecuteAsync(_ => Task.FromResult("x"), _ => true, cancellationToken: cts.Token));
    }

    [Fact]
    public void CapabilityRegistry_ReplacesWithExposedToolsOnly()
    {
        var registry = new McpCapabilityRegistry();
        Assert.Equal(0, registry.Count);
        Assert.False(registry.Has("tap"));
        Assert.Null(registry.Find("tap"));
        Assert.Null(registry.UpdatedAt);
        Assert.Throws<ArgumentNullException>(() => registry.Replace(null!));

        registry.Replace([new McpTool { Name = " tap " }, new McpTool { Name = "TAP", Description = "doublon" }, new McpTool { Name = " " }]);

        Assert.Equal(1, registry.Count);
        Assert.Equal(["tap"], registry.Names);
        Assert.True(registry.Has("Tap"));
        Assert.NotNull(registry.Find("tap"));
        Assert.NotNull(registry.UpdatedAt);

        registry.Replace([new McpTool { Name = "screenshot" }]);
        Assert.False(registry.Has("tap"));
        Assert.True(registry.Has("screenshot"));

        registry.Clear();
        Assert.Equal(0, registry.Count);
        Assert.Null(registry.UpdatedAt);
    }

    // ---- Python output and restart policy ---------------------------------

    [Fact]
    public void OutputCollector_IsBounded_RoutesStreams_AndMasksSecrets()
    {
        var collector = new PythonOutputCollector(capacity: 3);
        var events = new List<PythonOutputLine>();
        collector.LineCollected += (_, line) => events.Add(line);

        collector.Append(null);
        collector.Append("");
        collector.AppendStdout("ligne 1");
        collector.Append("{ \"token\": \"abc123\" }");
        collector.Append("[stderr] Bearer xyz.789");
        collector.AppendStderr("password=secret");
        collector.AppendStdout("ligne 6");

        var snapshot = collector.Snapshot();
        Assert.Equal(3, snapshot.Count);
        Assert.Equal(5, collector.TotalCount);
        Assert.Equal(5, events.Count);
        Assert.Equal(PythonOutputCollector.StderrStream, snapshot[0].Stream);
        Assert.Equal("Bearer [REDACTED]", snapshot[0].Text);
        Assert.Equal(PythonOutputCollector.StderrStream, snapshot[1].Stream);
        Assert.Equal("password=[REDACTED]", snapshot[1].Text);
        Assert.Equal(PythonOutputCollector.StdoutStream, snapshot[2].Stream);
        Assert.Equal("ligne 6", snapshot[2].Text);
        Assert.DoesNotContain(events, line => line.Text.Contains("xyz.789") || line.Text.Contains("secret") || line.Text.Contains("abc123"));
        Assert.Contains(events, line => line.Text.Contains("\"token\": \"[REDACTED]\""));

        collector.Clear();
        Assert.Empty(collector.Snapshot());
        Assert.Equal(5, collector.TotalCount);
        Assert.Throws<ArgumentOutOfRangeException>(() => new PythonOutputCollector(capacity: 0));
    }

    [Fact]
    public void RestartPolicy_DecidesBoundedRestartsWithCrashLoopDetection()
    {
        var policy = new PythonRestartPolicy(
            maxRestarts: 3,
            initialDelay: TimeSpan.FromMilliseconds(100),
            maxDelay: TimeSpan.FromMilliseconds(250),
            backoffFactor: 2,
            crashLoopThreshold: TimeSpan.FromSeconds(5),
            maxFastCrashes: 2);

        Assert.False(policy.Decide(0, 0, TimeSpan.FromHours(1)).ShouldRestart);

        var first = policy.Decide(0, 1, TimeSpan.FromMinutes(1));
        Assert.True(first.ShouldRestart);
        Assert.Equal(TimeSpan.FromMilliseconds(100), first.Delay);
        Assert.Equal(1, first.NextAttempt);
        Assert.Contains("1/3", first.Reason);

        var second = policy.Decide(1, 1, TimeSpan.FromMinutes(1));
        Assert.True(second.ShouldRestart);
        Assert.Equal(TimeSpan.FromMilliseconds(200), second.Delay);

        var third = policy.Decide(2, 1, TimeSpan.FromMinutes(1));
        Assert.True(third.ShouldRestart);
        Assert.Equal(TimeSpan.FromMilliseconds(250), third.Delay); // capped

        var limit = policy.Decide(3, 1, TimeSpan.FromMinutes(1));
        Assert.False(limit.ShouldRestart);
        Assert.Contains("limite", limit.Reason);

        // Short-lived process: no restart once the fast-crash threshold is reached.
        Assert.True(policy.Decide(1, 99, TimeSpan.FromSeconds(1)).ShouldRestart);
        var crashLoop = policy.Decide(2, 99, TimeSpan.FromSeconds(1));
        Assert.False(crashLoop.ShouldRestart);
        Assert.Contains("crash loop", crashLoop.Reason);

        Assert.Throws<ArgumentOutOfRangeException>(() => new PythonRestartPolicy(maxRestarts: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => policy.Decide(-1, 1, TimeSpan.Zero));
    }

    // ---- Python supervisor ------------------------------------------------

    [Fact]
    public async Task Supervisor_StartIsIdempotent_AndStopIsCentralized()
    {
        var launcher = new FakeLauncher();
        await using var supervisor = new PythonProcessSupervisor(launcher, Options());

        await supervisor.StartAsync(CancellationToken.None);
        await supervisor.StartAsync(CancellationToken.None);

        Assert.Equal(1, launcher.StartCalls);
        var running = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.True(running.IsHealthy);
        Assert.Equal(PythonRuntimeStates.Running, running.State);
        Assert.Equal(1001, running.ProcessId);

        await supervisor.StopAsync(CancellationToken.None);
        Assert.Equal(1, launcher.StopCalls);
        var stopped = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.False(stopped.IsRunning);
        Assert.False(stopped.IsHealthy);
        Assert.Equal(PythonRuntimeStates.Stopped, stopped.State);
        Assert.Null(stopped.ProcessId);
    }

    [Fact]
    public async Task Supervisor_CollectsAndRedactsLauncherOutput()
    {
        var launcher = new FakeLauncher();
        await using var supervisor = new PythonProcessSupervisor(launcher, Options());
        await supervisor.StartAsync(CancellationToken.None);

        launcher.RaiseOutput("serveur demarre");
        launcher.RaiseOutput("[stderr] Bearer secret-token-123");
        launcher.RaiseOutput("[stderr] token=abc456");

        var lines = supervisor.Output.Snapshot();
        Assert.Equal(3, lines.Count);
        Assert.Equal(PythonOutputCollector.StdoutStream, lines[0].Stream);
        Assert.Equal("serveur demarre", lines[0].Text);
        Assert.Equal(PythonOutputCollector.StderrStream, lines[1].Stream);
        Assert.Equal("Bearer [REDACTED]", lines[1].Text);
        Assert.Equal("token=[REDACTED]", lines[2].Text);
        Assert.DoesNotContain(lines, line => line.Text.Contains("secret-token-123") || line.Text.Contains("abc456"));
    }

    [Fact]
    public async Task Supervisor_SupervisedRestart_ThenFaultWhenLimitReached()
    {
        var launcher = new FakeLauncher();
        var policy = new PythonRestartPolicy(maxRestarts: 1, initialDelay: TimeSpan.FromMilliseconds(5), maxDelay: TimeSpan.FromMilliseconds(10));
        await using var supervisor = new PythonProcessSupervisor(launcher, Options(), policy);
        await supervisor.StartAsync(CancellationToken.None);

        var restarted = await supervisor.HandleExitAsync(exitCode: 1, TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.True(restarted);
        Assert.Equal(2, launcher.StartCalls);
        var afterRestart = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.True(afterRestart.IsHealthy);
        Assert.Equal(1, afterRestart.RestartCount);
        Assert.Equal(1, afterRestart.LastExitCode);

        var secondRestart = await supervisor.HandleExitAsync(exitCode: 1, TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.False(secondRestart);
        Assert.Equal(2, launcher.StartCalls);
        var faulted = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.False(faulted.IsRunning);
        Assert.False(faulted.IsHealthy);
        Assert.Equal(PythonRuntimeStates.Faulted, faulted.State);
        Assert.Equal(1, faulted.RestartCount);
        Assert.Contains("limite", faulted.LastError);
    }

    [Fact]
    public async Task Supervisor_CleanExit_IsNotRestarted()
    {
        var launcher = new FakeLauncher();
        await using var supervisor = new PythonProcessSupervisor(launcher, Options());
        await supervisor.StartAsync(CancellationToken.None);

        var restarted = await supervisor.HandleExitAsync(exitCode: 0, TimeSpan.FromMinutes(5), CancellationToken.None);

        Assert.False(restarted);
        Assert.Equal(1, launcher.StartCalls);
        var health = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.Equal(PythonRuntimeStates.Stopped, health.State);
        Assert.False(health.IsRunning);
    }

    [Fact]
    public async Task Supervisor_NoRestartAfterStop_AndStartFailureIsFaulted()
    {
        var launcher = new FakeLauncher();
        await using var supervisor = new PythonProcessSupervisor(launcher, Options());
        await supervisor.StartAsync(CancellationToken.None);
        await supervisor.StopAsync(CancellationToken.None);

        Assert.False(await supervisor.HandleExitAsync(exitCode: 1, TimeSpan.FromSeconds(30), CancellationToken.None));
        Assert.Equal(1, launcher.StartCalls);

        var failing = new FakeLauncher { StartException = new InvalidOperationException("python introuvable") };
        await using var broken = new PythonProcessSupervisor(failing, Options());
        await Assert.ThrowsAsync<InvalidOperationException>(() => broken.StartAsync(CancellationToken.None));
        var health = await broken.GetHealthAsync(CancellationToken.None);
        Assert.Equal(PythonRuntimeStates.Faulted, health.State);
        Assert.Contains("python introuvable", health.LastError);
    }

    [Fact]
    public async Task Supervisor_ExitEvent_TriggersSupervisedRestart()
    {
        var launcher = new FakeLauncher();
        var policy = new PythonRestartPolicy(maxRestarts: 2, initialDelay: TimeSpan.FromMilliseconds(5), maxDelay: TimeSpan.FromMilliseconds(10));
        await using var supervisor = new PythonProcessSupervisor(launcher, Options(), policy);
        await supervisor.StartAsync(CancellationToken.None);

        launcher.RaiseExited(1);

        var deadline = DateTime.UtcNow + Timeout;
        while (launcher.StartCalls < 2 && DateTime.UtcNow < deadline)
            await Task.Delay(10);
        Assert.Equal(2, launcher.StartCalls);
        var health = await supervisor.GetHealthAsync(CancellationToken.None);
        Assert.Equal(PythonRuntimeStates.Running, health.State);
        Assert.Equal(1, health.RestartCount);

        await supervisor.DisposeAsync();
        Assert.False(launcher.IsRunning);
    }

    [Fact]
    public async Task RuntimeHealthTracker_TracksStatesAndUptime()
    {
        var tracker = new PythonRuntimeHealthTracker();
        var now = new DateTimeOffset(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);

        tracker.MarkStarting();
        Assert.Equal(PythonRuntimeStates.Starting, tracker.State);
        Assert.Equal(TimeSpan.Zero, tracker.Uptime(now));

        tracker.MarkRunning(77, now);
        var running = tracker.Snapshot();
        Assert.True(running.IsHealthy);
        Assert.Equal(77, running.ProcessId);
        Assert.Equal(TimeSpan.FromSeconds(5), tracker.Uptime(now.AddSeconds(5)));

        tracker.MarkRestarting("redemarrage 1/3");
        tracker.IncrementRestartCount();
        Assert.Equal(PythonRuntimeStates.Restarting, tracker.State);
        Assert.Equal(1, tracker.RestartCount);

        tracker.MarkFaulted("", 2, now.AddSeconds(6));
        var faulted = tracker.Snapshot();
        Assert.False(faulted.IsHealthy);
        Assert.Equal(PythonRuntimeStates.Faulted, faulted.State);
        Assert.Equal(2, faulted.LastExitCode);
        Assert.NotNull(faulted.LastError);
        Assert.Equal(now.AddSeconds(6), faulted.LastExitAt);

        tracker.MarkStopped(null, now.AddSeconds(7));
        var stopped = tracker.Snapshot();
        Assert.Equal(PythonRuntimeStates.Stopped, stopped.State);
        Assert.Null(stopped.LastError);
        Assert.Null(stopped.ProcessId);
    }

    // ---- helpers ----------------------------------------------------------

    private static RuntimeOptions Options() => new()
    {
        PythonExecutable = "python",
        ProjectDirectory = "."
    };

    private sealed class TempProject : IDisposable
    {
        public TempProject()
        {
            Root = Path.Combine(Path.GetTempPath(), "okscript-mcp-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(ConnectionDir);
        }

        public string Root { get; }
        public string ConnectionDir => Path.Combine(Root, "logs", "mcp", "connections");

        public void WriteRaw(string fileName, string content) =>
            File.WriteAllText(Path.Combine(ConnectionDir, fileName), content);

        public void WriteConnection(int pid, int port, string token, string? projectDirectory = null) =>
            WriteRaw($"{pid}-{port}.json", JsonSerializer.Serialize(new
            {
                url = $"http://127.0.0.1:{port}/mcp",
                token,
                pid,
                project_directory = projectDirectory ?? Root
            }));

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private sealed class FakeLauncher : IPythonProcessLauncher
    {
        public bool IsRunning { get; private set; }
        public int? ProcessId { get; private set; }
        public int StartCalls { get; private set; }
        public int StopCalls { get; private set; }
        public Exception? StartException { get; set; }

        public event EventHandler<string>? OutputReceived;
        public event EventHandler<int?>? Exited;

        public Task StartAsync(RuntimeOptions options, CancellationToken cancellationToken = default)
        {
            StartCalls++;
            if (StartException is not null) throw StartException;
            IsRunning = true;
            ProcessId = 1000 + StartCalls;
            return Task.CompletedTask;
        }

        public Task StopAsync(TimeSpan gracePeriod, CancellationToken cancellationToken = default)
        {
            StopCalls++;
            IsRunning = false;
            ProcessId = null;
            return Task.CompletedTask;
        }

        public void RaiseOutput(string line) => OutputReceived?.Invoke(this, line);

        public void RaiseExited(int? exitCode)
        {
            IsRunning = false;
            ProcessId = null;
            Exited?.Invoke(this, exitCode);
        }
    }
}
