namespace OkScript.Infrastructure.Security;

public sealed record CommandValidationResult(bool IsAllowed, string? Reason)
{
    public static CommandValidationResult Allow() => new(true, null);
    public static CommandValidationResult Deny(string reason) => new(false, reason);
}

/// <summary>
/// Validates external commands before execution: executable allow-list, no shell metacharacters,
/// explicit ADB serial (-s &lt;serial&gt;) and a list of forbidden shell commands.
/// </summary>
public sealed class CommandValidationService
{
    public static readonly IReadOnlyList<string> DefaultAllowedExecutables = ["adb.exe", "adb", "ldconsole.exe", "ldconsole"];

    private static readonly string[] ForbiddenCharacters = [";", "|", "&", "`", "$(", ">", "<", "\n", "\r", "\0"];

    private static readonly string[] ForbiddenCommands =
    [
        "rm", "reboot", "shutdown", "format", "mkfs", "dd", "su", "sudo", "chmod", "chown",
        "mount", "umount", "wipe", "pm uninstall", "pm clear", "settings put", "setprop"
    ];

    private readonly HashSet<string> _allowedExecutables;

    public CommandValidationService(IEnumerable<string>? allowedExecutables = null)
    {
        var allowed = allowedExecutables ?? DefaultAllowedExecutables;
        _allowedExecutables = new HashSet<string>(
            allowed.Where(e => !string.IsNullOrWhiteSpace(e)).Select(e => Path.GetFileName(e.Trim())).Where(n => !string.IsNullOrWhiteSpace(n))!,
            StringComparer.OrdinalIgnoreCase);
        if (_allowedExecutables.Count == 0)
            throw new ArgumentException("Au moins un exécutable autorisé est requis.", nameof(allowedExecutables));
    }

    public CommandValidationResult Validate(string? executable, IReadOnlyList<string>? arguments)
    {
        if (string.IsNullOrWhiteSpace(executable))
            return CommandValidationResult.Deny("Exécutable manquant.");
        var name = Path.GetFileName(executable.Trim().Trim('"'));
        if (string.IsNullOrWhiteSpace(name) || !_allowedExecutables.Contains(name))
            return CommandValidationResult.Deny($"Exécutable non autorisé : {name}.");
        if (arguments is null)
            return CommandValidationResult.Deny("Arguments manquants.");

        foreach (var argument in arguments)
        {
            if (argument is null)
                return CommandValidationResult.Deny("Argument nul refusé.");
            foreach (var token in ForbiddenCharacters)
            {
                if (argument.Contains(token, StringComparison.Ordinal))
                    return CommandValidationResult.Deny("Caractère de shell interdit dans un argument.");
            }
        }

        if (name.Equals("adb.exe", StringComparison.OrdinalIgnoreCase) || name.Equals("adb", StringComparison.OrdinalIgnoreCase))
        {
            var serialIndex = -1;
            for (var i = 0; i < arguments.Count - 1; i++)
            {
                if (string.Equals(arguments[i], "-s", StringComparison.Ordinal)) { serialIndex = i; break; }
            }
            if (serialIndex < 0 || string.IsNullOrWhiteSpace(arguments[serialIndex + 1]) || arguments[serialIndex + 1].StartsWith('-'))
                return CommandValidationResult.Deny("Commande adb sans serial explicite (-s <serial>).");
        }

        var normalized = " " + string.Join(" ", arguments).ToLowerInvariant().Replace('\t', ' ') + " ";
        foreach (var forbidden in ForbiddenCommands)
        {
            if (normalized.Contains(" " + forbidden + " ", StringComparison.Ordinal))
                return CommandValidationResult.Deny($"Commande interdite : {forbidden}.");
        }

        return CommandValidationResult.Allow();
    }

    /// <summary>Throws UnauthorizedAccessException when the command is not allowed.</summary>
    public void EnsureAllowed(string? executable, IReadOnlyList<string>? arguments)
    {
        var result = Validate(executable, arguments);
        if (!result.IsAllowed)
            throw new UnauthorizedAccessException(result.Reason ?? "Commande refusée par la politique.");
    }
}
