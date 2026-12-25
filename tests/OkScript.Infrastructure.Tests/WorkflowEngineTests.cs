using OkScript.Application.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class WorkflowEngineTests
{
    [Fact]
    public async Task ExecutesStepsSequentiallyAndReportsSuccess()
    {
        var worker = new FakeWorker();
        var engine = new WorkflowEngine(new WorkerManager([worker]));
        var definition = Def(Step("one"), Step("two"));

        var result = await engine.ExecuteAsync(definition);

        Assert.Equal("succeeded", result.State);
        Assert.Equal(new[] { "one", "two" }, worker.Executed);
        Assert.Equal(2, result.Steps.Count);
    }

    [Fact]
    public async Task RetriesFailedStepWithinConfiguredLimit()
    {
        var worker = new FakeWorker(failFirst: true);
        var engine = new WorkflowEngine(new WorkerManager([worker]));

        var result = await engine.ExecuteAsync(Def(Step("retry", retries: 1)));

        Assert.Equal("succeeded", result.State);
        Assert.Equal(2, result.Steps[0].Attempts);
    }

    [Fact]
    public async Task StopsAfterFailureUnlessContinueOnErrorIsSet()
    {
        var worker = new FakeWorker(alwaysFail: true);
        var engine = new WorkflowEngine(new WorkerManager([worker]));

        var result = await engine.ExecuteAsync(Def(Step("bad"), Step("not-run")));

        Assert.Equal("failed", result.State);
        Assert.Single(result.Steps);
    }

    [Fact]
    public void RejectsParallelismAboveSafetyLimit()
    {
        var definition = Def(Step("one")) with { MaxParallelism = 9 };
        Assert.Throws<InvalidDataException>(() => WorkflowDefinitionLoader.Validate(definition));
    }

    private static WorkflowDefinition Def(params WorkflowStep[] steps) =>
        new() { Name = "test", MaxParallelism = 1, Steps = steps };

    private static WorkflowStep Step(string id, int retries = 0) =>
        new() { Id = id, File = $"C:\\tasks\\{id}.py", Retries = retries };

    private sealed class FakeWorker(bool failFirst = false, bool alwaysFail = false) : IWorkflowWorker
    {
        private int _calls;
        public string Name => "okscript-task";
        public List<string> Executed { get; } = [];
        public Task<WorkerExecutionResult> ExecuteAsync(WorkflowStep step, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Executed.Add(step.Id);
            _calls++;
            var failed = alwaysFail || (failFirst && _calls == 1);
            return Task.FromResult(new WorkerExecutionResult(!failed, $"run-{_calls}", failed ? "synthetic failure" : null));
        }
    }
}
