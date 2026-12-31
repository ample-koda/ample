using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Choke groups of the sampler 2.0 across blocks (knowledge L6, Q13): <c>choke { group hats  cuts hats }</c> on two samplers makes their notes cut each other,
/// a group is a number or a name (the same reader as the <c>group</c> and <c>cuts</c> of a zone), and the cut lands on the same sample in a full build and a range.
/// </summary>
[Trait("Category", "Sampler")]
public sealed class ChokeGroupTests : IDisposable
{
    private const int Rate = 44100;
    private const int Bar = Rate * 2;   // 120 BPM, 4 beats
    private const int Beat = Bar / 4;
    private readonly string folder = Directory.CreateTempSubdirectory("ample-choke-group-").FullName;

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

    // a long, steady sound (3 s): it still rings where any later note starts, so every cut is visible
    private static short[] Ring() => [.. Enumerable.Range(0, 3 * Rate).Select(i => (short)(8000 + (i % 100)))];

    private async Task<(string Root, BuildEngine Engine, Takebank Bank)> RigAsync()
    {
        string root = Path.Combine(folder, "p" + Guid.NewGuid().ToString("N")[..8]);
        PhysicalFileSystem fs = new();
        using OpenProject p = await ProjectStore.CreateAsync(fs, new SystemClock(), new GuidV7Generator(), root, "proj");
        Takebank bank = Takebank.Open(fs, new SystemClock(), root);
        Directory.CreateDirectory(Path.Combine(root, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "open.wav"), Wav.Encode(Ring(), Rate));
        await File.WriteAllBytesAsync(Path.Combine(root, "samples", "closed.wav"), Wav.Encode(Ring(), Rate));
        return (root, new BuildEngine(bank, EngineRig.Spec, p.Manifest.Id, root), bank);
    }

    // an open hat on beat 1 of bar 1, a closed hat on beat 3 of bar 1 and on beat 2 of bar 2; open and closed are two blocks
    private static string Song(string openChoke, string closedChoke, string extra = "") =>
        "composition \"s\" { ample 2  tempo 120  master-seed 1 }\n"
        + "midi-clip o at 1 for 2 {\n  notes 1:0:1:46:127\n}\n"
        + "midi-clip c at 1 for 2 {\n  notes 1:2:0.25:42:127 2:1:0.25:42:127\n}\n"
        + "sampler open at 1 for 2 {\n  from o.notes -> notes\n  file samples/open.wav\n  root 46\n" + openChoke + "}\n"
        + "sampler closed at 1 for 2 {\n  from c.notes -> notes\n  file samples/closed.wav\n  root 42\n" + closedChoke + "}\n"
        + extra
        + "master out {\n  from open.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc;
    }

    private static async Task<short[]> Take(BuildEngine engine, Takebank bank, AmpleDocument doc, string block, BuildOptions? options = null)
    {
        BuildReport report = await engine.BuildAsync(doc, options ?? new BuildOptions());
        BlockResult r = report.Blocks.Single(b => b.Block == block);
        Assert.True(r.Status is "rendered" or "cached", r.Status + ": " + r.Message);
        TakeRecord take = bank.GetTake(r.TakeId!);
        await using Stream data = bank.OpenData(take.Data.First(d => d.Role is "audio" or "out").DataId);
        using MemoryStream ms = new();
        await data.CopyToAsync(ms);
        return Wav.Decode(ms.ToArray()).Samples;
    }

    [Theory]
    [InlineData("0", "")]
    [InlineData("", "")]
    [InlineData("7", "7")]
    [InlineData("128", "128")]
    [InlineData("hats", "hats")]
    [InlineData("Open-Hats", "open-hats")]
    [InlineData("\"hats\"", "hats")]
    [InlineData("129", null)]
    [InlineData("-1", null)]
    [InlineData("1.5", null)]
    [InlineData("two words", null)]
    [InlineData("9hats", null)]
    public void A_group_is_a_number_or_a_name(string written, string? key)
    {
        bool ok = ChokeGroup.TryRead(written, out string read, out string? error);
        Assert.Equal(key is not null, ok);
        if (key is not null) Assert.Equal(key, read);
        else Assert.False(string.IsNullOrEmpty(error));
    }

    // the zone and the block read a group with the one reader: a value is taken or refused the same way by both
    [Theory]
    [InlineData("hats", true)]
    [InlineData("3", true)]
    [InlineData("129", false)]
    [InlineData("two words", false)]
    public async Task The_zone_and_the_block_read_a_group_alike(string group, bool ok)
    {
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        string value = group.Contains(' ', StringComparison.Ordinal) ? "\"" + group + "\"" : group;
        string zone = $"  zone 1 {{ file samples/open.wav  keys 0-127  root 46  group {value}  cuts {value} }}\n";
        foreach (string body in new[] { zone, $"  choke {{ group {value}  cuts {value} }}\n" })
        {
            BuildReport report = await engine.BuildAsync(Parse(Song(body, string.Empty)));
            BlockResult open = report.Blocks.Single(b => b.Block == "open");
            Assert.True(ok == (open.Status is "rendered" or "cached"), body + ": " + open.Status + " " + open.Message);
            if (!ok) Assert.Contains("group", open.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Two_hats_in_one_group_cut_each_other_at_the_sample_where_the_cutting_note_starts()
    {
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        short[] free = await Take(engine, bank, Parse(Song("  choke { fade 5 ms }\n", string.Empty)), "open");
        short[] grouped = await Take(engine, bank, Parse(Song(Group, Group)), "open");
        // the same cut as a written link from the closed notes (the choke input of 2.0): one rule
        short[] linked = await Take(engine, bank, Parse(Song("  choke { fade 5 ms }\n  from c.notes -> choke\n", string.Empty)), "open");
        Assert.Equal(linked, grouped);
        int cutAt = 2 * Beat, fade = Rate * 5 / 1000;
        Assert.Equal(free[..cutAt], grouped[..cutAt]);
        Assert.True(Math.Abs((int)grouped[cutAt + (fade / 2)]) < Math.Abs((int)free[cutAt + (fade / 2)]));
        Assert.All(grouped[(cutAt + fade)..], v => Assert.Equal(0, v));
        // the numbers 1/1 are the same group as the names
        Assert.Equal(grouped, await Take(engine, bank, Parse(Song("  choke { group 1  cuts 1  fade 5 ms }\n", "  choke { group 1  cuts 1 }\n")), "open"));
        // the open hat names hats as its group, the closed one cuts another group: nothing is cut (mutation of the group check)
        Assert.Equal(free, await Take(engine, bank, Parse(Song(Group, "  choke { group ride  cuts ride }\n")), "open"));
        // the closed hat cuts the open hat but is in no group itself: open:hat in one direction only
        short[] oneWay = await Take(engine, bank, Parse(Song("  choke { group open  fade 5 ms }\n", "  choke { cuts open }\n")), "open");
        Assert.Equal(grouped, oneWay);
        short[] closedFree = await Take(engine, bank, Parse(Song("  choke { group open  fade 5 ms }\n", "  choke { cuts open }\n")), "closed");
        short[] closedAlone = await Take(engine, bank, Parse(Song(string.Empty, "  choke { }\n")), "closed");
        Assert.Equal(closedAlone, closedFree);
    }

    [Fact]
    public async Task Two_peers_of_a_group_both_cut()
    {
        // review of #2060: the notes of every peer reach the group (an input takes one source, AMP2008, so two clips come through two samplers)
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        string one = Song(Group, Group).Replace("notes 1:0:1:46:127", "notes 1:0:1:46:127 2:0:1:46:127", StringComparison.Ordinal);
        string two = one.Replace("notes 1:2:0.25:42:127 2:1:0.25:42:127", "notes 1:2:0.25:42:127", StringComparison.Ordinal)
            + "midi-clip c2 at 1 for 2 {\n  notes 2:1:0.25:42:127\n}\n"
            + "sampler pedal at 1 for 2 {\n  from c2.notes -> notes\n  file samples/closed.wav\n  root 42\n" + Group + "}\n";
        short[] together = await Take(engine, bank, Parse(one), "open");
        Assert.Equal(0, together[Bar + Beat + (Rate * 5 / 1000)]);
        Assert.Equal(together, await Take(engine, bank, Parse(two), "open"));
    }

    [Fact]
    public async Task Group_and_cuts_alike_cut_the_own_sound_as_self_on()
    {
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        short[] self = await Take(engine, bank, Parse(Song(string.Empty, "  choke { self on  fade 5 ms }\n")), "closed");
        Assert.Equal(self, await Take(engine, bank, Parse(Song(string.Empty, "  choke { group 4  cuts 4  fade 5 ms }\n")), "closed"));
        Assert.NotEqual(self, await Take(engine, bank, Parse(Song(string.Empty, "  choke { group 4  cuts 5  fade 5 ms }\n")), "closed"));
    }

    [Fact]
    public async Task A_range_that_starts_while_the_open_hat_rings_cuts_it_on_the_same_sample()
    {
        // the open hat starts in bar 1 and rings into bar 2; the range is bar 2 only and the closed hat of bar 2 must still cut it
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        string song = Song(Group, Group).Replace("notes 1:2:0.25:42:127 2:1:0.25:42:127", "notes 2:1:0.25:42:127", StringComparison.Ordinal);
        short[] full = await Take(engine, bank, Parse(song), "open");
        short[] range = await Take(engine, bank, Parse(song), "open", new BuildOptions(Range: new BarRange(2, 1)));
        Assert.Equal(full, range);   // a sampler renders its own bars in a range build too: the hat of bar 1 is in it
        int cutAt = Bar + Beat;
        Assert.Equal(0, range[cutAt + (Rate * 5 / 1000)]);
        Assert.NotEqual(0, full[cutAt - 1]);
        Assert.Equal(0, full[cutAt + (Rate * 5 / 1000)]);
    }

    [Fact]
    public async Task An_echo_after_a_cut_hat_keeps_ringing()
    {
        // the cut is in the sampler: a delay after it still repeats what the hat played before the cut
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        const string Delay = "delay echo at 1 for 2 {\n  from open.audio -> audio\n  time 1/4\n  feedback 50 %\n  mix 50 %\n}\n";
        short[] echo = await Take(engine, bank, Parse(Song(Group, Group, Delay)), "echo");
        int cutAt = 2 * Beat, fade = Rate * 5 / 1000;
        short[] dry = await Take(engine, bank, Parse(Song(Group, Group)), "open");
        Assert.All(dry[(cutAt + fade)..Bar], v => Assert.Equal(0, v));
        Assert.Contains(echo[(cutAt + fade)..Bar], v => v != 0);
    }

    // a note of the closed hat in bar 2, where the closed hat has no clip: from ample 4 it is not heard, so it does not cut either
    [Theory]
    [InlineData(4, "", false)]
    [InlineData(3, "", true)]
    [InlineData(4, "  gap-notes ample-legacy-v0.3.2\n", true)]
    public async Task A_note_in_a_gap_of_the_other_sampler_cuts_nothing(int ample, string word, bool cuts)
    {
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        (string root, BuildEngine engine, Takebank bank) = await RigAsync();
        string song = Song(Group, Group + word).Replace("ample 2 ", $"ample {ample}  takes 16 ", StringComparison.Ordinal)
            .Replace("midi-clip c at 1 for 2 {\n  notes 1:2:0.25:42:127 2:1:0.25:42:127", "midi-clip c at 1 for 3 {\n  notes 2:1:0.25:42:127", StringComparison.Ordinal)
            .Replace("notes 1:0:1:46:127", "notes 2:0:1:46:127", StringComparison.Ordinal)
            .Replace("sampler closed at 1 for 2", "sampler closed at 1 for 1, 3 for 1", StringComparison.Ordinal);
        AmpleDocument doc = Parse(song);
        BuildReport report = await engine.BuildAsync(doc);
        short[] open = await Take(engine, bank, doc, "open");
        Assert.NotEqual(0, open[Bar + Beat - 1]);
        Assert.Equal(cuts, open[Bar + Beat + (Rate * 5 / 1000)] == 0);

        // live play from the segments is the build
        byte[] Notes(string clip)
        {
            using Stream data = bank.OpenData(bank.GetTake(report.Blocks.Single(b => b.Block == clip).TakeId!).Data.Single(d => d.Role == "notes").DataId);
            using MemoryStream all = new();
            data.CopyTo(all);
            return all.ToArray();
        }

        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["o"] = Notes("o"), ["c"] = Notes("c") };
        Ample.Engine.Segments.SegmentPlanner planner = new(EngineRig.Spec, doc, notes, 3, PulseSegmentPlannerTests.FromStart) { ProjectRoot = root };
        Assert.Equal(0, PulseSegmentPlannerTests.Differ(planner.Range("open", 0, open.Length), [open, open], 0, open.Length));

        // the take is another one when the gap of the other sampler goes away
        string whole = report.Blocks.Single(b => b.Block == "open").TakeId!;
        BuildReport filled = await engine.BuildAsync(Parse(song.Replace("at 1 for 1, 3 for 1", "at 1 for 3", StringComparison.Ordinal)));
        Assert.Equal(cuts, whole == filled.Blocks.Single(b => b.Block == "open").TakeId);
    }

    // the closed hat is held over its gap: it begins again behind it, and that start cuts
    [Fact]
    public async Task A_note_that_is_held_over_the_gap_cuts_where_it_begins_again()
    {
        const string Group = "  choke { group hats  cuts hats  fade 5 ms }\n";
        (_, BuildEngine engine, Takebank bank) = await RigAsync();
        string song = Song(Group, Group).Replace("ample 2 ", "ample 4  takes 16 ", StringComparison.Ordinal)
            .Replace("midi-clip c at 1 for 2 {\n  notes 1:2:0.25:42:127 2:1:0.25:42:127", "midi-clip c at 1 for 3 {\n  melody \"f#2:12\"", StringComparison.Ordinal)
            .Replace("notes 1:0:1:46:127", "notes 2:2:2:46:127", StringComparison.Ordinal)
            .Replace("midi-clip o at 1 for 2", "midi-clip o at 1 for 3", StringComparison.Ordinal).Replace("sampler open at 1 for 2", "sampler open at 1 for 3", StringComparison.Ordinal)
            .Replace("sampler closed at 1 for 2", "sampler closed at 1 for 1, 3 for 1", StringComparison.Ordinal);
        short[] open = await Take(engine, bank, Parse(song), "open");
        Assert.NotEqual(0, open[(2 * Bar) - 1]);
        Assert.Equal(0, open[(2 * Bar) + (Rate * 5 / 1000)]);
    }
}
