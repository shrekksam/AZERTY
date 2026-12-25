using OkScript.Application.Vision;
using OkScript.Infrastructure.Vision;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class VisionAnalysisServiceTests : IDisposable
{
    private readonly string _imagePath;
    private readonly string _modelPath;

    public VisionAnalysisServiceTests()
    {
        var directory = Path.Combine(Path.GetTempPath(), "okscript-vision-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        _imagePath = Path.Combine(directory, "screen.png");
        _modelPath = Path.Combine(directory, "model.pt");
        File.WriteAllBytes(_imagePath, [137, 80, 78, 71, 13, 10, 26, 10]);
        File.WriteAllBytes(_modelPath, [1, 2, 3]);
    }

    public void Dispose()
    {
        try { Directory.Delete(Path.GetDirectoryName(_imagePath)!, recursive: true); } catch { }
    }

    private static VisionAnalysisResult Observation(IReadOnlyList<VisionDetection>? detections = null, string? ocr = null) =>
        new("C:/img.png", 720, 1280, ocr, detections ?? [], []);

    private static VisionAnalysisRequest Request(string image, string model, double threshold = 0.5, string serial = "emulator-5554") =>
        new(serial, image, model, "button", threshold);

    [Fact]
    public async Task Analyze_BindsResultToDeviceSerial()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
            Task.FromResult(Observation([new VisionDetection("button", 0.9, 1, 1, 20, 20)])));

        var result = await service.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None);

        Assert.Equal("emulator-5554", result.DeviceSerial);
        Assert.Equal(0.5, result.ConfidenceThreshold);
        Assert.Single(result.Detections);
    }

    [Fact]
    public async Task Analyze_ZeroAndMultipleDetections_AreSupported()
    {
        var none = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation()));
        var many = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation(
        [
            new VisionDetection("button", 0.8, 1, 1, 20, 20),
            new VisionDetection("button", 0.95, 30, 30, 50, 50)
        ])));

        var zero = await none.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None);
        var multi = await many.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None);

        Assert.Empty(zero.Detections);
        Assert.Equal(2, multi.Detections.Count);
    }

    [Fact]
    public async Task Analyze_MissingImage_ThrowsFileNotFound()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation()));
        var request = Request(_imagePath + ".missing", _modelPath);

        await Assert.ThrowsAsync<FileNotFoundException>(() => service.AnalyzeAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task Analyze_MissingModel_ThrowsFileNotFound()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation()));
        var request = Request(_imagePath, _modelPath + ".missing");

        await Assert.ThrowsAsync<FileNotFoundException>(() => service.AnalyzeAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task Analyze_EmptySerial_IsRejected()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation()));
        var request = Request(_imagePath, _modelPath, serial: "  ");

        await Assert.ThrowsAsync<ArgumentException>(() => service.AnalyzeAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task Analyze_InvalidThreshold_IsRejected()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) => Task.FromResult(Observation()));
        var request = Request(_imagePath, _modelPath, threshold: 1.2);

        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => service.AnalyzeAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task Analyze_Timeout_RaisesTimeoutException()
    {
        var policy = new VisionTimeoutPolicy(TimeSpan.FromMilliseconds(30), TimeSpan.FromMilliseconds(30));
        var service = new McpVisionAnalysisService(async (img, ocr, yolo, model, conf, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return Observation();
        }, policy);

        await Assert.ThrowsAsync<TimeoutException>(() => service.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None));
    }

    [Fact]
    public async Task Analyze_Cancellation_IsPropagated()
    {
        var service = new McpVisionAnalysisService(async (img, ocr, yolo, model, conf, ct) =>
        {
            await Task.Delay(TimeSpan.FromSeconds(5), ct);
            return Observation();
        });
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(30));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => service.AnalyzeAsync(Request(_imagePath, _modelPath), cts.Token));
    }

    [Fact]
    public async Task Analyze_MalformedResponse_IsRejected()
    {
        var invalid = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
            Task.FromResult(new VisionAnalysisResult("C:/img.png", 0, 0, null, [], [])));
        var wrongSerial = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
            Task.FromResult(Observation() with { DeviceSerial = "other-device" }));
        var nullResponse = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
            Task.FromResult<VisionAnalysisResult>(null!));

        await Assert.ThrowsAsync<McpProtocolException>(() => invalid.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None));
        await Assert.ThrowsAsync<McpProtocolException>(() => wrongSerial.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None));
        await Assert.ThrowsAsync<McpProtocolException>(() => nullResponse.AnalyzeAsync(Request(_imagePath, _modelPath), CancellationToken.None));
    }

    [Fact]
    public async Task AnalyzeOcr_EmptyText_ReturnsNoText()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
            Task.FromResult(Observation(ocr: null)));

        var result = await service.AnalyzeOcrAsync(new OcrAnalysisRequest("emulator-5554", _imagePath), CancellationToken.None);

        Assert.Equal("emulator-5554", result.DeviceSerial);
        Assert.False(result.HasText);
        Assert.Null(result.Text);
    }

    [Fact]
    public async Task AnalyzeOcr_ReturnsTextForRequestedDevice()
    {
        var service = new McpVisionAnalysisService((img, ocr, yolo, model, conf, ct) =>
        {
            Assert.True(ocr);
            Assert.False(yolo);
            return Task.FromResult(Observation(ocr: "Etat OK"));
        });

        var result = await service.AnalyzeOcrAsync(new OcrAnalysisRequest("emulator-5556", _imagePath), CancellationToken.None);

        Assert.Equal("emulator-5556", result.DeviceSerial);
        Assert.True(result.HasText);
        Assert.Equal("Etat OK", result.Text);
    }

    [Fact]
    public async Task Mapper_RejectsMismatchedSerial()
    {
        var mapper = new VisionResponseMapper();
        var response = Observation() with { DeviceSerial = "emulator-5556" };

        Assert.Throws<McpProtocolException>(() => mapper.MapAnalysis(response, "emulator-5554", 0.5));
    }
}
