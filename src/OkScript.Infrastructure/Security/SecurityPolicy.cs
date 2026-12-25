namespace OkScript.Infrastructure.Security;

/// <summary>Kind of script or command the policy evaluates.</summary>
public enum ScriptKind
{
    /// <summary>Python task file (ok-script worker).</summary>
    PythonTask,
    /// <summary>Arbitrary code submitted through run_code: disabled by default.</summary>
    RunCode,
    /// <summary>ADB shell command validated by <see cref="CommandValidationService"/>.</summary>
    AdbShell
}

/// <summary>
/// Central security policy. Preview mode and no real tactile action are the defaults; arbitrary
/// code execution (run_code) is disabled unless explicitly allowed.
/// </summary>
public sealed record SecurityPolicy
{
    public bool PreviewMode { get; init; } = true;
    public bool AllowRealTactileActions { get; init; }
    public bool AllowArbitraryCode { get; init; }
    public int MaxScriptDurationSeconds { get; init; } = 900;
    public IReadOnlyList<string> AllowedDirectories { get; init; } = [];
    public IReadOnlyList<string> AllowedExecutables { get; init; } = ["adb.exe", "ldconsole.exe"];

    /// <summary>Real tactile execution requires leaving preview mode and an explicit authorization.</summary>
    public bool IsRealExecutionAllowed => !PreviewMode && AllowRealTactileActions;

    public void Validate()
    {
        if (MaxScriptDurationSeconds is < 1 or > 86400)
            throw new ArgumentOutOfRangeException(nameof(MaxScriptDurationSeconds), "La durée maximale d'un script doit être comprise entre 1 et 86400 secondes.");
        if (PreviewMode && AllowRealTactileActions)
            throw new InvalidOperationException("Politique incohérente : le mode aperçu interdit les actions tactiles réelles.");
    }
}

/// <summary>
/// Applies <see cref="SecurityPolicy"/> to script paths and external commands. Denials throw
/// UnauthorizedAccessException (insufficient permission) and report the reason.
/// </summary>
public sealed class ScriptExecutionPolicy
{
    private readonly SecurityPolicy _policy;
    private readonly PathValidationService _paths;
    private readonly CommandValidationService _commands;

    public ScriptExecutionPolicy(SecurityPolicy policy, PathValidationService paths, CommandValidationService commands)
    {
        _policy = policy ?? throw new ArgumentNullException(nameof(policy));
        _policy.Validate();
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _commands = commands ?? throw new ArgumentNullException(nameof(commands));
    }

    public SecurityPolicy Policy => _policy;
    public bool IsRealExecutionAllowed => _policy.IsRealExecutionAllowed;

    /// <summary>run_code (arbitrary code) is disabled by default; Python tasks and validated ADB shells are allowed.</summary>
    public bool IsScriptAllowed(ScriptKind kind) => kind switch
    {
        ScriptKind.PythonTask => true,
        ScriptKind.RunCode => _policy.AllowArbitraryCode,
        ScriptKind.AdbShell => true,
        _ => false
    };

    /// <summary>Checks the script kind and the allowed directories; returns the normalized path.</summary>
    public string EnsureScriptAllowed(string? scriptPath, ScriptKind kind)
    {
        if (!IsScriptAllowed(kind))
            throw new UnauthorizedAccessException($"Permission insuffisante : l'exécution de scripts de type '{kind}' est désactivée par la politique.");
        return _paths.EnsureAllowed(scriptPath);
    }

    public void EnsureCommandAllowed(string? executable, IReadOnlyList<string>? arguments)
        => _commands.EnsureAllowed(executable, arguments);

    public void EnsureRealExecutionAllowed()
    {
        if (!_policy.IsRealExecutionAllowed)
            throw new UnauthorizedAccessException("Permission insuffisante : exécution réelle non autorisée (mode aperçu par défaut).");
    }
}
