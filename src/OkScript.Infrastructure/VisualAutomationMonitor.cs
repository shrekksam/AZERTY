using OkScript.Application.Vision;
using OkScript.Infrastructure.LdPlayer;

namespace OkScript.Infrastructure;

public sealed record VisualMonitorEvent(string DeviceSerial, string State, int Cycle, int Actions,
    string? DetectionLabel, double? Confidence, int? TapX, int? TapY, string ImagePath, string Detail);

/// <summary>Continuous per-device capture/analyse loop with stability, cooldown and action caps.</summary>
public sealed class VisualAutomationMonitor(
    AdbBinaryCaptureService capture, VisionService vision, AdbInputService input,
    AdbDisplayMetricsService displayMetrics)
{
    private readonly AdbBinaryCaptureService _capture = capture;
    private readonly VisionService _vision = vision;
    private readonly AdbInputService _input = input;
    private readonly AdbDisplayMetricsService _display = displayMetrics;

    public async Task<IReadOnlyList<VisualMonitorEvent>> RunAsync(
        IReadOnlyList<string> serials, string modelPath, string targetLabel, double minimumConfidence,
        VisualAutomationPolicy policy, IProgress<VisualMonitorEvent>? progress = null,
        CancellationToken cancellationToken = default,
        IReadOnlyDictionary<string, CancellationToken>? deviceCancellationTokens = null)
    {
        ArgumentNullException.ThrowIfNull(serials); ArgumentNullException.ThrowIfNull(policy); policy.Validate();
        if (serials.Count == 0 || serials.Any(string.IsNullOrWhiteSpace) || serials.Distinct(StringComparer.OrdinalIgnoreCase).Count() != serials.Count)
            throw new ArgumentException("La liste des serials doit être non vide, unique et explicite.", nameof(serials));
        if (!Path.IsPathFullyQualified(modelPath) || !File.Exists(modelPath)) throw new FileNotFoundException("Modèle YOLO local introuvable.", modelPath);
        if (string.IsNullOrWhiteSpace(targetLabel)) throw new ArgumentException("Classe cible requise.", nameof(targetLabel));
        if (minimumConfidence is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(minimumConfidence));

        var all = new System.Collections.Concurrent.ConcurrentQueue<VisualMonitorEvent>();
        using var parallel = new SemaphoreSlim(policy.MaximumParallelDevices, policy.MaximumParallelDevices);
        var tasks = serials.Select(async serial =>
        {
            var deviceToken = deviceCancellationTokens is not null && deviceCancellationTokens.TryGetValue(serial, out var supplied)
                ? supplied : CancellationToken.None;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deviceToken);
            var acquired = false;
            try
            {
                await parallel.WaitAsync(linked.Token).ConfigureAwait(false);
                acquired = true;
                await RunDeviceAsync(serial, modelPath, targetLabel.Trim(), minimumConfidence, policy, all, progress, linked.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { throw; }
            catch (OperationCanceledException) when (deviceToken.IsCancellationRequested)
            {
                var stopped = new VisualMonitorEvent(serial, "cancelled", 0, 0, null, null, null, null, "", "Arrêt individuel demandé.");
                AddBounded(all, stopped); progress?.Report(stopped);
            }
            catch (Exception ex)
            {
                var failed = new VisualMonitorEvent(serial, "failed", 0, 0, null, null, null, null, "", ex.Message);
                AddBounded(all, failed); progress?.Report(failed);
            }
            finally { if (acquired) parallel.Release(); }
        }).ToArray();
        await Task.WhenAll(tasks).ConfigureAwait(false);
        return all.OrderBy(x => x.DeviceSerial, StringComparer.OrdinalIgnoreCase).ThenBy(x => x.Cycle).ToArray();
    }

    private async Task RunDeviceAsync(string serial, string model, string label, double confidence, VisualAutomationPolicy policy,
        System.Collections.Concurrent.ConcurrentQueue<VisualMonitorEvent> all, IProgress<VisualMonitorEvent>? progress, CancellationToken token)
    {
        var display = await _display.GetAsync(serial, token).ConfigureAwait(false);
        var stable = 0; var actions = 0; var cycle = 0; var previousSignature = ""; var lastTap = DateTimeOffset.MinValue;
        while (!token.IsCancellationRequested && actions < policy.MaximumActionsPerDevice)
        {
            cycle++;
            var image = await _capture.CaptureAsync(serial, token).ConfigureAwait(false);
            VisionAnalysisResult analysis = await _vision.AnalyzeImageAsync(image, enableOcr: false, enableYolo: true,
                modelPath: model, confidence: confidence, cancellationToken: token).ConfigureAwait(false);
            if (analysis.Width <= 0 || analysis.Height <= 0) throw new InvalidDataException("Dimensions de capture YOLO invalides.");
            if (!VisualActionPlanner.TryCreateTap(analysis, label, confidence, out var tap))
            {
                stable = 0; previousSignature = "";
                Publish(new(serial, "no-match", cycle, actions, null, null, null, null, image, "Aucune détection correspondante."));
            }
            else
            {
                var signature = $"{tap!.Label.ToUpperInvariant()}:{tap.X / 8}:{tap.Y / 8}";
                stable = signature == previousSignature ? stable + 1 : 1;
                previousSignature = signature;
                var mapped = VisualCoordinateMapper.Map(tap.X, tap.Y, analysis.Width, analysis.Height, display.Width, display.Height);
                var decision = VisualDecisionEngine.Evaluate(new VisualDecisionContext(
                    HasMatch: true, TapAllowed: policy.AllowTap, StableDetections: stable,
                    RequiredStableDetections: policy.MinimumStableDetections,
                    CooldownElapsed: DateTimeOffset.UtcNow - lastTap >= TimeSpan.FromMilliseconds(policy.TapCooldownMilliseconds),
                    ActionsSent: actions, MaximumActions: policy.MaximumActionsPerDevice));
                if (decision.Action == VisualDecisionAction.Tap)
                {
                    var result = await _input.TapAsync(serial, mapped.X, mapped.Y, token).ConfigureAwait(false);
                    if (!result.Success) throw new InvalidOperationException("Tap ADB refusé : " + result.StandardError);
                    actions++; lastTap = DateTimeOffset.UtcNow;
                    Publish(new(serial, "tapped", cycle, actions, tap.Label, tap.Confidence, mapped.X, mapped.Y, image,
                        $"Action {actions}/{policy.MaximumActionsPerDevice}; calibration {analysis.Width}x{analysis.Height} → {display.Width}x{display.Height}."));
                }
                else
                {
                    var state = decision.Action switch
                    {
                        VisualDecisionAction.PreviewOnly => "preview",
                        VisualDecisionAction.WaitForStability => "stable-wait",
                        VisualDecisionAction.WaitForCooldown => "cooldown",
                        VisualDecisionAction.StopAtActionLimit => "limit-reached",
                        _ => "waiting"
                    };
                    Publish(new(serial, state, cycle, actions, tap.Label, tap.Confidence, mapped.X, mapped.Y, image, decision.Reason));
                }
            }
            await Task.Delay(policy.IntervalMilliseconds, token).ConfigureAwait(false);
        }
        Publish(new(serial, token.IsCancellationRequested ? "cancelled" : "limit-reached", cycle, actions,
            null, null, null, null, "", token.IsCancellationRequested ? "Surveillance annulée." : "Plafond d'actions atteint."));

        void Publish(VisualMonitorEvent value) { AddBounded(all, value); progress?.Report(value); }
    }

    private static void AddBounded(System.Collections.Concurrent.ConcurrentQueue<VisualMonitorEvent> queue, VisualMonitorEvent value)
    {
        queue.Enqueue(value);
        while (queue.Count > 5000) queue.TryDequeue(out _);
    }
}
