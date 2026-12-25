using System.Security.Cryptography;

namespace OkScript.Infrastructure.Security;

/// <summary>Protects and unprotects secret bytes (for example with local Windows DPAPI).</summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plaintext);
    byte[] Unprotect(byte[] protectedData);
}

/// <summary>
/// Windows DPAPI protector (current user scope, optional application entropy). Tampered data or
/// a different entropy fails with CryptographicException; no secret leaves the machine.
/// </summary>
public sealed class DpapiSecretProtector : ISecretProtector
{
    private readonly byte[]? _entropy;

    public DpapiSecretProtector(byte[]? entropy = null)
        => _entropy = entropy is { Length: > 0 } ? [.. entropy] : null;

    public byte[] Protect(byte[] plaintext)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        if (plaintext.Length == 0) throw new ArgumentException("Le secret a proteger est vide.", nameof(plaintext));
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI est disponible uniquement sous Windows.");
        return ProtectedData.Protect(plaintext, _entropy, DataProtectionScope.CurrentUser);
    }

    public byte[] Unprotect(byte[] protectedData)
    {
        ArgumentNullException.ThrowIfNull(protectedData);
        if (protectedData.Length == 0) throw new CryptographicException("Donnees protegees vides.");
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("DPAPI est disponible uniquement sous Windows.");
        return ProtectedData.Unprotect(protectedData, _entropy, DataProtectionScope.CurrentUser);
    }
}
