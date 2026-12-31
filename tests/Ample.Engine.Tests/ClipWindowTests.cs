using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Engine.Midi;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary><c>offset -2bars</c> on a midi-clip (<see cref="ClipWindow"/>): the renderer, the note flow and a clip that reads it give the same notes, as spec-tests/clip-placements/window.json
/// says.</summary>
public sealed class ClipWindowTests
{
    private const string Head = "composition \"p\" { ample 4  tempo 120  master-seed 1 }\n\n";

    public static TheoryData<string> Names() => [.. Cases().Select(c => c.GetProperty("name").GetString()!)];

    private static List<JsonElement> Cases()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "window.json")));
        return [.. read.RootElement.GetProperty("cases").EnumerateArray().Select(c => c.Clone())];
    }

    private static string Song(JsonElement one) =>
        Head.Replace("master-seed 1", "master-seed 1  " + (one.TryGetProperty("head", out JsonElement more) ? more.GetString() : string.Empty), StringComparison.Ordinal)
        + $"midi-clip clip {one.GetProperty("header").GetString()} {{\n  {string.Join("\n  ", one.GetProperty("body").EnumerateArray().Select(l => l.GetString()))}\n}}\n";

    private static string[] Wanted(JsonElement one) => [.. one.GetProperty("notes").EnumerateArray().Select(n => n.GetString()!)];

    [Theory]
    [MemberData(nameof(Names))]
    public async Task The_renderer_gives_what_the_case_says(string name)
    {
        JsonElement one = Cases().First(c => c.GetProperty("name").GetString() == name);
        List<(int Bar, string Text, bool Tie)> notes = await ClipPlacementTests.Rendered(Song(one));
        HashSet<int> gap = [.. GapNotes.GapBars(Parser.Parse(Song(one), EngineRig.Spec).Blocks[0])];   // PlayedNotes leaves those out behind the renderer
        Assert.Equal(Wanted(one).Order(StringComparer.Ordinal), notes.Where(n => !gap.Contains(n.Bar)).Select(n => n.Text).Order(StringComparer.Ordinal));
        Assert.False(notes[0].Tie);
    }

    public static TheoryData<string> Read() =>
        [.. Cases().Where(c => !(c.TryGetProperty("read", out JsonElement can) && !can.GetBoolean())).Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Read))]
    public void A_clip_that_reads_it_reads_what_is_heard(string name)
    {
        JsonElement one = Cases().First(c => c.GetProperty("name").GetString() == name);
        AmpleDocument doc = Parser.Parse(Song(one) + "\nmidi-clip up at 1 for 8 {\n  notes clip.notes |> transpose(12)\n}\n", EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        string text = doc.Blocks.First(b => b.Name == "up").Parameters.First(p => p.Name == "notes").Value;
        int last = Wanted(one).Max(n => int.Parse(n.Split(':')[0], System.Globalization.CultureInfo.InvariantCulture));
        string[] read = [.. text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(n => n.Split(':', ';')).Where(n => int.Parse(n[0], System.Globalization.CultureInfo.InvariantCulture) <= last)
            .Select(n => $"{n[0]}:{n[1]}:{n[2]}:{int.Parse(n[3], System.Globalization.CultureInfo.InvariantCulture) - 12}")];
        Assert.Equal(Wanted(one).Order(StringComparer.Ordinal), read.Order(StringComparer.Ordinal));
    }

    // a melody and chords have no list of notes (the tests of WriteOut and clip-notes read those), and a loop goes round before the bars are hidden
    public static TheoryData<string> Lists() => [.. Cases().Where(c => c.GetProperty("body").EnumerateArray().Select(l => l.GetString()!).ToArray() is var body
        && body.Any(l => l.StartsWith("notes ", StringComparison.Ordinal)) && !body.Any(l => l.StartsWith("loop ", StringComparison.Ordinal))).Select(c => c.GetProperty("name").GetString()!)];

    [Theory]
    [MemberData(nameof(Lists))]
    public async Task The_notes_that_a_window_shows_are_the_notes_that_are_heard(string name)
    {
        JsonElement one = Cases().First(c => c.GetProperty("name").GetString() == name);
        AmpleDocument doc = Parser.Parse(Song(one), EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        BlockNode clip = doc.Blocks[0];
        string seen = ClipWindow.Seen(doc.Project, clip)!;
        BlockNode shown = new() { Type = clip.Type, Name = clip.Name };
        shown.Parameters.AddRange(clip.Parameters.Where(p => p.Name != ClipWindow.Parameter).Select(p => p.Name == "notes" ? p with { Value = seen } : p));
        shown.Parts.AddRange(clip.Parts);
        Assert.Equal((await ClipPlacementTests.Rendered(Song(one))).Select(n => n.Text).Order(StringComparer.Ordinal),
            (await ClipPlacementTests.Rendered(doc, "clip", shown)).Select(n => n.Text).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_module_that_hides_bars_is_not_exported_as_MIDI()
    {
        string module = MidiMeterTests.Module();
        Assert.NotEmpty(MidiModuleExporter.Export(module, EngineRig.Spec).Bytes);
        int at = module.IndexOf("  notes", StringComparison.Ordinal);
        AmpleException refused = Assert.Throws<AmpleException>(() => MidiModuleExporter.Export(module.Insert(at, "  offset -1bars\n"), EngineRig.Spec));
        Assert.Equal("AMP5504", refused.DiagnosticCode);
        Assert.Contains("hides bars", refused.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("-2bars", 2)]
    [InlineData("-2 bars", 2)]
    [InlineData("\"-2 bars\"", 2)]
    [InlineData("-1 bar", 1)]
    [InlineData("0", 0)]
    [InlineData("2bars", null)]
    [InlineData("-2", null)]
    [InlineData("-1.5bars", null)]
    [InlineData("-2 beats", null)]
    [InlineData("-2s", null)]
    [InlineData("-999999bars", null)]
    [InlineData("-99999999999999999999bars", null)]
    [InlineData("auto(1:0, 2:-1)", null)]
    [InlineData("-2bars\n", 2)]
    public void Only_whole_bars_before_the_notes_are_read_and_anything_else_is_an_error(string value, int? hidden)
    {
        Assert.Equal(hidden, ClipWindow.Read(value));
        AmpleDocument doc = Parser.Parse(Head + $"midi-clip clip at 1 for 2 {{\n  offset {value.Trim()}\n  notes 1:0:1:60:96 3:0:1:62:96\n}}\n", EngineRig.Spec);
        Assert.Equal(hidden is null, doc.Diagnostics.Any(d => d.Code == "AMP2269" && d.Severity == Severity.Error));
        if (hidden is not null) Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_window_behind_the_last_note_says_so()
    {
        static AmpleDocument Read(string offset) => Parser.Parse(Head + $"midi-clip clip at 1 for 2 {{\n  offset {offset}\n  notes 1:0:1:60:96 3:0:1:62:96\n}}\n", EngineRig.Spec);
        Assert.Contains(Read("-3bars").Diagnostics, d => d.Code == "AMP2270" && d.Severity == Severity.Warning);
        Assert.DoesNotContain(Read("-2bars").Diagnostics, d => d.Code == "AMP2270");
    }

    [Fact]
    public void The_text_of_the_edits_is_read_back()
    {
        foreach (int hidden in new[] { 1, 2, 17, ClipWindow.Most }) Assert.Equal(hidden, ClipWindow.Read(ClipWindow.Text(hidden)));
        Assert.Equal("-2bars", ClipWindow.Text(2));
    }

    [Fact]
    public void A_clip_without_a_length_is_as_long_as_what_can_be_seen()
    {
        AmpleDocument doc = Parser.Parse(Head + "midi-clip clip at 1 for auto {\n  offset -2bars\n  notes 1:0:1:60:96 3:0:1:62:96 5:0:1:64:96\n}\n", EngineRig.Spec);
        Assert.Equal(3, doc.Blocks[0].Parts[0].Length);
    }

    // the sound of lead and the name of its take
    private static async Task<(byte[] Sound, string Notes)> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        async Task<byte[]> Data(string block, string role)
        {
            await using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!).Data.Single(d => d.Role == role).DataId);
            using MemoryStream all = new();
            await data.CopyToAsync(all);
            return all.ToArray();
        }

        return (await Data("lead", "audio"), System.Text.Encoding.UTF8.GetString(await Data("riff", "notes")));
    }

    [Fact]
    public async Task The_word_names_a_take_only_where_it_stands()
    {
        // a song of before the word keeps the names of its takes: the template has it, the plan of a clip without it says nothing
        async Task<string> Plan(string line)
        {
            using EngineRig rig = await EngineRig.CreateAsync();
            BuildReport report = await rig.Engine.BuildAsync(Parser.Parse(Head + $"midi-clip riff at 1 for 1 {{\n{line}  notes 1:0:1:60:96 2:0:1:62:96\n}}\n", EngineRig.Spec));
            return rig.Bank.GetPlan(rig.Bank.GetTake(report.Blocks.Single().TakeId!).PlanId).Plan.SettingsJson;
        }

        Assert.DoesNotContain("\"" + ClipWindow.Parameter + "\"", await Plan(string.Empty), StringComparison.Ordinal);
        Assert.Contains("\"" + ClipWindow.Parameter + "\"", await Plan("  offset -1bars\n"), StringComparison.Ordinal);
    }

    private const string Hidden = "1:0:1:48:100 2:2:1:50:100 ", Heard = "3:0:1:60:100;pan=20 3:2:2:62:90 4:0:1:64:100 5:1:1:65:100 6:0:2:67:80";
    private const string Moved = "1:0:1:60:100;pan=20 1:2:2:62:90 2:0:1:64:100 3:1:1:65:100 4:0:2:67:80";

    [Theory]
    [InlineData(4, "synth", "", "", "")]
    [InlineData(3, "synth", "", "", "")]
    [InlineData(1, "piano", "", "", "")]
    [InlineData(4, "piano", "", "", "tempo 90 at 12")]
    [InlineData(4, "synth", "at 11 for 4 ", "", "")]
    [InlineData(4, "synth", "at 11 for 1, 13 for 2 ", "", "")]
    [InlineData(4, "synth", "", "  bend auto(1:0, 5:100)\n", "  bend auto(1:50, 3:100)\n")]
    public async Task A_hidden_start_sounds_as_the_notes_that_are_left(int ample, string type, string places, string curve, string movedCurve)
    {
        // a later tempo is given in the place of the second curve: it stands in both songs
        string clock = movedCurve.StartsWith("tempo ", StringComparison.Ordinal) ? movedCurve : string.Empty;
        if (clock.Length > 0) movedCurve = curve;
        string lead = $"{type} lead at 11 for 4 {{\n  from riff.notes -> notes\n}}\n";
        string Song(string lines) => $"composition \"p\" {{ ample {ample}  tempo 120  master-seed 1  {clock} }}\n\nmidi-clip riff {places}{{\n{lines}}}\n\n" + lead;
        (byte[] sound, string notes) = await BuildAsync(Song($"  offset -2bars\n{curve}  notes {Hidden}{Heard}\n"));
        (byte[] wanted, string left) = await BuildAsync(Song($"{movedCurve}  notes {Moved}\n"));
        Assert.Equal(left, notes);
        Assert.Equal(wanted, sound);
        Assert.True(sound.Distinct().Count() > 100, "nothing sounds");
    }

    [Fact]
    public void A_curve_begins_where_the_window_cuts_it()
    {
        using JsonDocument read = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "clip-placements", "window.json")));
        static int[][] Lists(JsonElement list) => [.. list.EnumerateArray().Select(p => p.EnumerateArray().Select(n => n.GetInt32()).ToArray())];
        foreach (JsonElement one in read.RootElement.GetProperty("curves").EnumerateArray())
        {
            IReadOnlyList<(long Sample, int Value)> made = ClipCurves.Again([.. Lists(one.GetProperty("points")).Select(p => ((long)p[0], p[1]))],
                [.. Lists(one.GetProperty("places")).Select(p => new ClipPlace(p[0], p[1], p[2]))], 100);
            Assert.Equal((one.GetProperty("name").GetString(), string.Join(' ', Lists(one.GetProperty("again")).Select(p => $"{p[0]}:{p[1]}"))),
                (one.GetProperty("name").GetString(), string.Join(' ', made.Select(p => $"{p.Sample}:{p.Value}"))));
        }
    }

    [Theory]
    [InlineData("melody \"c4:4 d4:4\"", 1, false)]
    [InlineData("melody \"c4:4 d4:4\"", 2, true)]
    [InlineData("melody \"c4:4 d4:4\"\n  loop on", 2, false)]
    [InlineData("chords C F", 5, false)]
    [InlineData("chords C F\n  loop off", 2, true)]
    [InlineData("ppq 480\n  notes 1:0:480:60:96 2:0:480:62:96", 1, false)]
    [InlineData("ppq 480\n  notes 1:0:480:60:96 2:0:480:62:96", 2, true)]
    public void A_melody_chords_and_ticks_say_it_too(string body, int hidden, bool silent)
    {
        AmpleDocument doc = Parser.Parse(Head + $"midi-clip clip at 1 for 2 {{\n  offset {ClipWindow.Text(hidden)}\n  {body}\n}}\n", EngineRig.Spec);
        Assert.Equal(silent, doc.Diagnostics.Any(d => d.Code == "AMP2270"));
    }
}
