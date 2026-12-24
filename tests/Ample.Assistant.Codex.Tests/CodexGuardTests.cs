using System.Text.Json.Nodes;

namespace Ample.Assistant.Codex.Tests;

/// <summary>Findings 79, 152 and 155: a Codex task of AMPLE gets none of the person's own tools, and does not start when Codex does not say so itself.</summary>
public sealed class CodexGuardTests : IDisposable
{
    // answers as Codex 0.179 does, from a file in the Codex home: what is on, which places the settings of "ample" come from, the features and the servers of a thread
    private const string FakeCodex = """
        const fs = require('fs'), path = require('path');
        const home = process.env.CODEX_HOME, said = JSON.parse(fs.readFileSync(path.join(home, 'fake.json'), 'utf8'));
        const args = process.argv.slice(2), text = args.join('\n');
        fs.appendFileSync(path.join(home, 'starts.log'), JSON.stringify(args) + '\n');
        const servers = JSON.parse(JSON.stringify(said.servers || {}));
        for (const name of Object.keys(servers)) if (!(said.sticky || []).includes(name) && text.includes(JSON.stringify(name) + '={enabled=false}')) servers[name].enabled = false;
        if (text.includes('mcp_servers.ample.command=')) servers.ample = { ...servers.ample, command: 'x', enabled: true };
        // a project above the folder is not looked at when there is no mark for the top of a project
        const layers = () => (said.layers || []).filter((l) => !l.above || !text.includes('project_root_markers=[]'));
        const send = (o) => console.log(JSON.stringify(o));
        require('readline').createInterface({ input: process.stdin }).on('line', (l) => {
          const m = JSON.parse(l);
          if (m.id === undefined) return;
          fs.appendFileSync(path.join(home, 'asked.log'), JSON.stringify({ method: m.method, params: m.params }) + '\n');
          const own = (said.answers || {})[m.method];
          if (own === 'error') return send({ id: m.id, error: { message: 'unknown method' } });
          if (own !== undefined) return send({ id: m.id, result: own });
          const origins = said.origins || { 'mcp_servers.ample.command': { name: { type: 'sessionFlags' } } };
          if (m.method === 'config/read') return send({ id: m.id, result: { config: { mcp_servers: servers }, origins, layers: layers() } });
          if (m.method === 'experimentalFeature/list') return send({ id: m.id, result: { data: said.features || [{ name: 'apps', enabled: false }], nextCursor: null } });
          if (m.method === 'mcpServerStatus/list') return send({ id: m.id, result: { data: said.status || [], nextCursor: null } });
          if (m.method === 'thread/start') return send({ id: m.id, result: { thread: { id: 't1' } } });
          send({ id: m.id, result: {} });
        });
        """;

    private static readonly string[] AmpleServer = ["-c", "mcp_servers.ample.command=\"x\""];
    private static readonly CodexAccess Strict = new(null, OwnTools: false, Inherit: false, "workspace-write", "on-request");
    private readonly string home = Path.Combine(Path.GetTempPath(), "ample-codexguard-" + Guid.NewGuid().ToString("N")[..8]);

    public CodexGuardTests() => Directory.CreateDirectory(home);

    public void Dispose()
    {
        try { Directory.Delete(home, recursive: true); } catch (IOException) { /* a process still holds it */ }
    }

    [Fact]
    public async Task Every_server_that_codex_names_is_switched_off_whatever_its_name_and_the_second_start_is_checked()
    {
        Say(new JsonObject { ["servers"] = Servers("simple-ssh", "my server", "a.b", "q\"x", "back\\slash") });
        await using CodexRpc rpc = await OpenAsync();
        JsonArray[] starts = Starts();
        Assert.Equal(2, starts.Length);
        Assert.Contains("features.apps=false", Texts(starts[0]));
        Assert.Contains(
            "mcp_servers={\"simple-ssh\"={enabled=false},\"my server\"={enabled=false},\"a.b\"={enabled=false},\"q\\\"x\"={enabled=false},\"back\\\\slash\"={enabled=false}}",
            Texts(starts[1]));
        Assert.Equal(2, Asked("config/read"));
        // with the folder: Codex leaves the configuration of the project folders out when it gets none
        Assert.All(File.ReadLines(Path.Combine(home, "asked.log")).Select(l => JsonNode.Parse(l)!).Where(m => m["method"]!.GetValue<string>() == "config/read"),
            m => Assert.Equal(home, m["params"]!["cwd"]!.GetValue<string>()));
        Assert.Equal(Strict with { CodexHome = home }, rpc.Access);
    }

    [Fact]
    public async Task Without_other_servers_codex_starts_once_and_a_server_that_is_already_off_is_left_alone()
    {
        JsonObject servers = Servers("off");
        servers["off"]!["enabled"] = false;
        Say(new JsonObject { ["servers"] = servers });
        await using CodexRpc rpc = await OpenAsync();
        Assert.Single(Starts());
    }

    [Fact]
    public async Task A_server_that_stays_on_stops_the_task()
    {
        Say(new JsonObject { ["servers"] = Servers("managed", "mine"), ["sticky"] = new JsonArray("managed") });
        CodexTestException stopped = await RefusedAsync();
        Assert.Contains("managed", stopped.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("mine", stopped.Message, StringComparison.Ordinal);
        Assert.Equal(2, Starts().Length);
    }

    [Theory]
    [InlineData("config/read", "\"error\"")]   // an older Codex, or a configuration it cannot read
    [InlineData("config/read", "{}")]
    [InlineData("config/read", "{\"config\":{}}")]   // without the places it comes from
    [InlineData("config/read", "{\"layers\":[]}")]
    [InlineData("config/read", "{\"config\":{\"mcp_servers\":[]},\"layers\":[]}")]
    [InlineData("config/read", "{\"config\":{\"mcp_servers\":{\"x\":true}},\"layers\":[]}")]
    [InlineData("experimentalFeature/list", "\"error\"")]
    [InlineData("experimentalFeature/list", "{}")]
    [InlineData("experimentalFeature/list", "{\"data\":[],\"nextCursor\":\"again\"}")]
    public async Task An_answer_that_does_not_say_what_is_on_stops_the_task(string method, string answer)
    {
        Say(new JsonObject { ["answers"] = new JsonObject { [method] = JsonNode.Parse(answer) } });
        await RefusedAsync();
    }

    [Fact]
    public async Task A_feature_that_an_organisation_keeps_on_stops_the_task()
    {
        Say(new JsonObject { ["features"] = JsonNode.Parse("[{\"name\":\"hooks\",\"enabled\":true},{\"name\":\"plugins\",\"enabled\":true}]") });
        Assert.Contains("plugins", (await RefusedAsync()).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_server_of_the_person_with_the_name_of_amples_own_is_switched_off_or_refused_never_mixed()
    {
        // AMPLE gives no tools: then "ample" is a server like any other
        Say(new JsonObject { ["servers"] = Servers("ample") });
        await using (CodexRpc without = await OpenAsync(ample: []))
        {
            Assert.Contains("mcp_servers={\"ample\"={enabled=false}}", Texts(Starts()[1]));
        }

        // AMPLE gives its own: a setting that decides what runs may not come from another place, a time limit may
        const string flags = "{\"name\":{\"type\":\"sessionFlags\"}}", user = "{\"name\":{\"type\":\"user\"}}";
        Say(new JsonObject { ["origins"] = JsonNode.Parse($"{{\"mcp_servers.ample.command\":{flags},\"mcp_servers.ample.tool_timeout_sec\":{user}}}") });
        await using (CodexRpc fine = await OpenAsync())
        {
        }

        Say(new JsonObject { ["origins"] = JsonNode.Parse($"{{\"mcp_servers.ample.command\":{flags},\"mcp_servers.ample.env.NODE_OPTIONS\":{user}}}") });
        Assert.Contains("\"env\"", (await RefusedAsync()).Message, StringComparison.Ordinal);
        Say(new JsonObject { ["origins"] = new JsonObject() });
        await RefusedAsync();
    }

    [Theory]
    [InlineData("[{\"name\":\"ample\",\"runtimeStatus\":\"connected\"},{\"name\":\"own\",\"runtimeStatus\":\"disabled\"},{\"name\":\"old\",\"tools\":{}}]", true)]
    [InlineData("[{\"name\":\"late\",\"runtimeStatus\":\"connected\"}]", false)]
    [InlineData("[{\"name\":\"late\",\"runtimeStatus\":\"starting\"}]", false)]
    [InlineData("[{\"name\":\"old\",\"tools\":{\"do\":{}}}]", false)]   // an older Codex, without a status
    [InlineData("[{\"name\":\"old\",\"tools\":{},\"toolsError\":\"it failed\"}]", false)]   // it was started
    [InlineData("[{}]", false)]
    public async Task The_thread_itself_has_to_be_without_other_servers(string status, bool allowed)
    {
        Say(new JsonObject { ["status"] = JsonNode.Parse(status) });
        await using CodexRpc rpc = await OpenAsync();
        Task<string?> thread = rpc.ThreadAsync("thread/start", new JsonObject { ["sandbox"] = "danger-full-access" }, CancellationToken.None);
        if (allowed) Assert.Equal("t1", await thread);
        else Assert.Equal(CodexProblem.Configuration, (await Assert.ThrowsAsync<CodexTestException>(() => thread)).Problem);
        JsonObject sent = Log("asked.log").Single(a => a!["method"]!.GetValue<string>() == "thread/start")!["params"]!.AsObject();
        Assert.Equal(("workspace-write", "on-request"), (sent["sandbox"]!.GetValue<string>(), sent["approvalPolicy"]!.GetValue<string>()));
    }

    [Fact]
    public async Task A_connection_without_the_check_cannot_start_a_conversation()
    {
        Say([]);
        await using CodexRpc rpc = TestHost.Host.Start(Fake(), home, home, []);
        await Assert.ThrowsAsync<InvalidOperationException>(() => rpc.ThreadAsync("thread/start", [], CancellationToken.None));
    }

    [Fact]
    public async Task Own_tools_leaves_the_tools_as_the_person_set_them()
    {
        Say(new JsonObject { ["servers"] = Servers("own"), ["status"] = JsonNode.Parse("[{\"name\":\"own\",\"runtimeStatus\":\"connected\"}]") });
        await using CodexRpc rpc = await OpenAsync(Strict with { OwnTools = true });
        Assert.Equal("t1", await rpc.ThreadAsync("thread/start", [], CancellationToken.None));
        Assert.DoesNotContain(Texts(Assert.Single(Starts())), a => a.Contains("mcp_servers={", StringComparison.Ordinal) || a.Contains("features.apps", StringComparison.Ordinal));
        Assert.Equal(0, Asked("mcpServerStatus/list"));
    }

    [Theory]
    [InlineData(false, false, false, 1)]   // nothing is inherited: Codex never looks above the folder
    [InlineData(true, false, false, 2)]
    [InlineData(true, false, true, 2)]   // it does not count yet, but Codex can begin to trust it when the conversation starts
    [InlineData(true, true, false, 2)]   // the person's own tools are not those of a project
    public async Task The_configuration_of_a_project_above_the_folder_is_not_looked_at(bool inherit, bool ownTools, bool disabled, int starts)
    {
        JsonObject above = Project(disabled);
        above["above"] = true;
        Say(new JsonObject { ["layers"] = new JsonArray(above) });
        await using CodexRpc rpc = await OpenAsync(Strict with { Inherit = inherit, OwnTools = ownTools });
        Assert.Equal(starts, Starts().Length);
        Assert.Contains("project_root_markers=[]", Texts(Starts()[^1]));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_configuration_in_the_work_folder_that_counts_stops_the_task(bool ownTools)
    {
        Say(new JsonObject { ["layers"] = new JsonArray(Project(disabled: true)) });
        await using (CodexRpc fine = await OpenAsync(Strict with { OwnTools = ownTools }))
        {
        }

        Say(new JsonObject { ["layers"] = new JsonArray(Project(disabled: false)) });
        Assert.Contains(".codex", (await RefusedAsync(Strict with { OwnTools = ownTools })).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_configuration_of_a_project_inheriting_still_reads_its_agents_files()
    {
        Say([]);
        await using CodexRpc rpc = await OpenAsync(Strict with { Inherit = true });
        Assert.DoesNotContain("project_root_markers=[]", Texts(Assert.Single(Starts())));
    }

    private static JsonObject Project(bool disabled) => new()
    {
        ["name"] = new JsonObject { ["type"] = "project", ["dotCodexFolder"] = "/p/.codex" },
        ["disabledReason"] = disabled ? "not trusted" : null,
    };

    [Fact]
    public void Inheriting_gives_the_agents_files_and_the_memories_back_and_no_tool()
    {
        string[] alone = CodexGuard.Arguments(Strict, liveSearch: false, "/w");
        string[] inherits = CodexGuard.Arguments(Strict with { Inherit = true }, liveSearch: true, "/w");
        Assert.Contains("project_doc_max_bytes=0", alone);
        Assert.Contains("features.memories=false", alone);
        Assert.DoesNotContain("project_doc_max_bytes=0", inherits);
        Assert.DoesNotContain("features.memories=false", inherits);
        Assert.Contains("features.apps=false", inherits);
        Assert.Contains("web_search=\"live\"", inherits);
        Assert.DoesNotContain("web_search=\"live\"", alone);
        Assert.Equal(
            [
                "-c", "project_root_markers=[]", "-c", "projects={\"/w\"={trust_level=\"untrusted\"}}",
                "-c", "project_doc_max_bytes=0", "-c", "features.memories=false",
            ],
            CodexGuard.Arguments(Strict with { OwnTools = true }, liveSearch: false, "/w"));
    }

    private static JsonObject Servers(params string[] names) => new(names.Select(n => KeyValuePair.Create(n, (JsonNode?)new JsonObject { ["command"] = "x" })));

    private static string[] Texts(JsonArray args) => [.. args.Select(a => a!.GetValue<string>())];

    private void Say(JsonObject said)
    {
        File.WriteAllText(Path.Combine(home, "fake.json"), said.ToJsonString());
        File.Delete(Path.Combine(home, "starts.log"));
    }

    private string Fake()
    {
        string fake = Path.Combine(home, "fake-codex.js");
        File.WriteAllText(fake, FakeCodex);
        return fake;
    }

    private Task<CodexRpc> OpenAsync(CodexAccess? access = null, string[]? ample = null) =>
        TestHost.Host.OpenAsync(Fake(), (access ?? Strict) with { CodexHome = home }, home, false, ample ?? AmpleServer, _ => { }, null, CancellationToken.None);

    private async Task<CodexTestException> RefusedAsync(CodexAccess? access = null)
    {
        CodexTestException refused = await Assert.ThrowsAsync<CodexTestException>(() => OpenAsync(access));
        Assert.Equal(CodexProblem.Configuration, refused.Problem);
        return refused;
    }

    private JsonNode?[] Log(string name) => [.. File.ReadAllLines(Path.Combine(home, name)).Select(l => JsonNode.Parse(l))];

    private JsonArray[] Starts() => [.. Log("starts.log").Select(l => l!.AsArray())];

    private int Asked(string method) => Log("asked.log").Count(a => a!["method"]!.GetValue<string>() == method);
}
