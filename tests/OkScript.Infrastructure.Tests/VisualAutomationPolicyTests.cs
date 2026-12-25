using OkScript.Application.Vision;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class VisualAutomationPolicyTests
{
    [Fact] public void DefaultPolicyIsSafeAndBounded()
    {
        var policy = new VisualAutomationPolicy(); policy.Validate();
        Assert.False(policy.AllowTap); Assert.Equal(20, policy.MaximumActionsPerDevice);
        Assert.Equal(2, policy.MinimumStableDetections);
    }
    [Theory]
    [InlineData(0, 2)] [InlineData(99, 0)] [InlineData(50, 99)]
    public void MapperScalesAndClampsToPhysicalDisplay(int x, int y)
    {
        var mapped = VisualCoordinateMapper.Map(x, y, 100, 100, 200, 300);
        Assert.InRange(mapped.X, 0, 199); Assert.InRange(mapped.Y, 0, 299);
    }
    [Fact] public void MapperRejectsCoordinatesOutsideScreenshot()
        => Assert.Throws<ArgumentOutOfRangeException>(() => VisualCoordinateMapper.Map(100, 0, 100, 100, 100, 100));
    [Fact] public void PolicyRejectsUnboundedFastPolling()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new VisualAutomationPolicy(100).Validate());
}
