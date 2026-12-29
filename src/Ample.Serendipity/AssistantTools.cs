using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Ample.Audio.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The AMPLE tools of the assistant (plan/native-studio-assistant.md R1): a small MCP server (JSON-RPC lines over standard input and output) that the Studio itself offers to
/// Codex, started as <c>Ample.Serendipity.exe --mcp &lt;copy of the project&gt;</c>. It is read-only: <c>ample_check</c> parses a file of the copy and lists its problems,
/// <c>ample_block_types</c> looks up the block types and their parameters from the spec, <c>ample_docs</c> lists, reads and searches the reference documents.
/// A path from Codex is resolved with <see cref="ProjectPath"/> inside the copy, a document is found by comparing names with the files of the docs folder (never joined), and every answer is capped.
/// </summary>
public sealed partial class AssistantTools
{
    /// <summary>The longest answer of a tool (characters).</summary>
    public const int MaxAnswer = 60000;

    private const string Protocol = "2024-11-05";
    private readonly string root;
    private readonly string ampleRoot;
    private readonly SpecData spec;
    private readonly string? assetRoot;

    /// <summary>Makes the tools for a copy of a project.</summary>
    /// <param name="copyRoot">The copy the assistant works in.</param>
    /// <param name="ampleRoot">The AMPLE folder with spec/ and docs/.</param>
    /// <param name="projectRoot">The real project, only to read audio files from for a build; or null.</param>
    public AssistantTools(string copyRoot, string ampleRoot, string? projectRoot = null)
    {
        assetRoot = projectRoot is null ? null : Path.GetFullPath(projectRoot);
        root = Path.GetFullPath(copyRoot);
        this.ampleRoot = Path.GetFullPath(ampleRoot);
        spec = SpecRoot.At(this.ampleRoot).LoadSpecData();
    }

    /// <summary>The arguments that make Codex start these tools for a copy (TOML values: the exe and the arguments are the Studio's own, never from a project).</summary>
    /// <param name="exe">The Studio program.</param>
    /// <param name="copyRoot">The copy of the project.</param>
    public static string[] CodexArguments(string exe, string copyRoot, string? projectRoot = null) =>
    [
        "-c", "mcp_servers.ample.command=" + Toml(exe),
        "-c", "mcp_servers.ample.args=[" + Toml("--mcp") + ", " + Toml(copyRoot) + (projectRoot is null ? string.Empty : ", " + Toml(projectRoot)) + "]",
        "-c", "mcp_servers.ample.env.AMPLE_HOME=" + Toml(AmpleHome.DefaultPath()),   // Codex does not pass it on: the tools read the choices of this computer there
        "-c", "mcp_servers.ample.tool_timeout_sec=600",   // a build takes longer than Codex waits by default
    ];

    /// <summary>Serves the tools until the input ends.</summary>
    public async Task<int> RunAsync(Stream input, Stream output, CancellationToken cancellationToken)
    {
        using StreamReader reader = new(input, new UTF8Encoding(false));
        await using StreamWriter writer = new(output, new UTF8Encoding(false)) { AutoFlush = true, NewLine = "\n" };
        while (!cancellationToken.IsCancellationRequested && await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false) is { } line)
        {
            if (HandleLine(line) is { } answer) await writer.WriteLineAsync(answer.AsMemory(), cancellationToken).ConfigureAwait(false);
        }

        return 0;
    }

    /// <summary>Answers one JSON-RPC line, or null when none is due (a notification).</summary>
    public string? HandleLine(string line)
    {
        JsonNode? parsed;
        try
        {
            parsed = JsonNode.Parse(line);
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }

        if (parsed is not JsonObject message || message["id"] is not { } id) return null;
        string method = message["method"]?.GetValue<string>() ?? string.Empty;
        JsonObject parameters = message["params"] as JsonObject ?? [];
        JsonNode? result;
        switch (method)
        {
            case "initialize":
                result = new JsonObject
                {
                    ["protocolVersion"] = parameters["protocolVersion"]?.GetValue<string>() ?? Protocol,
                    ["capabilities"] = new JsonObject { ["tools"] = new JsonObject() },
                    ["serverInfo"] = new JsonObject { ["name"] = "ample", ["version"] = "0.1" },
                };
                break;
            case "ping":
                result = new JsonObject();
                break;
            case "tools/list":
                result = new JsonObject { ["tools"] = ToolList() };
                break;
            case "tools/call":
                result = Call(parameters["name"]?.GetValue<string>() ?? string.Empty, parameters["arguments"] as JsonObject ?? []);
                break;
            default:
                return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "Unknown method." } }.ToJsonString();
        }

        return new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id.DeepClone(), ["result"] = result }.ToJsonString();
    }

    private static JsonArray ToolList() =>
    [
        Tool("ample_check", "Check a song or component file of the project for problems (errors, warnings and hints with their line). Run it after every change you make.",
            ("path", "string", "The file, relative to the project, for example song.amplet.", true)),
        Tool("ample_block_types",
            "Look up the block types AMPLE has. Without a type: every type with its title. With a type: its inputs, outputs and every parameter with default, unit, range and options.",
            ("type", "string", "A block type id such as 'mixer'. Leave out to list them all.", false)),
        Tool("ample_docs", "Read the AMPLE reference documents. Without arguments: the list of documents. With name: that document. With query: the lines that contain the words.",
            ("name", "string", "A document name from the list.", false),
            ("query", "string", "Words to search in the documents.", false)),
        .. SongTools(),
        BuildTool(),
        LookupTool(),
        .. LibraryTools(),
        BrowserTool(),
        .. FileTools(),
        FetchTool(),
        PresentTool(),
        .. NoteToolList(),
        .. ProjectTools(),
        .. SetTools(),
        PackTool(),
        .. SavedTools(),
        .. RestTools(),
        .. LastTools(),
        .. TalkTools(),
        .. TrackerTools(),
    ];

    private static JsonObject Tool(string name, string description, params (string Name, string Type, string Description, bool Required)[] arguments)
    {
        JsonObject properties = [];
        foreach ((string argument, string type, string text, _) in arguments) properties[argument] = new JsonObject { ["type"] = type, ["description"] = text };
        return new JsonObject
        {
            ["name"] = name,
            ["description"] = description,
            // every tool here only reads (as the CLI's MCP marks them): without the hint Codex asks to approve each call, and a Koda question (approval
            // "never") then refuses them all ("the block reference and the diagnostics require approval", owner 2026-11-27)
            ["annotations"] = new JsonObject { ["readOnlyHint"] = true, ["openWorldHint"] = false },
            ["inputSchema"] = new JsonObject
            {
                ["type"] = "object",
                ["properties"] = properties,
                ["required"] = new JsonArray([.. arguments.Where(a => a.Required).Select(a => (JsonNode)a.Name)]),
            },
        };
    }

    private JsonObject Call(string name, JsonObject arguments)
    {
        try
        {
            string text = name switch
            {
                "ample_check" => Check(arguments["path"]?.GetValue<string>() ?? string.Empty),
                "ample_block_types" => BlockTypes(arguments["type"]?.GetValue<string>()),
                "ample_docs" => Docs(arguments["name"]?.GetValue<string>(), arguments["query"]?.GetValue<string>()),
                "ample_lookup" => Lookup(arguments["topic"]?.GetValue<string>() ?? string.Empty, arguments["name"]?.GetValue<string>() ?? string.Empty, arguments["path"]?.GetValue<string>() ?? string.Empty),
                _ when CallLibraryTool(name, arguments) is { } found => found,
                _ when CallFileTool(name, arguments) is { } done => done,
                _ when CallNoteTool(name, arguments) is { } notes => notes,
                _ when CallProjectTool(name, arguments) is { } about => about,
                _ when CallSetTool(name, arguments) is { } set => set,
                _ when CallSavedTool(name, arguments) is { } saved => saved,
                _ when CallRestTool(name, arguments) is { } other => other,
                _ when CallLastTool(name, arguments) is { } last => last,
                _ when CallTalkTool(name, arguments) is { } talk => talk,
                _ when CallTrackerTool(name, arguments) is { } tracker => tracker,
                "ample_fetch_sample" => FetchSample(arguments["page"]?.GetValue<string>() ?? string.Empty,
                    arguments["file"]?.GetValue<string>() ?? string.Empty, arguments["title"]?.GetValue<string>() ?? string.Empty),
                "ample_present" => Present(
                    arguments["path"]?.GetValue<string>() ?? string.Empty, arguments["block"]?.GetValue<string>() ?? string.Empty, arguments["label"]?.GetValue<string>() ?? string.Empty),
                "ample_install_pack" => InstallPack(arguments["url"]?.GetValue<string>() ?? string.Empty),
                "ample_open_url" => Open(arguments["url"]?.GetValue<string>() ?? string.Empty),
                "ample_build" => Build(arguments["path"]?.GetValue<string>() ?? string.Empty, arguments["block"]?.GetValue<string>() ?? string.Empty),
                _ when CallSongTool(name, arguments) is { } song => song,
                _ => throw new ArgumentException($"There is no tool called '{name}'."),
            };
            return Text(text, error: false);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException or System.Text.Json.JsonException or IOException or UnauthorizedAccessException
            or Ample.Core.Abstractions.AmpleException)
        {
            return Text(exception.Message, error: true);
        }
    }

    private static JsonObject Text(string text, bool error) => new()
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = text.Length > MaxAnswer ? text[..MaxAnswer] + "\n… (cut)" : text }),
        ["isError"] = error,
    };

    private string Check(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Give the path of a file, for example song.amplet.");
        if (ProjectPath.IsPrivate(path)) throw new ArgumentException("That is the private folder of the project: it is not checked.");   // never by the start of the text (./.ample, .AMPLE)
        string full = ProjectPath.Resolve(new PhysicalFileSystem(), root, path);
        if (!File.Exists(full)) throw new ArgumentException($"There is no file '{path}' in the project.");
        if (Ample.Engine.Tracker.TrackerAssist.IsFile(path)) return CheckTracker(path);
        if (new FileInfo(full).Length > 2 * 1024 * 1024) throw new ArgumentException("That file is too big to check (over 2 MB).");
        string text = File.ReadAllText(full);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(root, new SystemClock(), assetRoot);
        modules.ReadsBlocks = true;
        AmpleDocument document = modules.ParseExpanded(text, spec);
        IReadOnlyList<Diagnostic> problems = [.. document.Diagnostics.OrderBy(d => d.Severity).ThenBy(d => d.Line)];
        if (problems.Count == 0) return $"{path}: no problems.";
        StringBuilder answer = new();
        answer.AppendLine($"{path}: {problems.Count(d => d.Severity == Severity.Error)} error(s), {problems.Count(d => d.Severity != Severity.Error)} other problem(s).");
        foreach (Diagnostic d in problems.Take(200))
        {
            answer.AppendLine($"line {d.Line}, column {d.Col} [{d.Severity}] {d.Code}: {d.Message}{(string.IsNullOrEmpty(d.Hint) ? string.Empty : " Hint: " + d.Hint)}");
        }

        return answer.ToString();
    }

    private string BlockTypes(string? type)
    {
        if (string.IsNullOrWhiteSpace(type))
        {
            return string.Join('\n', spec.Templates.Values.OrderBy(t => t.Id, StringComparer.Ordinal).Take(600).Select(t => $"{t.Id}: {t.Title} ({t.Class})"));
        }

        if (!spec.Templates.TryGetValue(type.Trim(), out TemplateSpec? t))
        {
            string[] near = [.. spec.Templates.Keys.Where(k => k.Contains(type.Trim(), StringComparison.OrdinalIgnoreCase)).Take(10)];
            throw new ArgumentException($"There is no block type '{type}'." + (near.Length > 0 ? " Did you mean: " + string.Join(", ", near) + "?" : " Call this tool without a type to list them."));
        }

        StringBuilder answer = new();
        answer.AppendLine($"{t.Title} ({t.Id}, version {t.Version}, {t.Class}). {t.Description}");
        answer.AppendLine("Inputs: " + (t.Inputs.Count == 0 ? "none" : string.Join(", ", t.Inputs.Select(p => $"{PortNames.Written(p)}:{p.Type}{(p.Required ? " (required)" : string.Empty)}"))));
        answer.AppendLine("Outputs: " + (t.Outputs.Count == 0 ? "none" : string.Join(", ", t.Outputs.Select(p => $"{PortNames.Written(p)}:{p.Type}"))));
        answer.AppendLine("Parameters:");
        foreach ((string name, string fallback) in t.Parameters.OrderBy(p => p.Key, StringComparer.Ordinal))
        {
            t.ParameterSpecs.TryGetValue(name, out TemplateParameterSpec? p);
            string range = p is { Min: { } min, Max: { } max } ? $", {min} to {max}" : string.Empty;
            string options = p?.Options is { Count: > 0 } list ? ", one of: " + string.Join(" | ", list) : string.Empty;
            string fallbackText = string.IsNullOrEmpty(p?.Default) ? fallback : p.Default;
            string unit = string.IsNullOrEmpty(p?.Unit) ? string.Empty : ", " + p.Unit;
            string note = string.IsNullOrEmpty(p?.Documentation) ? string.Empty : ": " + p.Documentation;
            answer.AppendLine($"- {name} (default {fallbackText}{unit}{range}{options}){note}");
        }

        return answer.ToString();
    }

    private string Docs(string? name, string? query)
    {
        string docs = Path.Combine(ampleRoot, "docs");
        string language = Path.Combine(docs, "language");
        List<string> files =
        [
            .. Directory.Exists(docs) ? Directory.EnumerateFiles(docs, "*.md", SearchOption.TopDirectoryOnly) : [],
            .. Directory.Exists(language) ? Directory.EnumerateFiles(language, "*.md", SearchOption.TopDirectoryOnly) : [],
        ];
        string Rel(string file) => Path.GetRelativePath(docs, file).Replace('\\', '/')[..^3];
        if (!string.IsNullOrWhiteSpace(name))
        {
            string wanted = name.Trim().Replace('\\', '/').TrimStart('/');
            if (wanted.EndsWith(".md", StringComparison.OrdinalIgnoreCase)) wanted = wanted[..^3];
            string? file = files.FirstOrDefault(f => string.Equals(Rel(f), wanted, StringComparison.OrdinalIgnoreCase))
                ?? files.FirstOrDefault(f => string.Equals(Path.GetFileNameWithoutExtension(f), wanted, StringComparison.OrdinalIgnoreCase));
            if (file is null)
            {
                string[] near = [.. files.Select(Rel).Where(n => n.Contains(wanted, StringComparison.OrdinalIgnoreCase)).Take(10)];
                string advice = near.Length > 0 ? " Did you mean: " + string.Join(", ", near) + "?" : " Call this tool without arguments to list them.";
                throw new ArgumentException($"There is no document '{name}'." + advice);
            }

            return File.ReadAllText(file);   // the file came from the list above, not from the text of the name
        }

        if (!string.IsNullOrWhiteSpace(query))
        {
            string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            StringBuilder hits = new();
            int count = 0;
            foreach (string file in files)
            {
                string[] lines = File.ReadAllLines(file);
                for (int i = 0; i < lines.Length && count < 40; i++)
                {
                    if (words.All(w => lines[i].Contains(w, StringComparison.OrdinalIgnoreCase)))
                    {
                        hits.AppendLine($"{Rel(file)}:{i + 1}: {lines[i].Trim()}");
                        count++;
                    }
                }
            }

            return count == 0 ? "No document has those words together on one line. Try fewer words." : hits.ToString();
        }

        return string.Join('\n', files.Select(Rel).Order(StringComparer.Ordinal));
    }

    private static string Toml(string value) => "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
