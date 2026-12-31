using System.Runtime.InteropServices;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A clip that is cut and pasted on other bars, or twice, sounds as it did: the same samples, moved by the bars (clip.paste).</summary>
public sealed class ClipPasteSoundTests
{
    private const int Bar = 88200;   // frames, at tempo 120
    private const string Notes = "  melody \"a2:4 f2:4 c3:4 r:4 e3:4 g2:4 d3:4 r:4\"\n";

    private const string List = "  notes 1:0:2:45:96 2:0:3:41:90 3:1:1:48:80 5:0:3:52:96 6:0:2:43:70 7:2:1:50:99\n";
    private const string Chords = "  chords Am F C G Em Dm F C\n  bars 8\n";

    private static string Song(string places = "5 for 4 as verse, 9 for 4 as chorus", string notes = Notes, string clip = "midi-clip riff") =>
        "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + clip + " {\n" + notes + "}\n\n"
        + "synth lead at " + places + " {\n  wave saw\n  from riff.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    internal static SongEditContext Context => new(EngineRig.Spec, EngineRig.Parse, () => new ParseOptions());

    internal static async Task<byte[][]> Bars(string text)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });   // as a build reads it
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        byte[] wav = rig.Master(report);
        int data = wav.AsSpan().IndexOf("data"u8) + 8, frame = BitConverter.ToInt16(wav, wav.AsSpan().IndexOf("fmt "u8) + 20);
        return [.. wav[data..].Chunk(Bar * frame)];
    }

    // the text after the clip is taken away, as the Cut of both Studios does it
    private static string Cut(string text, int part)
    {
        string places = string.Join(", ", Parts(text).Where((_, k) => k != part).Select(p => $"{p.At} for {p.Length}" + (p.Name.Length > 0 ? " as " + p.Name : string.Empty)));
        return string.Join('\n', text.Split('\n').Select(l => l.StartsWith("synth lead at ", StringComparison.Ordinal) ? $"synth lead at {places} {{" : l));
    }

    private static List<Part> Parts(string text) => [.. EngineRig.Parse(text).Blocks.First(b => b.Name == "lead").Parts];

    // every sample of the four bars, but the first one: that is silent where a block begins to sound. With rings the last chord of the bar before, which no clip plays,
    // is heard for a moment at the start (what a build does with every clip after a gap), and its tail is a rounding after that
    private static void Same(byte[][] before, int from, byte[][] after, int to, bool rings = false)
    {
        Assert.Contains(before[from - 1], b => b != 0);   // it sounds at all, also where some bars of it are silent
        for (int bar = 0; bar < 4; bar++)
        {
            ReadOnlySpan<float> was = MemoryMarshal.Cast<byte, float>(before[from - 1 + bar]), now = MemoryMarshal.Cast<byte, float>(after[to - 1 + bar]);
            float most = 0;
            for (int i = bar > 0 ? 0 : rings ? Bar / 2 : 1; i < was.Length; i++) most = Math.Max(most, Math.Abs(was[i] - now[i]));
            Assert.True(most <= (rings ? 0.0005f : 0), $"bar {to + bar} is not bar {from + bar} of the song before: {most}");
        }
    }

    [Theory]
    [InlineData(Notes, 0, 5, 13)]    // the first clip: the count of the notes moves with it
    [InlineData(Notes, 0, 5, 17)]
    [InlineData(Notes, 0, 5, 1)]     // in front of the clip that is left; the second one on its old bar
    [InlineData(Notes, 1, 9, 13)]    // the last clip
    [InlineData(Notes, 1, 9, 25)]
    [InlineData(List, 0, 5, 13)]
    [InlineData(List, 1, 9, 17)]
    [InlineData(Chords, 0, 5, 20)]    // a chord rings on into the next bar: here every clip has silence before it
    [InlineData(Chords, 1, 12, 20)]
    public async Task A_cut_clip_sounds_the_same_on_other_bars_also_the_second_time(string notes, int part, int from, int at)
    {
        string song = Song(notes == Chords ? "5 for 4 as verse, 12 for 4 as chorus" : "5 for 4 as verse, 9 for 4 as chorus", notes), cut = Cut(song, part);
        SongEditResult once = ClipEdits.Paste(cut, Context, "lead", at, song, part, cut: true);
        Assert.True(once.Ok, once.Error);
        int next = at + (notes == Chords ? 8 : 4);
        // the second paste is of the clip that was pasted: the text and the number after the first one
        int pasted = Parts(once.Text!).FindIndex(p => p.At == at);
        Assert.Equal(Parts(song)[part].Name, Parts(once.Text!)[pasted].Name);
        SongEditResult twice = ClipEdits.Paste(once.Text!, Context, "lead", next, once.Text!, pasted, cut: true);
        Assert.True(twice.Ok, twice.Error);
        byte[][] before = await Bars(song), left = await Bars(cut), after = await Bars(twice.Text!);
        bool rings = notes == Chords;
        Same(before, from, after, at, rings);
        Same(before, from, after, next, rings);
        // the clip that stayed sounds as it did after the Cut
        int stays = from != 5 ? 5 : notes == Chords ? 12 : 9;
        Same(left, stays, after, stays, rings);
    }

    [Fact]
    public async Task A_cut_clip_whose_notes_begin_again_sounds_the_same_on_other_bars()
    {
        string one = Song("5 for 4 as verse", "  melody \"a2:4 f2:4 c3:4 r:4\"\n");
        string song = ClipRepeats.Repeat(one, Context, "lead", 9, restart: true).Text!;
        Assert.Contains("placements restart", song, StringComparison.Ordinal);
        SongEditResult made = ClipEdits.Paste(Cut(song, 0), Context, "lead", 17, song, 0, cut: true);
        Assert.True(made.Ok, made.Error);
        Same(await Bars(song), 5, await Bars(made.Text!), 17);
    }

    [Theory]
    [InlineData(Notes)]
    [InlineData(Chords)]
    public async Task A_repeat_in_front_of_a_clip_leaves_the_sound_of_that_clip(string notes)
    {
        string song = Song("9 for 4", notes);
        SongEditResult made = ClipRepeats.Repeat(song, Context, "lead", 1);
        Assert.True(made.Ok, made.Error);
        byte[][] before = await Bars(song), after = await Bars(made.Text!);
        Same(before, 9, after, 1, notes == Chords);
        Same(before, 9, after, 9, notes == Chords);
    }

    [Fact]
    public async Task A_repeat_past_bars_of_another_meter_sounds_as_the_clip()
    {
        // 16 bars of 4/4, 4 of 3/4, 4 of 4/4: bar 25 begins after 92 beats, 23 times four
        string song = Song("5 for 4", "  notes tune.notes |> transpose(2)\n  bars 4\n").Replace("tempo 120", "tempo 120  meter 3/4 at 17  meter 4/4 at 21", StringComparison.Ordinal)
            + "\nmidi-clip tune {\n" + Notes + "}\n";
        SongEditResult made = ClipRepeats.Repeat(song, Context, "lead", 25);
        Assert.True(made.Ok, made.Error);
        Same(await Bars(song), 5, await Bars(made.Text!), 24);
    }
}
