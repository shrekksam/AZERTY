using OkScript.Application.Diagnostics;
using OkScript.Infrastructure.Diagnostics;
using Xunit;

namespace OkScript.Infrastructure.Tests;

public sealed class DiagnosticsTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "okscript-tests", Guid.NewGuid().ToString("N"));
    [Fact]
    public void Logger_RedactsBearerAndTokenAssignments()
    {
        var logger = new DiagnosticLogger(_directory);
        logger.Write(DiagnosticLevel.Warning, "test", "Authorization: Bearer abc.def token=secret-value");
        var text = File.ReadAllText(logger.CurrentLogPath);
        Assert.DoesNotContain("abc.def", text); Assert.DoesNotContain("secret-value", text);
        Assert.Contains("[REDACTED]", text);
    }
    [Fact]
    public void Logger_ReadsMostRecentEntriesFirst()
    {
        var logger = new DiagnosticLogger(_directory);
        logger.Write(DiagnosticLevel.Information, "test", "first");
        logger.Write(DiagnosticLevel.Error, "test", "second");
        Assert.Equal("second", Assert.Single(logger.ReadRecent(1)).Message);
    }
    [Fact]
    public void RetryPolicy_UsesBoundedExponentialBackoff()
    {
        var policy = new ConnectionRetryPolicy(4, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        Assert.Equal(1, policy.GetDelay(1).TotalSeconds);
        Assert.Equal(2, policy.GetDelay(2).TotalSeconds);
        Assert.Equal(3, policy.GetDelay(3).TotalSeconds);
        Assert.Equal(3, policy.GetDelay(4).TotalSeconds);
    }
    public void Dispose() { if (Directory.Exists(_directory)) Directory.Delete(_directory, true); }
}
