using System.IO;
using System.Text.Json.Nodes;

namespace Ample.Serendipity.Tests;

/// <summary>The AMPLE tools of the assistant (an MCP server of the Studio): the handshake, the three tools, and that a hostile path or document name reads nothing.</summary>
public sealed class AssistantToolsTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-tools-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly string project;
    private readonly AssistantTools tools;

    public AssistantToolsTests()
    {
        project = Path.Combine(temp, "project");
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, "bad.amplet"), "THIS IS NOT AMPLE\n");
        File.WriteAllText(Path.Combine(temp, "secret.txt"), "do not read");
        File.WriteAllText(Path.Combine(project, ".ample", "private.txt"), "private");
        tools = new AssistantTools(project, StudioSession.FindAmpleRoot());
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private JsonNode Ask(string method, JsonObject? parameters = null) =>
        JsonNode.Parse(tools.HandleLine(new JsonObject { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = method, ["params"] = parameters }.ToJsonString())!)!;

    private (string Text, bool Error) Call(string tool, JsonObject arguments)
    {
        JsonNode answer = Ask("tools/call", new JsonObject { ["name"] = tool, ["arguments"] = arguments })["result"]!;
        return ((string)answer["content"]![0]!["text"]!, (bool)answer["isError"]!);
    }

    [Fact]
    public void The_handshake_lists_the_tools_and_a_notification_gets_no_answer()
    {
        JsonNode init = Ask("initialize", new JsonObject { ["protocolVersion"] = "2025-03-26" });
        Assert.Equal(("ample", "2025-03-26"), ((string?)init["result"]!["serverInfo"]!["name"], (string?)init["result"]!["protocolVersion"]));
        Assert.Equal([
            "ample_analyse", "ample_analyze", "ample_analyze_audio", "ample_answer", "ample_arrangement",
            "ample_arrangement_lint", "ample_assets", "ample_batch", "ample_beats", "ample_block",
            "ample_block_types", "ample_build", "ample_changes_since", "ample_check", "ample_component_library",
            "ample_components", "ample_copy_file", "ample_docs", "ample_edit", "ample_faer_status",
            "ample_fetch_sample", "ample_fetch_url", "ample_file", "ample_find_patterns", "ample_findings",
            "ample_generate", "ample_history", "ample_hum", "ample_import_score", "ample_import_tracker", "ample_install_pack",
            "ample_listen", "ample_lookup", "ample_memory_read", "ample_memory_write", "ample_mix_hints",
            "ample_move", "ample_move_file", "ample_obsolete_sample", "ample_offer_variants", "ample_offered",
            "ample_open_url", "ample_present", "ample_project", "ample_project_log", "ample_random_seed",
            "ample_redux_search", "ample_request_access", "ample_request_asset", "ample_resolve_notes", "ample_revision",
            "ample_revisions", "ample_sample_set_add", "ample_sample_sources", "ample_skip_build", "ample_song",
            "ample_thinking", "ample_tracker", "ample_write_outside",
        ], ((JsonArray)Ask("tools/list")["result"]!["tools"]!).Select(t => (string)t!["name"]!).Order(StringComparer.Ordinal));
        // each says it only reads, or Codex asks to approve every call and a Koda question (approval "never") refuses them (owner, 2026-11-27)
        string[] changing = ["ample_edit", "ample_build", "ample_open_url", "ample_memory_write", "ample_import_score",
            "ample_copy_file", "ample_move_file", "ample_fetch_sample", "ample_present", "ample_move", "ample_sample_set_add", "ample_install_pack",
            "ample_findings", "ample_obsolete_sample", "ample_write_outside",
            "ample_listen", "ample_analyze", "ample_offer_variants", "ample_fetch_url", "ample_request_asset", "ample_request_access",
            "ample_import_tracker"];
        Assert.All(
            (JsonArray)Ask("tools/list")["result"]!["tools"]!,
            t => Assert.Equal(!changing.Contains((string)t!["name"]!), (bool)t!["annotations"]!["readOnlyHint"]!));
        Assert.NotNull(Ask("ping")["result"]);
        Assert.Equal(-32601, (int)Ask("no/such")["error"]!["code"]!);
        Assert.Null(tools.HandleLine("{\"jsonrpc\":\"2.0\",\"method\":\"notifications/initialized\"}"));
        Assert.Null(tools.HandleLine("not json"));
    }

    [Fact]
    public void Check_lists_the_problems_of_a_file_with_their_line_and_says_so_when_there_are_none()
    {
        (string bad, bool error) = Call("ample_check", new JsonObject { ["path"] = "bad.amplet" });
        Assert.False(error);
        Assert.Contains("error(s)", bad, StringComparison.Ordinal);
        Assert.Contains("line 1", bad, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(project, "empty.amplet"), string.Empty);
        (string text, _) = Call("ample_check", new JsonObject { ["path"] = "empty.amplet" });
        Assert.StartsWith("empty.amplet:", text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../secret.txt")]
    [InlineData("..\\secret.txt")]
    [InlineData(".ample/private.txt")]
    [InlineData("./.ample/private.txt")]
    [InlineData(".AMPLE/private.txt")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("missing.amplet")]
    [InlineData("")]
    public void Check_reads_nothing_outside_the_project_or_in_its_private_folder(string path)
    {
        (string text, bool error) = Call("ample_check", new JsonObject { ["path"] = path });
        Assert.True(error);
        Assert.DoesNotContain("do not read", text, StringComparison.Ordinal);
        Assert.DoesNotContain("private", text.Replace("private folder", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Block_types_lists_them_all_describes_one_with_its_parameters_and_suggests_for_a_wrong_name()
    {
        (string all, bool allError) = Call("ample_block_types", []);
        Assert.False(allError);
        Assert.Contains("mixer:", all, StringComparison.Ordinal);
        (string one, bool oneError) = Call("ample_block_types", new JsonObject { ["type"] = "mixer" });
        Assert.False(oneError);
        Assert.Contains("Parameters:", one, StringComparison.Ordinal);
        Assert.Contains("Inputs:", one, StringComparison.Ordinal);
        (string wrong, bool wrongError) = Call("ample_block_types", new JsonObject { ["type"] = "mixe" });
        Assert.True(wrongError);
        Assert.Contains("Did you mean", wrong, StringComparison.Ordinal);
    }

    [Fact]
    public void Docs_lists_reads_and_searches_and_a_name_that_is_a_path_finds_nothing()
    {
        (string list, bool listError) = Call("ample_docs", []);
        Assert.False(listError);
        string first = list.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0].Trim();
        (string page, bool pageError) = Call("ample_docs", new JsonObject { ["name"] = first });
        Assert.False(pageError);
        Assert.True(page.Length > 20);
        foreach (string hostile in new[] { "../../README", "..\\..\\README", "/etc/passwd", "C:/Windows/win.ini", "docs/../README" })
        {
            (string text, bool error) = Call("ample_docs", new JsonObject { ["name"] = hostile });
            Assert.True(error);
            Assert.StartsWith("There is no document", text, StringComparison.Ordinal);
        }

        (string hits, bool hitsError) = Call("ample_docs", new JsonObject { ["query"] = first.Split('/')[^1].Split('-')[0] });
        Assert.False(hitsError);
        Assert.NotEmpty(hits);
        (_, bool unknown) = Call("no_such_tool", []);
        Assert.True(unknown);
    }

    [Fact]
    public void An_answer_is_capped_and_the_codex_arguments_quote_the_path_as_toml()
    {
        string[] args = AssistantTools.CodexArguments("D:\\My Apps\\Ample \"Studio\"\\Ample.Serendipity.exe", "D:\\work\\a b\\copy");
        Assert.Equal("-c", args[0]);
        Assert.Equal("mcp_servers.ample.command=\"D:\\\\My Apps\\\\Ample \\\"Studio\\\"\\\\Ample.Serendipity.exe\"", args[1]);
        Assert.Equal("mcp_servers.ample.args=[\"--mcp\", \"D:\\\\work\\\\a b\\\\copy\"]", args[3]);
        // Codex starts a tool server with a short list of variables: the folder of the choices is given, or the tools would read those of another folder
        string home = Ample.Audio.IO.AmpleHome.DefaultPath().Replace("\\", "\\\\", StringComparison.Ordinal);
        Assert.Contains($"mcp_servers.ample.env.AMPLE_HOME=\"{home}\"", args);
        JsonNode claude = JsonNode.Parse(ClaudeAssistantBackend.McpConfig("a.exe", "copy", "project"))!["mcpServers"]!["ample"]!;
        Assert.Equal(Ample.Audio.IO.AmpleHome.DefaultPath(), claude["env"]!["AMPLE_HOME"]!.GetValue<string>());
    }
}
