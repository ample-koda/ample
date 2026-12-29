using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Server;

/// <summary>
/// What this server allows projects to use of Codex. These are capability switches only: they say what a project MAY choose, not what it uses. A project that is set to something
/// the server no longer allows is shown as unavailable; nothing falls back to another identity or mode by itself.
/// <c>AllowOwnTools</c> keeps the tool servers, apps and plugins of the Codex account in a task (off by default, finding 79). <c>SessionsTogether</c> lets tasks on one
/// account run at the same time in place of in line; it allows a project nothing new, so both ways can be chosen over the API.
/// </summary>
internal sealed record AiPolicy(
    bool CodexEnabled,
    bool AllowServerAccount,
    bool AllowDeviceId,
    bool AllowInheritance,
    bool AllowManual,
    bool AllowAuto,
    bool AllowUnsafe,
    string? CodexPath,
    string? Model = null,
    string? Effort = null,
    bool UnsafeNoSandbox = false,
    bool AllowOwnTools = false,
    bool SessionsTogether = false)
{
    /// <summary>Gets the defaults: everything allowed.</summary>
    public static AiPolicy Default { get; } = new(true, true, true, true, true, true, true, null);

    // reading the file and replacing it take turns in this program: Windows does not replace a file that is open (AtomicFile.MoveOver waits for other programs)
    private static readonly Lock FileGate = new();

    private static string FileOf() => Path.Combine(AmpleHome.DefaultPath(), "ai-policy.json");

    /// <summary>Gets why the policy file could not be used, or null. When set, everything is switched off (see <see cref="FailClosed"/>) or the named field is off.</summary>
    public string? Error { get; init; }

    /// <summary>Serialises the read-check-write of <see cref="Update"/>, so two requests cannot both pass the check against the same old policy.</summary>
    private static readonly object Gate = new();

    private static string? lastLogged;

    /// <summary>What a file that exists but cannot be used turns into: every assistant and mode off, no sandbox bypass.</summary>
    public static AiPolicy FailClosed(string error) => new(false, false, false, false, false, false, false, null) { Error = error };

    /// <summary>Reads the policy of this server (the defaults when there is no file; everything off, with <see cref="Error"/>, when the file is there but unusable). The file is read once.</summary>
    public static AiPolicy Read()
    {
        AiPolicy p = FromFile();
        return p with { Model = p.Model ?? Environment.GetEnvironmentVariable("AMPLE_CODEX_MODEL") ?? DefaultModel, Effort = p.Effort ?? Environment.GetEnvironmentVariable("AMPLE_CODEX_EFFORT") };
    }

    /// <summary>The model that is used when nothing else is chosen (fast and affordable). <c>default</c> as the model means: let Codex choose its own.</summary>
    public const string DefaultModel = "gpt-6-luna";

    /// <summary>The model to hand to Codex, or null to let Codex use its own default.</summary>
    public string? ModelToUse => string.IsNullOrWhiteSpace(Model) || string.Equals(Model, "default", StringComparison.OrdinalIgnoreCase) ? null : Model;

    /// <summary>The reasoning effort to hand to Codex, or null for the default of the model.</summary>
    public string? EffortToUse => string.IsNullOrWhiteSpace(Effort) || string.Equals(Effort, "default", StringComparison.OrdinalIgnoreCase) ? null : Effort;

    private static AiPolicy FromFile()
    {
        string path = FileOf();
        string? text = null;
        Exception? failure = null;
        for (int attempt = 0; attempt < 3 && text is null; attempt++)
        {
            try
            {
                lock (FileGate) text = File.ReadAllText(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return Default;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failure = ex;
                Thread.Sleep(5 * (attempt + 1));
            }
        }

        if (text is null)
        {
            return Closed($"The policy file {path} cannot be read ({failure?.Message}).");
        }

        try
        {
            JsonObject o = StrictJson.Parse(text)?.AsObject() ?? throw new JsonException("the file does not hold a JSON object");
            List<string> wrong = [];
            bool Flag(string name, bool fallback)
            {
                if (!o.TryGetPropertyValue(name, out JsonNode? node))
                {
                    return fallback;
                }

                if (node is JsonValue v && v.TryGetValue(out bool b))
                {
                    return b;
                }

                wrong.Add(name);
                return false;
            }

            string? Text(string name) => o.TryGetPropertyValue(name, out JsonNode? node) && node is not null ? node.GetValue<string>() : null;
            AiPolicy policy = new(
                Flag("codexEnabled", true),
                Flag("allowServerAccount", true),
                Flag("allowDeviceId", true),
                Flag("allowInheritance", true),
                Flag("allowManual", true),
                Flag("allowAuto", true),
                Flag("allowUnsafe", true),
                Text("codexPath"),
                Text("model"),
                Text("effort"),
                Flag("unsafeNoSandbox", false),
                Flag("allowOwnTools", false),
                Flag("sessionsTogether", false));
            if (wrong.Count == 0)
            {
                return policy;
            }

            return Closed($"The policy file {path} has a value of the wrong type (a true or false is expected) in: {string.Join(", ", wrong)}. Those settings are off.", policy);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return Closed($"The policy file {path} is not valid ({ex.Message}).");
        }
    }

    private static AiPolicy Closed(string message, AiPolicy? partial = null)
    {
        string error = "AMP5466: " + message + " Everything the policy guards stays off until the file is fixed.";
        if (!string.Equals(Interlocked.Exchange(ref lastLogged, error), error, StringComparison.Ordinal))
        {
            Console.Error.WriteLine(error);
        }

        return partial is null ? FailClosed(error) : partial with { Error = error };
    }

    /// <summary>Writes the policy: a temporary file in the same folder, moved over the old file, so a reader sees the old or the new file and never half of one.</summary>
    public void Write()
    {
        Directory.CreateDirectory(AmpleHome.DefaultPath());
        lock (FileGate) AtomicFile.ReplaceText(FileOf(), ToJson().ToJsonString(new JsonSerializerOptions { WriteIndented = true }) + "\n");
    }

    /// <summary>
    /// Applies a request over the API: reads the policy, refuses to widen it and writes it, all under one lock. A policy file that is broken is never replaced (AMP5466),
    /// so the API cannot turn an unreadable file into a looser one.
    /// </summary>
    /// <param name="body">The fields of the request.</param>
    /// <returns>The policy that was written.</returns>
    public static AiPolicy Update(JsonElement body)
    {
        lock (Gate)
        {
            AiPolicy current = Read();
            if (current.Error is not null)
            {
                throw new AmpleException("AMP5466", current.Error + " The policy is not changed over the API.");
            }

            AiPolicy next = current.With(body);
            if (current.Loosening(next) is { } widened)
            {
                throw new AmpleException(
                    "AMP5459",
                    $"The setting {widened} cannot be widened over the API: a project may switch capabilities off, but allowing more (or choosing the Codex program) "
                    + $"is done by the administrator of this machine in {FilePath}.");
            }

            next.Write();
            return next;
        }
    }

    /// <summary>The policy as JSON.</summary>
    /// <summary>The path of the policy file, which only the administrator of this machine edits to allow more.</summary>
    public static string FilePath => FileOf();

    /// <summary>
    /// What a request over the API may NOT do: the page of a project can switch capabilities off, but never on, set the sandbox off or choose which program is started as Codex.
    /// Whoever holds the token of a project is not the administrator of the machine; allowing more is done in the policy file.
    /// </summary>
    public string? Loosening(AiPolicy next)
    {
        bool[] before = [CodexEnabled, AllowServerAccount, AllowDeviceId, AllowInheritance, AllowManual, AllowAuto, AllowUnsafe, UnsafeNoSandbox, AllowOwnTools];
        bool[] after =
        [
            next.CodexEnabled, next.AllowServerAccount, next.AllowDeviceId, next.AllowInheritance, next.AllowManual, next.AllowAuto, next.AllowUnsafe, next.UnsafeNoSandbox,
            next.AllowOwnTools,
        ];
        string[] names = ["codexEnabled", "allowServerAccount", "allowDeviceId", "allowInheritance", "allowManual", "allowAuto", "allowUnsafe", "unsafeNoSandbox", "allowOwnTools"];
        for (int i = 0; i < names.Length; i++)
        {
            if (after[i] && !before[i])
            {
                return names[i];
            }
        }

        return string.Equals(CodexPath, next.CodexPath, StringComparison.Ordinal) ? null : "codexPath";
    }

    public JsonObject ToJson() => new()
    {
        ["codexEnabled"] = CodexEnabled,
        ["allowServerAccount"] = AllowServerAccount,
        ["allowDeviceId"] = AllowDeviceId,
        ["allowInheritance"] = AllowInheritance,
        ["allowManual"] = AllowManual,
        ["allowAuto"] = AllowAuto,
        ["allowUnsafe"] = AllowUnsafe,
        ["codexPath"] = CodexPath,
        ["model"] = Model,
        ["effort"] = Effort,
        ["unsafeNoSandbox"] = UnsafeNoSandbox,
        ["allowOwnTools"] = AllowOwnTools,
        ["sessionsTogether"] = SessionsTogether,
    };

    /// <summary>Applies the fields of a request on top of this policy.</summary>
    public AiPolicy With(JsonElement b)
    {
        bool Flag(string name, bool current) => b.TryGetProperty(name, out JsonElement v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : current;
        string? path = b.TryGetProperty("codexPath", out JsonElement p) && p.ValueKind == JsonValueKind.String ? (p.GetString() is { Length: > 0 } s ? s : null) : CodexPath;
        return new AiPolicy(
            Flag("codexEnabled", CodexEnabled),
            Flag("allowServerAccount", AllowServerAccount),
            Flag("allowDeviceId", AllowDeviceId),
            Flag("allowInheritance", AllowInheritance),
            Flag("allowManual", AllowManual),
            Flag("allowAuto", AllowAuto),
            Flag("allowUnsafe", AllowUnsafe),
            path,
            Text(b, "model", Model),
            Text(b, "effort", Effort),
            Flag("unsafeNoSandbox", UnsafeNoSandbox),
            Flag("allowOwnTools", AllowOwnTools),
            Flag("sessionsTogether", SessionsTogether));
    }

    private static string? Text(JsonElement b, string name, string? current) => b.TryGetProperty(name, out JsonElement p) && p.ValueKind == JsonValueKind.String ? (p.GetString() is { Length: > 0 } t ? t : null) : current;

    /// <summary>Whether a project may use this assistant.</summary>
    public bool AllowsAssistant(string assistant) => assistant switch
    {
        "none" => true,
        "codex-server" => CodexEnabled && AllowServerAccount,
        "codex-device" => CodexEnabled && AllowDeviceId,
        _ => false,
    };

    /// <summary>Whether a project may use this execution mode.</summary>
    public bool AllowsMode(string mode) => mode switch { "manual" => AllowManual, "auto" => AllowAuto, "unsafe" => AllowUnsafe, _ => false };
}
