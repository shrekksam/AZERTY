using System.Text.RegularExpressions;

namespace OkScript.Infrastructure.Security;

/// <summary>Masks secrets in text before it is logged or displayed.</summary>
public interface ISensitiveDataRedactor
{
    string Redact(string input);
}

/// <summary>Masks bearer tokens, token/password/secret assignments, JSON secret fields and exception text.</summary>
public sealed class SensitiveDataRedactor : ISensitiveDataRedactor
{
    public const string Mask = "[REDACTED]";

    private static readonly Regex Bearer = new(@"(?i)\b(Bearer\s+)[A-Za-z0-9._~+/-]+=*", RegexOptions.Compiled);

    private static readonly Regex Assignment = new(
        @"(?i)\b(token|access_token|refresh_token|api_key|apikey|secret|client_secret|password|passwd|pwd|authorization)(\s*[=:]\s*)(""[^""]*""|'[^']*'|[^\s,;""'}]+)",
        RegexOptions.Compiled);

    private static readonly Regex JsonField = new(
        @"(?i)(""(?:token|access_token|refresh_token|api_key|secret|client_secret|password)"":\s*"")[^""]*("")",
        RegexOptions.Compiled);

    private static readonly Regex UrlCredentials = new(@"(?i)([a-z][a-z0-9+.-]*://[^/\s:@]+:)[^@\s/]+(@)", RegexOptions.Compiled);

    public string Redact(string input)
    {
        if (string.IsNullOrEmpty(input)) return input ?? string.Empty;
        var result = Bearer.Replace(input, "$1" + Mask);
        result = JsonField.Replace(result, "$1" + Mask + "$2");
        result = Assignment.Replace(result, m =>
        {
            var value = m.Groups[3].Value;
            // Keep the quotes of a quoted value so the text stays readable.
            if (value.Length >= 2 && ((value[0] == '"' && value[^1] == '"') || (value[0] == '\'' && value[^1] == '\'')))
                return m.Groups[1].Value + m.Groups[2].Value + value[0] + Mask + value[^1];
            return m.Groups[1].Value + m.Groups[2].Value + Mask;
        });
        result = UrlCredentials.Replace(result, "$1" + Mask + "$2");
        return result;
    }

    /// <summary>Redacts the full exception text (type, message and stack trace) before logging it.</summary>
    public string RedactException(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return Redact(exception.ToString());
    }
}
