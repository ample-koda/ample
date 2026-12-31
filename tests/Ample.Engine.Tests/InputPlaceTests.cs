using System.Runtime.InteropServices;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A sound that begins later is heard at its own bar behind a send without a placement, from ample 4 on (<see cref="InputPlaces"/>). A song of ample 1 to 3 and a send with the word
/// keep every sound on bar 1, sample for sample.
/// </summary>
[Trait("Category", "Engine")]
public sealed class InputPlaceTests
{
    private const string Keep = "  input-place ample-legacy-v0.3.2\n", Levels = "  levels 0 0\n",
        Notes = "  notes 1:0:3:60:100 2:0:3:64:100 3:0:3:67:100 4:0:3:72:100\n", Low = "  notes 1:0:3:36:100 2:0:3:38:100 3:0:3:40:100 4:0:3:41:100\n";

    private const string One = "  from lead.audio -> audio1\n", Two = One + "  from low.audio -> audio2\n";

    // two instruments, a send, and a mixer behind it (sum) or with the same sounds straight into it (dry)
    private static string Song(int ample, string lines, string ins = One, string clip = "at 5 for 4", string own = "at 5 for 4", string place = "", string after = "", string from = "feed.through") =>
        $"composition \"x\" {{ ample {ample}{(ample > 2 ? "  takes 16" : string.Empty)}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip riff {clip} {{\n{Notes}}}\nsynth lead {own} {{\n  wave sine\n  gain -12 dB\n  from riff.notes -> notes\n}}\n"
        + $"midi-clip deep at 1 for 4 {{\n{Low}}}\nsynth low at 1 for 4 {{\n  wave sine\n  gain -12 dB\n  from deep.notes -> notes\n}}\n"
        + $"silence rest at 1 for 8 {{\n}}\nsend feed {place} {{\n{lines}{ins}}}\n{after}"
        + $"mixer sum {{\n  from {from} -> audio1\n  from rest.audio -> audio2\n}}\nmixer dry {{\n{ins}  from rest.audio -> audio3\n}}\n"
        + "master out {\n  tail off\n  from sum.audio -> audio\n}\n";

    private static async Task<short[][]> SoundOf(string song, string block = "sum")
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        return P.Take(rig, await rig.Engine.BuildAsync(doc), block);
    }

    private static int[] Sounding(short[][] x) =>
        [.. Enumerable.Range(0, x[0].Length / P.Bar).Where(b => x[0].AsSpan(b * P.Bar, P.Bar / 2).ToArray().Any(v => Math.Abs((int)v) > 100)).Select(b => b + 1)];

    private static string Hash(short[][] x) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([.. x.SelectMany(c => MemoryMarshal.AsBytes(c.AsSpan()).ToArray())]))[..16];

    private static string Shape(int ample, string shape, string lines = "") => shape switch
    {
        "late" => Song(ample, lines),
        "late, send" => Song(ample, lines, from: "feed.send"),
        "two clips" => Song(ample, lines, clip: "at 5 for 1, 7 for 2", own: "at 5 for 1, 7 for 2"),
        "without a clip of its own" => Song(ample, lines, own: string.Empty),
        "at 1 and 5" => Song(ample, lines, Two),
        "a delay behind it" => Song(ample, lines, after: "delay echo {\n  time 1/4\n  feedback 40 %\n  mix 50 %\n  from feed.send -> audio\n}\n", from: "echo.audio"),
        "a curve on the level" => Song(ample, lines + "  level1 auto(1:-24, 4:0)\n", from: "feed.send"),
        "a curve block on the level" => Song(
            ample, lines + "  from moves.level -> level1\n", after: "curve moves {\n  value auto(1:300, 4:800)\n}\n", from: "feed.send"),
        "a send of its own bars" => Song(ample, lines, Two, place: "at 1 for 8"),
        "behind a bus" => Song(ample, lines, "  from group.audio -> audio1\n", after: "bus group {\n  from lead.audio -> audio1\n}\n"),
        "all at bar 1" => Song(ample, lines, Two, clip: "at 1 for 4", own: "at 1 for 4"),
        _ => throw new ArgumentException(shape),
    };

    [Theory]
    [InlineData("late", 5, 6, 7, 8)]
    [InlineData("two clips", 5, 7, 8)]
    [InlineData("without a clip of its own", 5, 6, 7, 8)]
    [InlineData("at 1 and 5", 1, 2, 3, 4, 5, 6, 7, 8)]
    public async Task A_sound_is_heard_behind_the_send_where_it_is_heard_without_it(string shape, params int[] bars)
    {
        short[][] wet = await SoundOf(Shape(4, shape)), dry = await SoundOf(Shape(4, shape), "dry");
        Assert.Equal(bars, Sounding(dry));
        Assert.Equal(0, P.Differ(wet, dry, 0, dry[0].Length));
        // the send output has every sound at its own level: 0 dB is the same sum
        short[][] sent = await SoundOf(Shape(4, shape, Levels).Replace("from feed.through", "from feed.send", StringComparison.Ordinal));
        Assert.Equal(0, P.Differ(sent, dry, 0, dry[0].Length));
    }

    // one late sound: what the send makes is what it made, four bars later. So the curve of a level counts from the start of the sound, and an echo rings behind it
    [Theory]
    [InlineData("late")]
    [InlineData("late, send")]
    [InlineData("a delay behind it")]
    [InlineData("a curve on the level")]
    [InlineData("a curve block on the level")]
    public async Task One_late_sound_is_the_older_sound_moved(string shape)
    {
        short[][] now = await SoundOf(Shape(4, shape)), old = await SoundOf(Shape(3, shape));
        Assert.Equal([5, 6, 7, 8], Sounding(now).Take(4));
        Assert.Equal([1, 2, 3, 4], Sounding(old).Take(4));
        long moved = 4L * P.Bar;
        for (int c = 0; c < 2; c++) Assert.True(now[c].AsSpan((int)moved, 4 * P.Bar).SequenceEqual(old[c].AsSpan(0, 4 * P.Bar)), $"channel {c}");
    }

    // the sums were made by the version before this rule (e188cae632)
    [Theory]
    [InlineData(1, "late", "47B15BAFA7929D84")]
    [InlineData(2, "late", "47B15BAFA7929D84")]
    [InlineData(3, "late", "47B15BAFA7929D84")]
    [InlineData(1, "at 1 and 5", "08F52B93EFF4D5D7")]
    [InlineData(2, "at 1 and 5", "08F52B93EFF4D5D7")]
    [InlineData(3, "at 1 and 5", "08F52B93EFF4D5D7")]
    [InlineData(3, "a delay behind it", "5F74107B3DCDD0D6")]
    [InlineData(4, "a send of its own bars", "D170003272B4763E")]
    [InlineData(4, "behind a bus", "CF1C7A0E35CC8365")]
    [InlineData(4, "all at bar 1", "08F52B93EFF4D5D7")]
    public async Task What_keeps_its_sound_keeps_it_to_the_bit(int ample, string shape, string sum) => Assert.Equal(sum, Hash(await SoundOf(Shape(ample, shape))));

    [Theory]
    [InlineData(1, "late")]
    [InlineData(2, "late")]
    [InlineData(3, "late")]
    [InlineData(3, "at 1 and 5")]
    [InlineData(3, "a curve on the level")]
    public async Task A_migrated_song_keeps_its_sound_by_the_word_and_the_word_alone(int ample, string shape)
    {
        string old = Shape(ample, shape), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        Assert.Contains(Keep, migrated, StringComparison.Ordinal);
        string heard = Hash(await SoundOf(old));
        Assert.Equal(heard, Hash(await SoundOf(migrated)));
        Assert.NotEqual(heard, Hash(await SoundOf(migrated.Replace(Keep, string.Empty, StringComparison.Ordinal))));
    }

    [Theory]
    [InlineData("all at bar 1")]
    [InlineData("a send of its own bars")]
    [InlineData("behind a bus")]
    public void Migrating_writes_nothing_where_nothing_is_heard(string shape) =>
        Assert.DoesNotContain(InputPlaces.Parameter, AmpleMigration.Plan(Shape(3, shape), EngineRig.Spec).Text, StringComparison.Ordinal);

    // the segments of Pulse and of the live chain are the build
    [Theory]
    [InlineData("late", "")]
    [InlineData("late, send", "")]
    [InlineData("at 1 and 5", "")]
    [InlineData("at 1 and 5", Keep)]
    [InlineData("a delay behind it", "")]
    [InlineData("a curve on the level", "")]
    public async Task The_planner_gives_the_frames_of_the_build(string shape, string lines)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Shape(4, shape, lines));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        short[][] want = P.Take(rig, built, "sum");
        Planner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["riff"] = P.NotesOf(rig, built, "riff"), ["deep"] = P.NotesOf(rig, built, "deep") },
            8, P.FromStart);
        foreach (long a in new[] { 0L, (3L * P.Bar) + 500, 4L * P.Bar, (6L * P.Bar) + 777 })
        {
            short[][] got = planner.Range("sum", a, a + P.Bar);
            Assert.Equal(0, P.Differ(got, [want[0][(int)a..(int)(a + P.Bar)], want[1][(int)a..(int)(a + P.Bar)]], 0, P.Bar));
        }
    }

    [Fact]
    public void A_curve_block_on_a_level_does_not_say_where_the_send_begins()
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Shape(4, "a curve block on the level")));
        BlockNode send = doc.Blocks.Single(b => b.Type == "send");
        Assert.Equal((5, 4), (BlockTiming.Origin(send, doc), BlockTiming.Bars(send, doc, [])));
        // and it alone writes no word into an older song whose sounds all begin at bar 1
        string old = Shape(3, "a curve block on the level").Replace("at 5 for 4", "at 1 for 4", StringComparison.Ordinal);
        Assert.DoesNotContain(InputPlaces.Parameter, AmpleMigration.Plan(old, EngineRig.Spec).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(4, "", 3, 6)]
    [InlineData(3, "", 1, 4)]
    [InlineData(4, Keep, 1, 4)]
    public void It_begins_with_its_earliest_sound_and_lasts_until_the_last_of_them_ends(int ample, string lines, int begins, int bars)
    {
        string song = Song(ample, lines, Two).Replace("low at 1 for 4", "low at 3 for 4", StringComparison.Ordinal);
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(song));
        BlockNode send = doc.Blocks.Single(b => b.Type == "send");
        Assert.Equal((begins, bars), (BlockTiming.Origin(send, doc), BlockTiming.Bars(send, doc, [])));
    }

    // every sound of a send can be another send: each block is looked at once
    [Fact]
    public void Many_ways_back_are_counted_once_and_a_loop_ends()
    {
        string sends = string.Concat(Enumerable.Range(0, 60).Select(i =>
            $"send s{i} {{\n{string.Concat(Enumerable.Range(1, 4).Select(k => $"  from {(i == 0 ? "lead.audio" : $"s{i - 1}.through")} -> audio{k}\n"))}}}\n"));
        AmpleDocument doc = EngineRig.Parse(Song(4, string.Empty, after: sends + "send a {\n  from b.through -> audio1\n}\nsend b {\n  from a.through -> audio1\n}\n"));
        Assert.Equal(5, BlockOrigin.Of(doc.Blocks.Single(b => b.Name == "s59"), doc.Blocks, 4));
        Assert.Equal(1, BlockOrigin.Of(doc.Blocks.Single(b => b.Name == "a"), doc.Blocks, 4));
    }
}
