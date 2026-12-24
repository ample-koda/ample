using System.IO;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using Ample.Tracker.Foundations;

namespace Ample.Serendipity.Tests;

/// <summary>The edits of the opl panel on the text of a song (FN-11): the cases of spec-tests/opl/editing.json, which the browser reads too
/// (web/lib/test/opl-editing.test.mjs).</summary>
public sealed class OplEditingTests
{
    private const string Head = "composition \"t\" { ample 4  tempo 125 }\nmidi-clip m at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    [Fact]
    [Trait("Tracker", "FN-11")]
    public void Every_edit_of_the_corpus_gives_its_text_or_its_reason()
    {
        using JsonDocument corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "opl", "editing.json")));
        foreach (JsonElement c in corpus.RootElement.GetProperty("cases").EnumerateArray())
        {
            string name = c.GetProperty("name").GetString()!, before = TextOf(c.GetProperty("before"));
            JsonElement[] what = [.. c.GetProperty("do").EnumerateArray()];
            string value = what[1].GetString()!;
            (string? text, string? error) = what[0].GetString() switch
            {
                "field" => OplEditing.SetField(before, Parse, "bells", PatchOf(before), value, what[2].GetInt32()),
                "bytes" => OplEditing.SetBytes(before, Parse, "bells", OplPresets.FromHex(value)!),
                "preset" => OplEditing.SetPreset(before, Parse, "bells", value),
                _ => OplEditing.SetConnection(before, Parse, "bells", value),
            };
            if (c.TryGetProperty("error", out JsonElement refused))
            {
                Assert.True(text is null && error?.Contains(refused.GetString()!, StringComparison.Ordinal) == true, $"{name}: {error ?? "it was written"}");
                continue;
            }

            Assert.Equal((name, TextOf(c.GetProperty("after"))), (name, text));
            Assert.Null(error);
        }
    }

    [Fact]
    [Trait("Tracker", "FN-11")]
    public void A_block_that_is_not_there_is_refused()
    {
        (string? text, string? error) = OplEditing.SetPreset(Head, Parse, "bells", "reed");
        Assert.Null(text);
        Assert.NotNull(error);
    }

    private static string TextOf(JsonElement lines) => Head + string.Concat(lines.EnumerateArray().Select(l => l.GetString() + "\n"));

    // the sound the block of a case has before the edit
    private static OplPatch PatchOf(string text) => OplPresets.SoundOf(string.Empty, Parse(text).Blocks.Single(b => b.Name == "bells"), Spec.Templates["opl"]).Patch;
}
