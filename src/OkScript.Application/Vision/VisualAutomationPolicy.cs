namespace OkScript.Application.Vision;

/// <summary>Bounded continuous-automation policy. Tap remains opt-in.</summary>
public sealed record VisualAutomationPolicy(
    int IntervalMilliseconds = 1500,
    int MinimumStableDetections = 2,
    int TapCooldownMilliseconds = 5000,
    int MaximumActionsPerDevice = 20,
    bool AllowTap = false,
    int MaximumParallelDevices = 2)
{
    public void Validate()
    {
        if (IntervalMilliseconds is < 500 or > 60000) throw new ArgumentOutOfRangeException(nameof(IntervalMilliseconds));
        if (MinimumStableDetections is < 1 or > 10) throw new ArgumentOutOfRangeException(nameof(MinimumStableDetections));
        if (TapCooldownMilliseconds is < 1000 or > 300000) throw new ArgumentOutOfRangeException(nameof(TapCooldownMilliseconds));
        if (MaximumActionsPerDevice is < 1 or > 1000) throw new ArgumentOutOfRangeException(nameof(MaximumActionsPerDevice));
        if (MaximumParallelDevices is < 1 or > 8) throw new ArgumentOutOfRangeException(nameof(MaximumParallelDevices));
    }
}

/// <summary>Maps screenshot pixels to Android physical input coordinates.</summary>
public static class VisualCoordinateMapper
{
    public static (int X, int Y) Map(int x, int y, int imageWidth, int imageHeight, int deviceWidth, int deviceHeight)
    {
        if (imageWidth <= 0 || imageHeight <= 0 || deviceWidth <= 0 || deviceHeight <= 0)
            throw new ArgumentOutOfRangeException(nameof(imageWidth), "Dimensions image/appareil invalides.");
        if (x < 0 || y < 0 || x >= imageWidth || y >= imageHeight)
            throw new ArgumentOutOfRangeException(nameof(x), "Coordonnées source hors image.");
        var mappedX = (int)Math.Round(x * (deviceWidth - 1d) / Math.Max(1, imageWidth - 1));
        var mappedY = (int)Math.Round(y * (deviceHeight - 1d) / Math.Max(1, imageHeight - 1));
        return (Math.Clamp(mappedX, 0, deviceWidth - 1), Math.Clamp(mappedY, 0, deviceHeight - 1));
    }
}
