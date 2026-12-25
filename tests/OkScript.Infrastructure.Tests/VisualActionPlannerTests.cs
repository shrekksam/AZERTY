using OkScript.Application.Vision;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class VisualActionPlannerTests
{
    [Fact]
    public void TryCreateTap_UsesCenterOfHighestConfidenceMatchingDetection()
    {
        var result = new VisionAnalysisResult("screen.png", 400, 800, null,
        [new("button", .81, 10, 20, 50, 60), new("button", .93, 100, 200, 180, 260), new("icon", .99, 0, 0, 5, 5)], []);
        Assert.True(VisualActionPlanner.TryCreateTap(result, "BUTTON", .7, out var tap));
        Assert.Equal(new TapTarget("button", .93, 140, 230), tap);
    }

    [Fact]
    public void TryCreateTap_ReturnsFalseBelowThreshold()
    {
        var result = new VisionAnalysisResult("screen.png", 100, 100, null, [new("button", .6, 10, 10, 20, 20)], []);
        Assert.False(VisualActionPlanner.TryCreateTap(result, "button", .7, out _));
    }

    [Fact]
    public void TryCreateTap_ClampsCoordinatesToImageBounds()
    {
        var result = new VisionAnalysisResult("screen.png", 100, 80, null, [new("button", .9, 90, 70, 120, 100)], []);
        Assert.True(VisualActionPlanner.TryCreateTap(result, "button", .7, out var tap));
        Assert.Equal(99, tap!.X); Assert.Equal(79, tap.Y);
    }
}
