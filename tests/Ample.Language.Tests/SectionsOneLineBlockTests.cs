using System.Text.Json;
using Ample.Testing;

namespace Ample.Language.Tests;

/// <summary>
/// An option of a section in a block that stands on one line, indented or not, short or over the line limit: the shared table
/// spec-tests/sections/one-line-block-edits.json, which web/lib/test/sections-one-line-block.test.mjs holds the web to as well.
/// </summary>
public sealed class SectionsOneLineBlockTests
{
    private static List<JsonElement> Cases()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "sections", "one-line-block-edits.json")));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    public static TheoryData<string> Names() => [.. Cases().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Names))]
    public void An_option_of_a_section_is_set_as_the_table_says(string name)
    {
        JsonElement c = Cases().Single(x => x.GetProperty("name").GetString() == name);
        string[] lines = [.. c.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!)];
        string song = string.Join('\n', lines) + "\n", want = string.Join('\n', c.GetProperty("want").EnumerateArray().Select(l => l.GetString()!)) + "\n";
        AmpleDocument doc = Parser.Parse(song, Corpus.Spec);
        string block = doc.Blocks.Single(b => b.Line <= c.GetProperty("header").GetInt32() && b.CloseLine >= c.GetProperty("header").GetInt32()).Name;
        string option = c.GetProperty("path").GetString() + "." + c.GetProperty("option").GetString(), value = c.GetProperty("value").GetString()!;

        EditResult made = value.Length == 0 ? Edits.RemoveParameter(doc, block, option) : Edits.SetParameter(doc, block, option, value);

        Assert.True(made.Ok, made.Error);
        Assert.Equal(want, Edits.Apply(song, made.Edits));
    }
}
