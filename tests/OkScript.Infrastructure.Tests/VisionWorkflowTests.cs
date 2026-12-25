using OkScript.Application.Workflows;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class VisionWorkflowTests
{
    [Fact]
    public void Validate_AcceptsVisionWorker()
    {
        var definition = new WorkflowDefinition
        {
            Name = "vision",
            Steps = [new WorkflowStep { Id = "inspect", Worker = "vision-analyze", File = "screen.png" }]
        };
        WorkflowDefinitionLoader.Validate(definition);
    }

    [Fact]
    public void Validate_RejectsUnknownWorker()
    {
        var definition = new WorkflowDefinition
        {
            Name = "bad",
            Steps = [new WorkflowStep { Id = "inspect", Worker = "unknown", File = "screen.png" }]
        };
        Assert.Throws<InvalidDataException>(() => WorkflowDefinitionLoader.Validate(definition));
    }
}
