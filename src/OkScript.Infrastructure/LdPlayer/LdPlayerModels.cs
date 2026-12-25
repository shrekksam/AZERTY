namespace OkScript.Infrastructure.LdPlayer;

public sealed record LdPlayerOptions
{
    public string InstallDirectory { get; init; } = @"C:\LDPlayer\LDPlayer9";
    public string? AdbExecutable { get; init; }
    public string? ConsoleExecutable { get; init; }
    public string CaptureDirectory { get; init; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "OkScriptHybrid", "Captures");
    public int ProcessTimeoutSeconds { get; init; } = 15;

    public string ResolveConsole() => ConsoleExecutable ?? Path.Combine(InstallDirectory, "ldconsole.exe");
    public string ResolveAdb() => AdbExecutable ?? Path.Combine(InstallDirectory, "adb.exe");
}

public sealed record LdPlayerInstance(
    int Index, string Title, long WindowHandle, long BindWindowHandle,
    bool AndroidStarted, int ProcessId, int VirtualBoxProcessId, string? AdbSerial = null,
    string? WindowBounds = null)
{
    public override string ToString() => $"#{Index} · {Title} · {(AndroidStarted ? "Android démarré" : "Arrêté")}" +
        $" · ADB: {AdbSerial ?? "non associé"}" + (WindowBounds is null ? "" : $" · {WindowBounds}");
}

public sealed record AdbCommandResult(int ExitCode, string StandardOutput, string StandardError)
{
    public bool Success => ExitCode == 0;
}
