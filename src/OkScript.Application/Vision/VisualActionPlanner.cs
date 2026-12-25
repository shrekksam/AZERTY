namespace OkScript.Application.Vision;

public sealed record TapTarget(string Label, double Confidence, int X, int Y);

/// <summary>Pure and deterministic YOLO detection to Android tap-coordinate planner.</summary>
public static class VisualActionPlanner
{
    public static bool TryCreateTap(VisionAnalysisResult analysis, string targetLabel, double minimumConfidence, out TapTarget? target)
    {
        ArgumentNullException.ThrowIfNull(analysis);
        target = null;
        if (string.IsNullOrWhiteSpace(targetLabel)) throw new ArgumentException("Le libellé cible est requis.", nameof(targetLabel));
        if (analysis.Width <= 0 || analysis.Height <= 0) throw new InvalidDataException("Dimensions d'image invalides.");
        if (minimumConfidence is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(minimumConfidence));
        var match = analysis.Detections
            .Where(d => d.Label.Equals(targetLabel.Trim(), StringComparison.OrdinalIgnoreCase) &&
                        d.Confidence >= minimumConfidence && double.IsFinite(d.Confidence) &&
                        double.IsFinite(d.X1) && double.IsFinite(d.Y1) && double.IsFinite(d.X2) && double.IsFinite(d.Y2) &&
                        d.X2 > d.X1 && d.Y2 > d.Y1)
            .OrderByDescending(d => d.Confidence).FirstOrDefault();
        if (match is null) return false;
        var centerX = Math.Clamp((match.X1 + match.X2) / 2d, 0, analysis.Width - 1);
        var centerY = Math.Clamp((match.Y1 + match.Y2) / 2d, 0, analysis.Height - 1);
        target = new TapTarget(match.Label, match.Confidence, (int)Math.Round(centerX), (int)Math.Round(centerY));
        return true;
    }
}
