using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Choke groups of drum voices across blocks (knowledge L6, Q13): <c>voice open { choke { group hats } }</c> puts a voice of a drums or drum-voice block
/// in a group of the song, and <c>voice pedal { choke { cuts hats } }</c> on a voice of another block, or <c>choke { cuts hats }</c> on a sampler 2.0,
/// cuts it on the sample where the hit or note starts; the same reader as the sampler, a full build and a range alike.
/// </summary>
[Trait("Category", "Sampler")]
public sealed class DrumChokeGroupTests : IDisposable
{
    private const int Rate = 44100;
    private const int Bar = Rate * 2;   // 120 BPM, 4 beats
    private const int Beat = Bar / 4;
    private const int KitFade = Rate * 7 / 1000;   // the choke fade of a kit without choke-fade
    private readonly string folder = Directory.CreateTempSubdirectory("ample-drum-choke-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private async Task<(BuildEngine Engine, Takebank Bank)> RigAsync()
    {
        string root = Path.Combine(folder, "p" + Guid.NewGuid().ToString("N")[..8]);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        short[] ring = [.. Enumerable.Range(0, 3 * Rate).Select(i => (short)(8000 + (i % 100)))];
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "open.wav"), Wav.Encode(ring, Rate));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "closed.wav"), Wav.Encode(ring, Rate));
        return (new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank);
    }

    // an open hat (block hats) on beat 1 of every bar that rings past the bar, a pedal hat (block feet) on beat 3 of every bar
    private static string Song(string openChoke, string pedalChoke, string extra = "", string feetPattern = "pedal:........x.......") =>
        "composition \"s\" { ample 2  tempo 120  master-seed 1 }\n"
        + "drum-voice hats at 1 for 2 {\n  pattern \"open:x...............\"\n  voice open { preset 808-open-hat  noise-decay 1600ms  decay 1900ms" + openChoke + " }\n}\n"
        + "drum-voice feet at 1 for 2 {\n  pattern \"" + feetPattern + "\"\n  voice pedal { preset 808-hat  decay 28ms" + pedalChoke + " }\n}\n"
        + extra
        + "mixer mix {\n  from hats.audio -> audio1\n  from feet.audio -> audio2\n}\n"   // an input takes one source (AMP2008)
        + "master out {\n  from mix.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static async Task<BlockResult> Result(BuildEngine engine, AmpleDocument doc, string block, BuildOptions? options = null) =>
        (await engine.BuildAsync(doc, options ?? new BuildOptions())).Blocks.Single(b => b.Block == block);

    private static async Task<short[]> Take(BuildEngine engine, Takebank bank, AmpleDocument doc, string block, BuildOptions? options = null)
    {
        BlockResult r = await Result(engine, doc, block, options);
        Assert.True(r.Status is "rendered" or "cached", r.Status + ": " + r.Message);
        TakeRecord take = bank.GetTake(r.TakeId!);
        await using Stream data = bank.OpenData(take.Data.First(d => d.Role == "audio").DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        return Wav.Decode(ms.ToArray()).Samples;
    }

    // a cut at the frame `at` where the cutting hit starts: a kit fades the hit out over the frames before it (SampledInstruments' kit pass), a sampler
    // fades it out over the frames after it (OneShotSampler.Choke)
    private static void CutAt(short[] free, short[] cut, int at, int fade, bool fadeBefore)
    {
        int same = fadeBefore ? at - fade : at, silent = fadeBefore ? at : at + fade;
        Assert.Equal(free[..same], cut[..same]);
        Assert.NotEqual(free[same..silent], cut[same..silent]);
        Assert.Contains(free[silent..(silent + 2000)], v => v != 0);
        Assert.All(cut[silent..Bar], v => Assert.Equal(0, v));
    }

    // the first frame of a take that sounds from `from` on: where a hit really starts (a drum-voice hit sounds a few frames before its grid step)
    private static int Onset(short[] take, int from) => Array.FindIndex(take, from, v => v != 0);

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_pedal_of_another_drum_block_cuts_the_open_hat_where_it_starts()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        short[] free = await Take(engine, bank, Parse(Song(string.Empty, string.Empty)), "hats");
        short[] cut = await Take(engine, bank, Parse(Song("  choke { group hats }", "  choke { cuts hats }")), "hats");
        int pedal = Onset(await Take(engine, bank, Parse(Song(string.Empty, string.Empty)), "feet"), Beat);
        Assert.InRange(pedal, (2 * Beat) - 16, 2 * Beat);
        CutAt(free, cut, pedal, KitFade, fadeBefore: true);
        // a number is a group as well; another group cuts nothing (mutation of the group check)
        Assert.Equal(cut, await Take(engine, bank, Parse(Song("  choke { group 7 }", "  choke { cuts 7 }")), "hats"));
        Assert.Equal(free, await Take(engine, bank, Parse(Song("  choke { group hats }", "  choke { cuts ride }")), "hats"));
        // the pedal itself sounds as before: it is in no group
        Assert.Equal(
            await Take(engine, bank, Parse(Song(string.Empty, string.Empty)), "feet"),
            await Take(engine, bank, Parse(Song("  choke { group hats }", "  choke { cuts hats }")), "feet"));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_drum_pedal_cuts_a_sampler_and_a_sampler_cuts_a_drum_voice()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        const string Sampler = "midi-clip o at 1 for 2 {\n  notes 1:0:1:46:127\n}\n"
            + "sampler sopen at 1 for 2 {\n  from o.notes -> notes\n  file samples/open.wav\n  root 46\n  choke { group hats  fade 5 ms }\n}\n";
        short[] samplerFree = await Take(engine, bank, Parse(Song(string.Empty, string.Empty, Sampler)), "sopen");
        short[] samplerCut = await Take(engine, bank, Parse(Song(string.Empty, "  choke { cuts hats }", Sampler)), "sopen");
        int pedal = Onset(await Take(engine, bank, Parse(Song(string.Empty, string.Empty, Sampler)), "feet"), Beat);
        CutAt(samplerFree, samplerCut, pedal, Rate * 5 / 1000, fadeBefore: false);

        const string Closed = "midi-clip c at 1 for 2 {\n  notes 1:2:0.25:42:127\n}\n"
            + "sampler closed at 1 for 2 {\n  from c.notes -> notes\n  file samples/closed.wav\n  root 42\n  choke { cuts hats }\n}\n";
        short[] free = await Take(engine, bank, Parse(Song(string.Empty, string.Empty, Closed, "pedal:................")), "hats");
        short[] cut = await Take(engine, bank, Parse(Song("  choke { group hats }", string.Empty, Closed, "pedal:................")), "hats");
        int closedAt = Onset(await Take(engine, bank, Parse(Song(string.Empty, string.Empty, Closed, "pedal:................")), "closed"), Beat);
        Assert.Equal(2 * Beat, closedAt);
        CutAt(free, cut, closedAt, KitFade, fadeBefore: true);
    }

    [Fact]
    public void A_hit_of_a_render_that_starts_at_a_later_bar_is_written_at_its_bar_of_the_song()
    {
        // the build renders a drum block from bar 1, but a render that starts later (a segment) must still write the song's bar: a reader from bar 1
        // finds the hit on the same sample
        AmpleDocument doc = Parse(Song(string.Empty, "  choke { cuts hats }"));
        BlockNode feet = doc.Blocks.Single(b => b.Name == "feet");
        RenderRequest Request(int firstBar) =>
            new(feet, EngineRig.Spec.Templates["drum-voice"], Rate, Bar, firstBar, 1, new HashSet<int>([firstBar]), new Dictionary<string, byte[]>(), 0, folder);
        RenderOutput written = Assert.Single(ChokeTimes.Outputs(Request(3), [(100, "pedal")]));
        Assert.Contains("\"bar\":3,", System.Text.Encoding.UTF8.GetString(written.Data), StringComparison.Ordinal);
        Assert.Equal([(2L * Bar) + 100], ChokeTimes.Read(Request(1) with { BarCount = 4 }, written.Data, before: false));
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Self_on_cuts_the_own_hit_and_group_and_cuts_alike_do_the_same()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        string twice(string choke) => Song(choke, string.Empty).Replace("open:x...............", "open:x.......x.......", StringComparison.Ordinal);
        short[] free = await Take(engine, bank, Parse(twice(string.Empty)), "hats");
        short[] self = await Take(engine, bank, Parse(twice("  choke { self on }")), "hats");
        // the first hit fades out over the kit fade before the frame where the second one starts
        string secondOnly = Song(string.Empty, string.Empty).Replace("open:x...............", "open:........x.......", StringComparison.Ordinal);
        int second = Onset(await Take(engine, bank, Parse(secondOnly), "hats"), 0);
        Assert.InRange(second, (2 * Beat) - 16, 2 * Beat);
        Assert.Equal(free[..(second - KitFade)], self[..(second - KitFade)]);
        Assert.NotEqual(free[(second - KitFade)..second], self[(second - KitFade)..second]);
        Assert.Equal(self, await Take(engine, bank, Parse(twice("  choke { group 3  cuts 3 }")), "hats"));
        Assert.Equal(free, await Take(engine, bank, Parse(twice("  choke { group 3  cuts 4 }")), "hats"));
    }

    [Fact]
    public async Task A_range_that_starts_while_the_open_hat_rings_is_cut_on_the_same_sample()
    {
        (BuildEngine engine, Takebank bank) = await RigAsync();
        // bar 1 has no pedal, bar 2 a pedal on its third step: the open hat of bar 1 rings into the range and is cut there
        const string Written = "  pattern \"x\"";
        const string Patterns = "  patterns \"a=pedal:................ / b=pedal:..x.............\"\n  song \"a b\"";
        string song = Song("  choke { group hats }", "  choke { cuts hats }", feetPattern: "x").Replace(Written, Patterns, StringComparison.Ordinal);
        AmpleDocument doc = Parse(song);
        short[] full = await Take(engine, bank, doc, "hats");
        // a drum block's take runs from bar 1 in a range build too (the range is cut from it later), so it is the take of the full build
        short[] range = await Take(engine, bank, doc, "hats", new BuildOptions(Range: new BarRange(2, 1)));
        Assert.Equal(full, range);
        int pedal = Onset(await Take(engine, bank, doc, "feet"), Bar);
        Assert.InRange(pedal, Bar + (Beat / 2) - 16, Bar + (Beat / 2));
        Assert.All(full[pedal..(2 * Bar)], v => Assert.Equal(0, v));
        Assert.Contains(full[(pedal - KitFade)..pedal], v => v != 0);
    }

    // the same reader as the sampler (ChokeGroupTests.The_zone_and_the_block_read_a_group_alike): a value is taken or refused alike
    [Theory]
    [InlineData("hats", true)]
    [InlineData("3", true)]
    [InlineData("129", false)]
    [InlineData("two words", false)]
    public async Task A_drum_voice_reads_a_group_as_the_sampler_does(string group, bool ok)
    {
        (BuildEngine engine, _) = await RigAsync();
        string value = group.Contains(' ', StringComparison.Ordinal) ? "\"" + group + "\"" : group;
        BlockResult hats = await Result(engine, Parse(Song($"  choke {{ group {value} }}", string.Empty)), "hats");
        Assert.True(ok == (hats.Status is "rendered" or "cached"), hats.Status + " " + hats.Message);
        if (!ok) Assert.Contains("group", hats.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_drum_blocks_that_cut_each_other_are_refused_with_a_reason()
    {
        (BuildEngine engine, _) = await RigAsync();
        BlockResult r = await Result(engine, Parse(Song("  choke { group hats  cuts feet }", "  choke { group feet  cuts hats }")), "hats");
        Assert.Equal("failed", r.Status);
        Assert.Contains("belong in one block", r.Message, StringComparison.Ordinal);
    }
}
