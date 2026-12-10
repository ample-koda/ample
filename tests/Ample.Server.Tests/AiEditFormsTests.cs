using System.Text.Json;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The assistant's edits keep the form of notes and drum patterns unless a form is asked for (shared table spec-tests/assistant-forms/cases.json).</summary>
public sealed class AiEditFormsTests
{
    private static string Root()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        return dir ?? throw new InvalidOperationException("AMPLE root not found.");
    }

    private static SpecData Spec()
    {
        string spec = Path.Combine(Root(), "spec");
        return SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }

    /// <summary>The cases of the shared table: name, song, edit and what is expected.</summary>
    /// <returns>The cases.</returns>
    public static IEnumerable<(string Name, string Song, JsonObject Edit, JsonObject Expect)> Cases()
    {
        JsonObject table = JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "assistant-forms", "cases.json")))!.AsObject();
        string song = string.Join('\n', table["song"]!.AsArray().Select(l => (string)l!));
        foreach (JsonNode? node in table["cases"]!.AsArray())
        {
            JsonObject c = node!.AsObject();
            string text = c["ample"] is { } version ? song.Replace("ample 2", "ample " + (int)version, StringComparison.Ordinal) : song;
            yield return ((string)c["name"]!, text, c["edit"]!.AsObject(), c["expect"]!.AsObject());
        }
    }

    /// <summary>Checks the text after an edit against what a case expects; the Studio runner calls the same rules through its own copy.</summary>
    /// <param name="name">The case.</param>
    /// <param name="before">The song before.</param>
    /// <param name="after">The song after.</param>
    /// <param name="edit">The edit.</param>
    /// <param name="expect">What is expected.</param>
    /// <param name="spec">The spec.</param>
    /// <returns>What is wrong, or null.</returns>
    public static string? Wrong(string name, string before, string after, JsonObject edit, JsonObject expect, SpecData spec)
    {
        string parameter = (string?)edit["name"] ?? "notes";
        AmpleDocument doc = Parser.Parse(after, spec);
        Parameter? p = doc.Blocks.Single(b => b.Name == (string)edit["block"]!).Parameters.SingleOrDefault(x => x.Name == parameter);
        if (p is null) return $"{name}: no {parameter} after the edit";
        string form = p.EndLine > p.Line ? BlockForms.Expanded : BlockForms.Compact;
        if (form != (string)expect["form"]!) return $"{name}: form {form}, expected {expect["form"]}";
        if (p.Value.Trim().Trim('"') != (string)expect["value"]!) return $"{name}: value '{p.Value}', expected '{expect["value"]}'";
        if (doc.Diagnostics.Any(d => d.Severity == Severity.Error && d.Code.StartsWith("AMP11", StringComparison.Ordinal))) return $"{name}: a syntax error after the edit";
        string[] lines = after.Split('\n');
        foreach (JsonNode? keep in expect["keep"]?.AsArray() ?? [])
        {
            if (!lines.Contains((string)keep!)) return $"{name}: the line '{keep}' was not kept";
        }

        return expect["same"] is not null && after != before ? $"{name}: the text changed" : null;
    }

    [Fact]
    public void Every_case_of_the_shared_table_gives_what_it_says()
    {
        SpecData spec = Spec();
        List<string> wrong = [];
        int count = 0;
        foreach ((string name, string song, JsonObject edit, JsonObject expect) in Cases())
        {
            count++;
            if (expect["refused"] is { } refused)
            {
                AmpleException? error = Record.Exception(() => AiEdit.Apply(song, [edit.DeepClone()], spec)) as AmpleException;
                if (error is null || !error.Message.Contains((string)refused!, StringComparison.Ordinal)) wrong.Add($"{name}: expected a refusal with '{refused}', got {error?.Message ?? "none"}");
                continue;
            }

            try
            {
                if (Wrong(name, song, AiEdit.Apply(song, [edit.DeepClone()], spec).Text, edit, expect, spec) is { } why) wrong.Add(why);
            }
            catch (AmpleException ex)
            {
                wrong.Add($"{name}: refused: {ex.Message}");
            }
        }

        Assert.True(count >= 15, $"only {count} cases");
        Assert.True(wrong.Count == 0, string.Join('\n', wrong));
    }

    [Fact]
    public void The_prompt_names_both_forms_and_says_to_keep_the_form_the_block_has()
    {
        string prompt = System.Text.RegularExpressions.Regex.Replace(AiService.SkillText, @"\s+", " ");
        Assert.Contains("Keep the form the block has unless the user asks for the other form", prompt, StringComparison.Ordinal);
        Assert.Contains("`notes {` with lines like `note A2 at 1:0 len 1 vel 100`", prompt, StringComparison.Ordinal);
        Assert.Contains("`pattern {` with lines like", prompt, StringComparison.Ordinal);
        Assert.Contains("\"form\":\"expanded\"", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("not supported by them yet", prompt, StringComparison.Ordinal);
    }

    [Fact]
    public void The_table_is_valid_json_with_a_song_and_cases() =>
        Assert.Equal(JsonValueKind.Array, JsonDocument.Parse(File.ReadAllText(Path.Combine(Root(), "spec-tests", "assistant-forms", "cases.json"))).RootElement.GetProperty("cases").ValueKind);
}
