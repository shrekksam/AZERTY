using System.Net;
using System.Net.Http;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using OkScript.Application.Devices;
using OkScript.Application.Persistence;
using OkScript.ControlApi.Authentication;
using OkScript.ControlApi.Configuration;
using Xunit;

namespace OkScript.ControlApi.Tests;

public sealed class ControlApiEndpointTests
{
    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response)
    {
        using var document = await ControlApiFixture.ReadJsonAsync(response);
        return document.RootElement.Clone();
    }

    [Fact]
    public async Task Health_requires_authentication_and_returns_service_status()
    {
        await using var fixture = await ControlApiFixture.StartAsync();

        using var anonymous = await fixture.SendAsync(HttpMethod.Get, "/api/v1/health", apiKey: null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        Assert.Equal("unauthorized", (await JsonAsync(anonymous)).GetProperty("code").GetString());

        using var wrong = await fixture.SendAsync(HttpMethod.Get, "/api/v1/health", apiKey: "wrong-key-0123456789");
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);

        using var ok = await fixture.SendAsync(HttpMethod.Get, "/api/v1/health");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        var body = await JsonAsync(ok);
        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.Equal("OkScript.ControlApi", body.GetProperty("service").GetString());
    }

    [Fact]
    public async Task Authorization_enforces_explicit_scopes()
    {
        await using var fixture = await ControlApiFixture.StartAsync();

        using var devices = await fixture.SendAsync(HttpMethod.Get, "/api/v1/devices", apiKey: ControlApiFixture.DevicesKey);
        Assert.Equal(HttpStatusCode.OK, devices.StatusCode);

        using var workflows = await fixture.SendAsync(HttpMethod.Get, "/api/v1/workflows", apiKey: ControlApiFixture.DevicesKey);
        Assert.Equal(HttpStatusCode.Forbidden, workflows.StatusCode);
        Assert.Equal("forbidden", (await JsonAsync(workflows)).GetProperty("code").GetString());

        using var start = await fixture.SendAsync(HttpMethod.Post, "/api/v1/executions",
            apiKey: ControlApiFixture.DevicesKey, jsonBody: "{}");
        Assert.Equal(HttpStatusCode.Forbidden, start.StatusCode);
    }

    [Fact]
    public async Task Get_devices_returns_inventory_with_busy_state()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        fixture.Inventory.Serials = ["emulator-5554", "emulator-5556"];

        using var response = await fixture.SendAsync(HttpMethod.Get, "/api/v1/devices");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(2, body.GetArrayLength());
        Assert.Equal("emulator-5554", body[0].GetProperty("serial").GetString());
        Assert.False(body[0].GetProperty("busy").GetBoolean());
    }

    [Fact]
    public async Task Get_workflows_lists_only_valid_workflow_files()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        File.WriteAllText(Path.Combine(fixture.WorkflowsDirectory, "notes.json"), "{ \"not\": \"a workflow\" }");

        using var response = await fixture.SendAsync(HttpMethod.Get, "/api/v1/workflows");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await JsonAsync(response);
        Assert.Equal(1, body.GetArrayLength());
        Assert.Equal("demo", body[0].GetProperty("workflowId").GetString());
        Assert.Equal("Demo Flow", body[0].GetProperty("name").GetString());
        Assert.Equal(2, body[0].GetProperty("stepCount").GetInt32());
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"deviceSerial\":\"emulator-5554\"}")]
    [InlineData("{\"workflowPath\":\"relative/demo.json\",\"deviceSerial\":\"emulator-5554\"}")]
    [InlineData("{\"workflowPath\":\"outside\",\"deviceSerial\":\"emulator-5554\"}")]
    [InlineData("{\"workflowPath\":\"DEMO\",\"deviceSerial\":\"\"}")]
    [InlineData("{\"workflowPath\":\"DEMO\",\"deviceSerial\":\"bad serial!\"}")]
    [InlineData("{\"workflowPath\":\"MISSING\",\"deviceSerial\":\"emulator-5554\"}")]
    public async Task Start_execution_rejects_invalid_input(string bodyTemplate)
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        var outside = Path.Combine(Path.GetDirectoryName(fixture.WorkflowsDirectory)!, "outside.json");
        File.Copy(fixture.DemoWorkflowPath, outside);
        var body = bodyTemplate
            .Replace("DEMO", fixture.DemoWorkflowPath.Replace("\\", "\\\\"))
            .Replace("MISSING", Path.Combine(fixture.WorkflowsDirectory, "missing.json").Replace("\\", "\\\\"));

        using var response = await fixture.SendAsync(HttpMethod.Post, "/api/v1/executions", jsonBody: body);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("invalid_request", (await JsonAsync(response)).GetProperty("code").GetString());
        Assert.Equal(0, fixture.Engine.Calls);
    }

    [Fact]
    public async Task Start_execution_runs_persists_history_and_releases_device()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        var body = JsonSerializer.Serialize(new { workflowPath = fixture.DemoWorkflowPath, deviceSerial = "emulator-5554" });

        string executionId;
        using (var response = await fixture.SendAsync(HttpMethod.Post, "/api/v1/executions", jsonBody: body))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var created = await JsonAsync(response);
            executionId = created.GetProperty("executionId").GetString()!;
            Assert.Equal("running", created.GetProperty("state").GetString());
            Assert.Equal("demo", created.GetProperty("workflowId").GetString());
        }

        var finished = await ControlApiFixture.WaitForStateAsync(fixture, executionId, "succeeded");
        Assert.Equal(2, finished.GetProperty("steps").GetArrayLength());
        Assert.Equal(["step1", "step2"], fixture.Engine.StepIdsPerCall.Single());

        using (var history = await fixture.SendAsync(HttpMethod.Get, "/api/v1/history?limit=10"))
        {
            Assert.Equal(HttpStatusCode.OK, history.StatusCode);
            var list = await JsonAsync(history);
            Assert.Equal(1, list.GetArrayLength());
            Assert.Equal(executionId, list[0].GetProperty("executionId").GetString());
        }

        var events = fixture.Services.GetRequiredService<IExecutionEventRepository>();
        var recorded = await events.GetByExecutionAsync(executionId);
        Assert.Equal(["ExecutionStarted", "ExecutionCompleted"], recorded.Select(e => e.EventType).ToArray());

        using var devices = await fixture.SendAsync(HttpMethod.Get, "/api/v1/devices");
        Assert.False((await JsonAsync(devices))[0].GetProperty("busy").GetBoolean());
    }

    [Fact]
    public async Task Start_execution_refuses_busy_device_with_conflict()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        using var lease = fixture.Services.GetRequiredService<DeviceExecutionLockManager>().TryAcquire("emulator-5554");
        Assert.NotNull(lease);
        var body = JsonSerializer.Serialize(new { workflowPath = fixture.DemoWorkflowPath, deviceSerial = "emulator-5554" });

        using var response = await fixture.SendAsync(HttpMethod.Post, "/api/v1/executions", jsonBody: body);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal("device_busy", (await JsonAsync(response)).GetProperty("code").GetString());
        Assert.Equal(0, fixture.Engine.Calls);
    }

    [Fact]
    public async Task Cancel_execution_stops_running_execution()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        var startedEngine = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Engine.Handler = async (_, _, token) =>
        {
            startedEngine.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
            throw new InvalidOperationException("unreachable");
        };
        var body = JsonSerializer.Serialize(new { workflowPath = fixture.DemoWorkflowPath, deviceSerial = "emulator-5554" });

        string executionId;
        using (var response = await fixture.SendAsync(HttpMethod.Post, "/api/v1/executions", jsonBody: body))
        {
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            executionId = (await JsonAsync(response)).GetProperty("executionId").GetString()!;
        }
        await startedEngine.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using (var cancel = await fixture.SendAsync(HttpMethod.Post, $"/api/v1/executions/{executionId}/cancel"))
            Assert.Equal(HttpStatusCode.Accepted, cancel.StatusCode);

        await ControlApiFixture.WaitForStateAsync(fixture, executionId, "cancelled");
        var events = fixture.Services.GetRequiredService<IExecutionEventRepository>();
        var recorded = await events.GetByExecutionAsync(executionId);
        Assert.Equal(["ExecutionStarted", "ExecutionCancelled"], recorded.Select(e => e.EventType).ToArray());

        using var again = await fixture.SendAsync(HttpMethod.Post, $"/api/v1/executions/{executionId}/cancel");
        Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
        Assert.Equal("execution_terminal", (await JsonAsync(again)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Resume_is_refused_without_checkpoint_and_resumes_remaining_steps_with_one()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        var executions = fixture.Services.GetRequiredService<IExecutionRepository>();
        var checkpoints = fixture.Services.GetRequiredService<ICheckpointRepository>();
        var now = DateTimeOffset.UtcNow;
        var executionId = "interrupted-execution";
        await executions.SaveAsync(new ExecutionRecord
        {
            ExecutionId = executionId,
            WorkflowId = "demo",
            DeviceSerial = "emulator-5554",
            State = "interrupted",
            StartedAt = now,
            CreatedAt = now,
            UpdatedAt = now
        });

        using (var refused = await fixture.SendAsync(HttpMethod.Post, $"/api/v1/executions/{executionId}/resume"))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal("resume_refused", (await JsonAsync(refused)).GetProperty("code").GetString());
        }

        await checkpoints.SaveAsync(new CheckpointRecord
        {
            CheckpointId = "cp-1",
            ExecutionId = executionId,
            DeviceSerial = "emulator-5554",
            NodeId = "step1",
            VariablesJson = "{\"answer\":42}",
            LoopCountersJson = "{}",
            CompletedNodesJson = "[\"step1\"]",
            ExecutionState = "interrupted",
            StateHash = "hash-1",
            CreatedAt = now
        });

        using (var resumed = await fixture.SendAsync(HttpMethod.Post, $"/api/v1/executions/{executionId}/resume"))
            Assert.Equal(HttpStatusCode.Accepted, resumed.StatusCode);

        var finished = await ControlApiFixture.WaitForStateAsync(fixture, executionId, "succeeded");
        Assert.Equal(1, finished.GetProperty("steps").GetArrayLength());
        Assert.Equal(["step2"], fixture.Engine.StepIdsPerCall.Single());
        Assert.NotNull(fixture.Engine.LastContext);
        Assert.Contains("step1", fixture.Engine.LastContext!.CompletedNodes);
        Assert.True(fixture.Engine.LastContext.Variables.TryGetValue("answer", out var answer));
        Assert.Equal(42L, Convert.ToInt64(answer));
    }

    [Fact]
    public async Task Get_execution_unknown_returns_404()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        using var response = await fixture.SendAsync(HttpMethod.Get, "/api/v1/executions/unknown-id");
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("not_found", (await JsonAsync(response)).GetProperty("code").GetString());
    }

    [Fact]
    public async Task History_limits_are_validated()
    {
        await using var fixture = await ControlApiFixture.StartAsync();
        using var invalid = await fixture.SendAsync(HttpMethod.Get, "/api/v1/history?limit=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var tooBig = await fixture.SendAsync(HttpMethod.Get, "/api/v1/history?limit=100000");
        Assert.Equal(HttpStatusCode.BadRequest, tooBig.StatusCode);
        using var ok = await fixture.SendAsync(HttpMethod.Get, "/api/v1/history");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.Equal(0, (await JsonAsync(ok)).GetArrayLength());
    }

    [Fact]
    public async Task Schedules_can_be_listed_and_created_with_validation()
    {
        await using var fixture = await ControlApiFixture.StartAsync();

        using (var empty = await fixture.SendAsync(HttpMethod.Get, "/api/v1/schedules"))
        {
            Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
            Assert.Equal(0, (await JsonAsync(empty)).GetArrayLength());
        }

        var body = JsonSerializer.Serialize(new
        {
            name = "Nightly",
            workflowPath = fixture.DemoWorkflowPath,
            triggerType = "interval",
            triggerConfigJson = "{\"interval_minutes\":30}",
            priority = 50,
            deviceSerial = "emulator-5554"
        });
        using (var created = await fixture.SendAsync(HttpMethod.Post, "/api/v1/schedules", jsonBody: body))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var schedule = await JsonAsync(created);
            Assert.Equal("Nightly", schedule.GetProperty("name").GetString());
            Assert.NotEqual(JsonValueKind.Null, schedule.GetProperty("nextRunAt").ValueKind);
            Assert.StartsWith("sch-", schedule.GetProperty("scheduleId").GetString());
        }

        using (var duplicate = await fixture.SendAsync(HttpMethod.Post, "/api/v1/schedules", jsonBody: body))
        {
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
            Assert.Equal("schedule_name_taken", (await JsonAsync(duplicate)).GetProperty("code").GetString());
        }

        var invalid = JsonSerializer.Serialize(new
        {
            name = "Broken",
            workflowPath = fixture.DemoWorkflowPath,
            triggerType = "daily",
            triggerConfigJson = "{\"time\":\"not-a-time\"}"
        });
        using (var bad = await fixture.SendAsync(HttpMethod.Post, "/api/v1/schedules", jsonBody: invalid))
        {
            Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
            Assert.Equal("invalid_request", (await JsonAsync(bad)).GetProperty("code").GetString());
        }

        using var list = await fixture.SendAsync(HttpMethod.Get, "/api/v1/schedules");
        Assert.Equal(1, (await JsonAsync(list)).GetArrayLength());
    }
}
