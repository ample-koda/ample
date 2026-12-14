using System.IO;
using System.Text.Json.Nodes;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The Studio assistant's ample_edit keeps the form of notes and drum patterns unless a form is asked for: the set_param and set_form cases of the shared
/// table spec-tests/assistant-forms/cases.json (set_param is set_parameter here; the note ops are server ops).
/// </summary>
public sealed class AssistantFormsTests : IDisposable
{
    private readonly string temp = Path.Combine(Path.GetTempPath(), "ample-assistant-forms-" + Guid.NewGuid().ToString("N")[..8]);
    private readonly AssistantTools tools;

    public AssistantFormsTests()
    {
        Directory.CreateDirectory(temp);
        tools = new AssistantTools(temp, StudioSession.FindAmpleRoot(), temp);
    }

    public void Dispose()
    {
        try { Directory.Delete(temp, recursive: true); }
        catch (IOException) { /* left for the next clean-up */ }
    }

    private (string Text, bool Error) Edit(JsonObject op)
    {
        JsonObject given = new() { ["path"] = "song.amplet", ["ops"] = new JsonArray(op) };
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/call", ["params"] = new JsonObject { ["name"] = "ample_edit", ["arguments"] = given } };
        JsonNode result = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!;
        return ((string)result["content"]![0]!["text"]!, (bool)result["isError"]!);
    }

    [Fact]
    public void The_edit_tool_names_both_forms_and_says_to_keep_the_form_the_block_has()
    {
        JsonObject request = new() { ["jsonrpc"] = "2.0", ["id"] = 1, ["method"] = "tools/list" };
        string all = JsonNode.Parse(tools.HandleLine(request.ToJsonString())!)!["result"]!["tools"]!.AsArray()
            .Single(t => (string)t!["name"]! == "ample_edit")!["description"]!.GetValue<string>();
        Assert.Contains("An edit keeps the form the block has", all, StringComparison.Ordinal);
        Assert.Contains("only when the user asks for the other form", all, StringComparison.Ordinal);
        Assert.Contains("{op:set_form,block,name,form}", all, StringComparison.Ordinal);
    }

    [Fact]
    public void Every_set_param_and_set_form_case_of_the_shared_table_gives_what_it_says()
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        SpecData spec = SpecRoot.At(root).LoadSpecData();
        JsonObject table = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "spec-tests", "assistant-forms", "cases.json")))!.AsObject();
        string song = string.Join('\n', table["song"]!.AsArray().Select(l => (string)l!));
        List<string> wrong = [];
        int count = 0;
        foreach (JsonObject c in table["cases"]!.AsArray().Select(n => n!.AsObject()))
        {
            JsonObject edit = c["edit"]!.AsObject(), expect = c["expect"]!.AsObject();
            string op = (string)edit["op"]!;
            if (op is not ("set_param" or "set_form")) continue;
            count++;
            string name = (string)c["name"]!;
            string before = c["ample"] is { } version ? song.Replace("ample 2", "ample " + (int)version, StringComparison.Ordinal) : song;
            File.WriteAllText(Path.Combine(temp, "song.amplet"), before);
            JsonObject given = edit.DeepClone().AsObject();
            given["op"] = op == "set_param" ? "set_parameter" : "set_form";
            (string text, bool error) = Edit(given);
            string after = File.ReadAllText(Path.Combine(temp, "song.amplet"));
            if (expect["refused"] is { } refused)
            {
                if (!error || !text.Contains((string)refused!, StringComparison.Ordinal)) wrong.Add($"{name}: expected a refusal with '{refused}', got {text}");
                continue;
            }

            if (error) { wrong.Add($"{name}: refused: {text}"); continue; }
            AmpleDocument doc = Parser.Parse(after, spec);
            Parameter p = doc.Blocks.Single(b => b.Name == (string)edit["block"]!).Parameters.Single(x => x.Name == (string)edit["name"]!);
            string form = p.EndLine > p.Line ? BlockForms.Expanded : BlockForms.Compact;
            if (form != (string)expect["form"]!) wrong.Add($"{name}: form {form}, expected {expect["form"]}");
            if (p.Value.Trim().Trim('"') != (string)expect["value"]!) wrong.Add($"{name}: value '{p.Value}', expected '{expect["value"]}'");
            foreach (JsonNode? keep in expect["keep"]?.AsArray() ?? [])
            {
                if (!after.Split('\n').Contains((string)keep!)) wrong.Add($"{name}: the line '{keep}' was not kept");
            }

            if (expect["same"] is not null && after != before) wrong.Add($"{name}: the text changed");
        }

        Assert.True(count >= 10, $"only {count} cases");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }
}
