using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity;

/// <summary>A way that signs in with its own program in a terminal window of its own: the Studio sees and keeps nothing of it.</summary>
public interface IAssistantTerminalSignIn
{
    /// <summary>Gets whether the last status check said: not signed in.</summary>
    bool NeedsSignIn { get; }

    /// <summary>Opens the program's own sign-in and waits until it ends.</summary>
    /// <param name="cancellationToken">Stops waiting.</param>
    /// <returns>True when the program ended well.</returns>
    Task<bool> SignInInTerminalAsync(CancellationToken cancellationToken);
}

/// <summary>R4: what Claude used, and its own sign-in.</summary>
public sealed partial class ClaudeAssistantBackend
{
    private volatile string limit = string.Empty;
    private volatile string lastUse = string.Empty;

    /// <inheritdoc/>
    public bool NeedsSignIn { get; private set; }

    /// <summary>The tokens of a result line and what they would cost through the API: "12.3k in, 800 out, ≈ $0.04 at API prices". Empty when it says nothing.</summary>
    /// <param name="result">The result message.</param>
    /// <returns>The text.</returns>
    public static string UseText(JsonObject result)
    {
        ArgumentNullException.ThrowIfNull(result);
        List<string> parts = [];
        if (result["usage"] is JsonObject usage)
        {
            double read = (Amount(usage["input_tokens"]) ?? 0) + (Amount(usage["cache_creation_input_tokens"]) ?? 0) + (Amount(usage["cache_read_input_tokens"]) ?? 0);
            double written = Amount(usage["output_tokens"]) ?? 0;
            if (read + written > 0) parts.Add(Tokens(read) + " in, " + Tokens(written) + " out");
        }

        if (Amount(result["total_cost_usd"]) is { } cost && cost > 0) parts.Add("≈ $" + cost.ToString("0.00##", CultureInfo.InvariantCulture) + " at API prices");
        return string.Join(", ", parts);

        static string Tokens(double n) => n < 1000 ? n.ToString("0", CultureInfo.InvariantCulture) : (n / 1000).ToString("0.#", CultureInfo.InvariantCulture) + "k";
    }

    /// <summary>The limit of a subscription as a rate_limit_event gives it: " · limit 40% used, resets 14:00". Empty when it says nothing worth showing.</summary>
    /// <param name="window">The rate_limit_info.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The text.</returns>
    public static string LimitText(JsonObject window, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(window);
        string status = window["status"] is JsonValue said && said.TryGetValue(out string? word) ? word ?? string.Empty : string.Empty;
        string text = status == "rejected" ? "limit reached" : status == "allowed_warning" ? "near the limit" : string.Empty;
        if (Amount(window["utilization"]) is { } used)
        {
            text = "limit " + Math.Clamp(used <= 1 ? used * 100 : used, 0, 100).ToString("0", CultureInfo.InvariantCulture) + "% used";
        }

        if (text.Length == 0) return string.Empty;
        if (Amount(window["resetsAt"]) is { } at && at is > 0 and < 1e10)
        {
            DateTimeOffset reset = DateTimeOffset.FromUnixTimeSeconds((long)at).ToOffset(now.Offset);
            text += ", resets " + reset.ToString(reset.Date == now.Date ? "HH:mm" : "ddd HH:mm", CultureInfo.InvariantCulture);
        }

        return " · " + text;
    }

    /// <inheritdoc/>
    public async Task<bool> SignInInTerminalAsync(CancellationToken cancellationToken)
    {
        string exe = Find() ?? throw new AssistantException("Claude Code is not installed.");
        // the person's own program with its own sign-in, in a console window of its own: nothing is redirected, so no code, address or token passes the Studio
        ProcessStartInfo info = new(exe) { WorkingDirectory = Path.GetTempPath(), UseShellExecute = false, CreateNoWindow = false };
        info.ArgumentList.Add("auth");
        info.ArgumentList.Add("login");
        info.Environment.Remove("CLAUDECODE");
        info.Environment.Remove("CLAUDE_CODE_ENTRYPOINT");
        try
        {
            using Process process = Process.Start(info) ?? throw new AssistantException("Claude did not start.");
            await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception exception)
        {
            throw new AssistantException("Claude could not be started: " + exception.Message);
        }
    }

    private static double? Amount(JsonNode? node) => node is JsonValue value && value.TryGetValue(out double number) && double.IsFinite(number) ? number : null;
}
