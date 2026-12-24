using System.IO;
using System.Text;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Tracker;
using Ample.Serendipity.Tracker;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Serendipity.Tests;

/// <summary>Patterns and sounds of one module for another, and the settings of the editor. The corpus spec-tests/tracker-ui/take.json is shared with web/lib/test/tracker-take.test.mjs.</summary>
public sealed class TrackerTakeTests
{
    private static readonly Lazy<JsonElement> Corpus = new(() =>
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-ui", "take.json")));
        return document.RootElement.Clone();
    });

    public static TheoryData<string> Cases() => [.. Corpus.Value.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Tracker", "I-13")]
    public void The_commands_that_bring_a_pattern_or_a_sound_over(string name)
    {
        JsonElement c = Corpus.Value.GetProperty("cases").EnumerateArray().First(x => x.GetProperty("name").GetString() == name);
        string text = Text(c.GetProperty("into").GetString()!);
        TrackerTake made = TrackerTake.Plan(
            Module(text), Module(Text(c.GetProperty("from").GetString()!)), c.GetProperty("patterns").Deserialize<int[]>()!, c.GetProperty("instruments").Deserialize<int[]>()!,
            "new", path => path, path => path.Replace("new/", string.Empty, StringComparison.Ordinal));
        JsonElement[] wanted = [.. c.GetProperty("commands").EnumerateArray()];
        Assert.Equal(wanted.Length, made.Commands.Count);
        TrackerCellBlock? block = null;
        for (int i = 0; i < wanted.Length; i++)
        {
            if (made.Commands[i] is TrackerEditCommand.Paste paste)
            {
                Assert.Equal("paste", wanted[i].GetProperty("op").GetString());
                Assert.Equal(
                    (wanted[i].GetProperty("pattern").GetInt32(), wanted[i].GetProperty("row").GetInt32(), wanted[i].GetProperty("channel").GetInt32()),
                    (paste.Pattern, paste.Row, paste.Channel));
                block = CellCodec.ReadBlock(paste.Block, TrackerFormat.It);
                continue;
            }

            Assert.Equal(TrackerEditCommand.FromJson(wanted[i].GetRawText()).ToJson(), made.Commands[i].ToJson());
        }

        foreach (JsonElement cell in c.GetProperty("cells").EnumerateArray())
        {
            Assert.Null(CellCodec.ReadCell(cell[2].GetString()!, TrackerFormat.It, out TrackerCell one));
            Assert.Equal(one, block!.Cells[(cell[0].GetInt32() * block.Channels) + cell[1].GetInt32() - 1]);
        }

        Assert.Equal(c.GetProperty("files").EnumerateArray().Select(f => (f[0].GetString()!, f[1].GetInt32())), made.Files.Select(f => (f.Path, f.Bytes.Length)));
        Assert.Equal(c.GetProperty("notes").Deserialize<string[]>()!, made.Notes);

        // what the plan says is done by the editor of the core
        TrackerSampleSource kept = TrackerFiles.SampleSource(TrackerSongs.Folder, "");
        Dictionary<string, byte[]> files = made.Files.ToDictionary(f => f.Path["new/".Length..], f => f.Bytes, StringComparer.Ordinal);
        foreach (TrackerEditCommand command in made.Commands)
        {
            TrackerEditResult done = TrackerEdit.Apply(text, command, path => files.TryGetValue(path, out byte[]? wav) ? new TrackerSampleBytes(wav, string.Empty) : kept(path));
            Assert.DoesNotContain(done.Issues, i => i.Severity == TrackerSeverity.Error);
            text = TrackerEdit.Patched(text, done.Patches);
        }
    }

    [Fact]
    [Trait("Tracker", "I-13")]
    public void A_file_name_is_made_of_any_text()
    {
        foreach (string[] n in Corpus.Value.GetProperty("names").Deserialize<string[][]>()!) Assert.Equal(n[1], TrackerNewFiles.SafeStem(n[0]));
    }

    [Fact]
    [Trait("Tracker", "U-15")]
    public void Settings_that_make_no_sense_become_ones_that_do()
    {
        foreach (JsonElement s in Corpus.Value.GetProperty("settings").EnumerateArray())
        {
            JsonElement given = s.GetProperty("given"), kept = s.GetProperty("kept");
            TrackerEditorSettings settings = new()
            {
                Scheme = given.GetProperty("scheme").GetString()!,
                ChordChannels = given.GetProperty("chordChannels").GetInt32(),
                FontSize = given.GetProperty("fontSize").GetDouble(),
                Keys = given.GetProperty("keys").Deserialize<Dictionary<string, string>>()!,
            };
            settings.Normalize();
            Assert.Equal(
                (kept.GetProperty("scheme").GetString(), kept.GetProperty("chordChannels").GetInt32(), kept.GetProperty("fontSize").GetDouble()),
                (settings.Scheme, settings.ChordChannels, settings.FontSize));
            Assert.Equal(kept.GetProperty("keys").Deserialize<Dictionary<string, string>>()!, settings.Keys);
        }

        TrackerEditorSettings odd = new() { FontSize = double.NaN, Keys = null! };
        odd.Normalize();
        Assert.Equal(13, odd.FontSize);
        Assert.Empty(odd.Keys);
        Assert.True(odd.Hear);
        Assert.False(odd.RecordOff);
    }

    [Fact]
    [Trait("Tracker", "U-15")]
    public void A_key_that_is_taken_unknown_or_of_Windows_is_refused_and_changes_nothing()
    {
        TrackerEditorSettings settings = new();
        Assert.Null(settings.TrySet("stop", "F9  Ctrl+Shift+F9"));
        Assert.Equal("F9 Ctrl+Shift+F9", settings.Keys["stop"]);
        Assert.Equal("Ctrl+W belongs to Windows or the browser.", settings.TrySet("stop", "Ctrl+W"));
        Assert.StartsWith("\"Foo+K\" is no key.", settings.TrySet("stop", "Foo+K"), StringComparison.Ordinal);
        Assert.StartsWith("Another command has that key: ", settings.TrySet("stop", "Delete"), StringComparison.Ordinal);
        Assert.Equal("F9 Ctrl+Shift+F9", settings.Keys["stop"]);
        Assert.Null(settings.TrySet("stop", string.Empty));
    }

    private static string Text(string name)
    {
        StringBuilder text = new();
        foreach (string line in Corpus.Value.GetProperty("texts").GetProperty(name).Deserialize<string[]>()!) text.Append(line).Append('\n');
        return text.ToString();
    }

    private static TrackerModule Module(string text)
    {
        TrackerLoadResult load = TrackerFiles.TryLoadText(BuildFiles.Of(TrackerSongs.Folder, null), text, "", "t-samples", null, TrackerLimits.Default, CancellationToken.None);
        return load.Loaded?.Module ?? throw new InvalidOperationException(load.Message);
    }
}
