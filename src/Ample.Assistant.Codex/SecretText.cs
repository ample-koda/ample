using System.Text.RegularExpressions;

namespace Ample.Assistant.Codex;

/// <summary>Takes what looks like a password, a key or a token out of a text before it is kept or shown.</summary>
public static partial class SecretText
{
    /// <summary>The text with its secrets replaced.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text without them.</returns>
    public static string Redact(string text)
    {
        string redacted = Bearer().Replace(text, "Bearer [REDACTED]");
        redacted = Assignment().Replace(redacted, match =>
        {
            string value = match.Groups[2].Value, quote = value[0] is '"' or '\'' ? value[..1] : "\"";
            return match.Groups[1].Value + quote + "[REDACTED]" + quote;
        });
        return Key().Replace(redacted, "[REDACTED]");
    }

    private const string Names = "password|passwd|secret|token|api[_-]?key|access[_-]?key|client[_-]?secret|authorization";

    [GeneratedRegex("(?i)((?:\"?)(?:" + Names + ")(?:\"?)\\s*[:=]\\s*)(\"[^\"]*\"|'[^']*'|[^\\s,;]+)", RegexOptions.CultureInvariant)]
    private static partial Regex Assignment();

    [GeneratedRegex("(?i)\\bBearer\\s+[A-Za-z0-9._~+/-]+=*", RegexOptions.CultureInvariant)]
    private static partial Regex Bearer();

    [GeneratedRegex("\\b(?:gh[pousr]_[A-Za-z0-9_]{20,}|sk-[A-Za-z0-9_-]{20,})\\b", RegexOptions.CultureInvariant)]
    private static partial Regex Key();
}
