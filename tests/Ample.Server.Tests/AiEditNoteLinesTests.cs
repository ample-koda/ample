using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Server.Tests;

/// <summary>The note edits of the assistant keep notes one to a line one to a line, and refuse a body of note { } blocks instead of breaking it.</summary>
public sealed class AiEditNoteLinesTests
{
    private const string Block = "composition \"x\" { ample 2  tempo 120  master-seed 1 }\n\nmidi-clip lead {\n  notes {\n"
        + "    note A2   at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90\n  }\n  bars 2\n}\n";

    private static SpecData Spec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "global.json")))
        {
            dir = Path.GetDirectoryName(dir);
        }

        string spec = Path.Combine(dir ?? throw new InvalidOperationException("AMPLE root not found."), "spec");
        return SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }

    private static JsonArray Edits(string json) => JsonNode.Parse(json)!.AsArray();

    [Fact]
    public void A_note_added_to_notes_one_to_a_line_gets_its_own_line_and_the_others_stay()
    {
        string text = AiEdit.Apply(Block, Edits("""[{"op":"note_add","block":"lead","note":"2:0:1:48:70"}]"""), Spec()).Text;
        Assert.Equal(Block.Replace("vel 90\n  }", "vel 90\n    note C3  at 2:0  len 1  vel 70\n  }", StringComparison.Ordinal), text);
    }

    [Fact]
    public void A_transpose_rewrites_the_note_lines_and_the_block_stays_valid()
    {
        SpecData spec = Spec();
        string text = AiEdit.Apply(Block, Edits("""[{"op":"note_transform","block":"lead","action":"transpose","amount":"12"}]"""), spec).Text;
        Assert.Contains("  notes {\n    note A3  at 1:0  len 1  vel 100\n    note C#5  at 1:2  len 1  vel 90\n  }\n  bars 2", text, StringComparison.Ordinal);
        Assert.DoesNotContain(Parser.Parse(text, spec).Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Notes_as_note_blocks_are_refused_not_broken()
    {
        string text = Block.Replace("    note A2   at 1:0  len 1  vel 100\n    note C#4  at 1:2  len 1  vel 90\n",
            "    note {\n      bar 1\n      start 0\n      length 1\n      pitch 45\n      velocity 100\n    }\n", StringComparison.Ordinal);
        AmpleException refused = Assert.Throws<AmpleException>(() => AiEdit.Apply(text, Edits("""[{"op":"note_add","block":"lead","note":"2:0:1:48:70"}]"""), Spec()));
        Assert.Contains("note { } blocks", refused.Message, StringComparison.Ordinal);
    }
}
