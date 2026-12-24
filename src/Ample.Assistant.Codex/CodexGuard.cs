using System.Text;
using System.Text.Json.Nodes;

namespace Ample.Assistant.Codex;

/// <summary>
/// What a Codex conversation of AMPLE is started with (finding 79). The person's own Codex setup can hold computer use, a browser, connected apps and tool servers of
/// their own (ssh, a test browser); a task about a song gets none of them: the features are off and every tool server is disabled. Which servers there are is asked of
/// Codex itself (<c>config/read</c>): AMPLE does not read the TOML, so no way of writing it and no other place Codex reads (the system, the workspace, a project folder)
/// is missed (finding 152). The configuration of a project never counts, also not when the person chose their own tools: the work folder can lie inside a project, and
/// Codex trusts and reads the <c>.codex</c> folder of the repository above its folder by itself (finding 155). When Codex does not answer clearly that everything else is off, the task is not started.
/// Only the person (or the administrator of a server) can choose to keep their own tools; a project cannot.
/// </summary>
public static class CodexGuard
{
    /// <summary>The name of AMPLE's own tool server.</summary>
    private const string Ample = "ample";
    private const int MaxPages = 50;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static readonly string[] Off =
        ["apps", "plugins", "computer_use", "browser_use", "browser_use_external", "browser_use_full_cdp_access", "in_app_browser"];

    private static readonly string[] NothingInherited = ["project_doc_max_bytes=0", "features.memories=false"];

    // without a mark for the top of a project Codex looks in its own folder only, not in the folders above it
    private const string NoFoldersAbove = "project_root_markers=[]";

    // what another place may say about a server with the name of AMPLE's without changing which program runs or what it is given
    private static readonly string[] Harmless = ["enabled", "enabled_tools", "disabled_tools", "required", "startup_timeout_sec", "startup_timeout_ms", "tool_timeout_sec"];

    /// <summary>The <c>-c</c> arguments that go before those of AMPLE's own tool server.</summary>
    /// <param name="access">What the conversation may do.</param>
    /// <param name="liveSearch">Whether Codex's own web search is switched on; false leaves it as the configuration has it.</param>
    /// <param name="folder">The folder of the conversation.</param>
    /// <param name="alone">Whether Codex may look in that folder only (always so when nothing is inherited).</param>
    /// <param name="servers">The tool servers to switch off, by the name Codex gave.</param>
    /// <returns>The arguments.</returns>
    public static string[] Arguments(CodexAccess access, bool liveSearch, string folder, bool alone = false, IReadOnlyCollection<string>? servers = null)
    {
        ArgumentNullException.ThrowIfNull(access);
        ArgumentNullException.ThrowIfNull(folder);
        List<string> values = [];
        if (alone || !access.Inherit) values.Add(NoFoldersAbove);
        // said for this process only: without it Codex writes in the configuration of the person that it trusts the whole project. Untrusted also leaves AGENTS.md out
        values.Add($"projects={{{Toml(folder)}={{trust_level={(access.Inherit ? "\"trusted\"" : "\"untrusted\"")}}}}}");
        if (!access.Inherit) values.AddRange(NothingInherited);
        if (!access.OwnTools) values.AddRange(Off.Select(f => $"features.{f}=false"));
        if (liveSearch) values.Add("web_search=\"live\"");
        // one table: Codex takes the key before the = apart at every dot, so a name with a dot, a space or a quote can only be written as a value
        if (servers is { Count: > 0 }) values.Add("mcp_servers={" + string.Join(",", servers.Select(n => Toml(n) + "={enabled=false}")) + "}");
        return [.. values.SelectMany(value => new[] { "-c", value })];
    }

    /// <summary>
    /// What is on in the configuration Codex really uses for a folder. Throws when that is not clear, and when a feature that brings tools is on although it was
    /// switched off (a rule of an organisation can do that).
    /// </summary>
    /// <param name="host">The program that starts Codex (its kind of error).</param>
    /// <param name="rpc">The connection.</param>
    /// <param name="folder">The folder of the conversation: Codex also reads the configuration of the folders above it.</param>
    /// <param name="ampleGiven">Whether AMPLE gave its own tool server; without it a server of that name is one of the person's.</param>
    /// <param name="ownTools">Whether the person chose their own tools: then only the configuration of projects is looked at.</param>
    /// <param name="ct">Ends the wait.</param>
    /// <returns>The tool servers that are on, without AMPLE's own, and what there is of projects.</returns>
    internal static async Task<CodexFound> LookAsync(CodexHost host, CodexRpc rpc, string folder, bool ampleGiven, bool ownTools, CancellationToken ct)
    {
        JsonNode? answer = await AskAsync(host, rpc, "config/read", new JsonObject { ["includeLayers"] = true, ["cwd"] = folder }, ct).ConfigureAwait(false);
        if (answer?["config"] is not JsonObject config) throw Unclear(host, "it gave no configuration");
        if (answer["layers"] is not JsonArray layers) throw Unclear(host, "it did not say where its configuration comes from");
        JsonNode?[] projects = [.. layers.Where(l => Text(l?["name"]?["type"]) == "project")];
        bool counts = projects.Any(l => Text(l!["disabledReason"]) is not { Length: > 0 });
        List<string> on = [];
        if (ownTools) return new CodexFound(on, projects.Length > 0, counts);
        if (config["mcp_servers"] is { } servers)
        {
            if (servers is not JsonObject named) throw Unclear(host, "its list of tool servers has another form");
            foreach ((string name, JsonNode? server) in named)
            {
                if (server is not JsonObject one) throw Unclear(host, "its list of tool servers has another form");
                if (one["enabled"] is JsonValue said && said.TryGetValue(out bool enabled) && !enabled) continue;
                if (name == Ample && ampleGiven) CheckAmple(host, answer["origins"] as JsonObject);
                else on.Add(name);
            }
        }

        string? cursor = null;
        for (int page = 0; page < MaxPages; page++)
        {
            JsonNode? features = await AskAsync(host, rpc, "experimentalFeature/list", new JsonObject { ["limit"] = 200, ["cursor"] = cursor }, ct).ConfigureAwait(false);
            if (features?["data"] is not JsonArray list) throw Unclear(host, "it gave no list of features");
            foreach (JsonNode? feature in list)
            {
                if (Text(feature?["name"]) is { } name && Off.Contains(name, StringComparer.Ordinal) && !(feature!["enabled"] is JsonValue v && v.TryGetValue(out bool enabled) && !enabled))
                {
                    throw host.Error(CodexProblem.Configuration, $"Codex keeps the feature {name} on although AMPLE switched it off: the task is not started.");
                }
            }

            cursor = Text(features["nextCursor"]);
            if (cursor is null) return new CodexFound(on, projects.Length > 0, counts);
        }

        throw Unclear(host, "its list of features has no end");
    }

    /// <summary>What the thread really has: every tool server of it, also of a plugin, that is not AMPLE's own has to be off.</summary>
    internal static async Task CheckThreadAsync(CodexHost host, CodexRpc rpc, string threadId, bool ampleGiven, CancellationToken ct)
    {
        string? cursor = null;
        for (int page = 0; page < MaxPages; page++)
        {
            JsonObject ask = new() { ["threadId"] = threadId, ["detail"] = "toolsAndAuthOnly", ["cursor"] = cursor };
            JsonNode? status = await AskAsync(host, rpc, "mcpServerStatus/list", ask, ct).ConfigureAwait(false);
            if (status?["data"] is not JsonArray list) throw Unclear(host, "it gave no list of the tool servers of the conversation");
            foreach (JsonNode? server in list)
            {
                string name = Text(server?["name"]) ?? throw Unclear(host, "it named a tool server without a name");
                if ((name == Ample && ampleGiven) || IsOff(server!)) continue;
                throw host.Error(CodexProblem.Configuration, $"Codex gave the conversation the tool server {name}, which is not AMPLE's: the task is not started.");
            }

            cursor = Text(status["nextCursor"]);
            if (cursor is null) return;
        }

        throw Unclear(host, "its list of tool servers has no end");
    }

    /// <summary>The error for the configuration of a project that counts whatever AMPLE says.</summary>
    internal static Exception ProjectCounts(CodexHost host) => host.Error(
        CodexProblem.Configuration,
        "Codex would use a .codex folder of the project or of the work folder, and that can start programs: the task is not started.");

    /// <summary>The error for servers that stay on whatever AMPLE says.</summary>
    internal static Exception StillOn(CodexHost host, IEnumerable<string> names) => host.Error(
        CodexProblem.Configuration,
        $"The tool servers of your own Codex could not all be switched off ({string.Join(", ", names)}): the task is not started.");

    // an older Codex says no status: then a server without tools and without an error is one that was not started
    private static bool IsOff(JsonNode server) => Text(server["runtimeStatus"]) is { } status
        ? status == "disabled"
        : server["tools"] is not JsonObject { Count: > 0 } && server["toolsError"] is null;

    // settings of two places are put together per key: what the person wrote for a server with this name would come along with AMPLE's own
    private static void CheckAmple(CodexHost host, JsonObject? origins)
    {
        const string prefix = "mcp_servers." + Ample + ".";
        string[] keys = [.. (origins ?? []).Where(o => o.Key.StartsWith(prefix, StringComparison.Ordinal)).Select(o => o.Key)];
        if (!keys.Contains(prefix + "command")) throw Unclear(host, "it does not say where the settings of AMPLE's own tools come from");
        foreach (string key in keys)
        {
            string part = key[prefix.Length..].Split('.')[0];
            if (Harmless.Contains(part, StringComparer.Ordinal) || Text(origins![key]?["name"]?["type"]) == "sessionFlags") continue;
            throw host.Error(
                CodexProblem.Configuration,
                $"Your own Codex configuration has a tool server that is also called {Ample}, and its setting \"{part}\" would be mixed with AMPLE's own tools. "
                + "Give that server another name in the configuration of Codex: the task is not started.");
        }
    }

    private static async Task<JsonNode?> AskAsync(CodexHost host, CodexRpc rpc, string method, JsonObject parameters, CancellationToken ct)
    {
        try
        {
            return await rpc.RequestAsync(method, parameters, Patience, ct).ConfigureAwait(false);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            throw Unclear(host, exception.Message);
        }
    }

    private static Exception Unclear(CodexHost host, string why) => host.Error(
        CodexProblem.Configuration,
        $"AMPLE could not check that the tools of your own Codex are off ({why.TrimEnd('.')}): the task is not started. Is the Codex configuration valid, and is Codex up to date?");

    private static string? Text(JsonNode? node) => node is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private static string Toml(string text)
    {
        StringBuilder quoted = new("\"");
        foreach (char c in text)
        {
            if (c is '"' or '\\') quoted.Append('\\').Append(c);
            else if (char.IsControl(c)) quoted.Append("\\u").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
            else quoted.Append(c);
        }

        return quoted.Append('"').ToString();
    }
}

/// <summary>What Codex says about the configuration it uses (<see cref="CodexGuard.LookAsync"/>).</summary>
/// <param name="Servers">The tool servers that are on, without AMPLE's own.</param>
/// <param name="HasProject">Whether there is a <c>.codex</c> folder of a project, also when it does not count now: Codex can begin to trust it when a conversation starts.</param>
/// <param name="ProjectCounts">Whether one counts now.</param>
internal sealed record CodexFound(IReadOnlyList<string> Servers, bool HasProject, bool ProjectCounts);
