using System.Runtime.InteropServices;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>G8: a crossfade without a placement begins with the earlier of its a and b from ample 4 on, each at its own bars, and a vocoder with its
/// carrier, its voice read at the same bars of the song (InputPlaces.Sums). Ample 1 to 3 keep their sound to the bit.</summary>
[Trait("Category", "Engine")]
public sealed class TwoSoundPlaceTests
{
    private const string Keep = "  input-place ample-legacy-v0.3.2\n";

    // where a (the voice) lies, where b (the carrier) lies, the placement of the block, which of them comes through a bus; and the placement that reads the same bars in every version, without a bus
    private static readonly Dictionary<string, (string A, string B, string At, string Bus, string Right)> Forms = new(StringComparer.Ordinal)
    {
        ["b later"] = ("at 1 for 4", "at 5 for 4", "", "", "at 1 for 8"),
        ["b later, both sound"] = ("at 1 for 4", "at 3 for 4", "", "", "at 1 for 6"),
        ["a later"] = ("at 3 for 4", "at 1 for 8", "", "", "at 1 for 8"),
        ["both later"] = ("at 5 for 4", "at 5 for 4", "", "", "at 5 for 4"),
        ["both later, a first"] = ("at 3 for 4", "at 5 for 4", "", "", "at 3 for 6"),
        ["a later, b behind a bus"] = ("at 3 for 4", "at 1 for 8", "", "b", "at 1 for 8"),
        ["placed, b behind a bus"] = ("at 5 for 4", "at 1 for 8", "at 5 for 4", "b", "at 5 for 4"),
        ["placed, a behind a bus"] = ("at 1 for 8", "at 5 for 4", "at 5 for 4", "a", "at 5 for 4"),
        ["vocoder: voice later"] = ("at 5 for 4", "at 1 for 8", "", "", "at 1 for 8"),
        ["vocoder: carrier later"] = ("at 1 for 8", "at 5 for 4", "", "", "at 5 for 4"),
        ["vocoder: both later"] = ("at 5 for 4", "at 5 for 4", "", "", "at 5 for 4"),
        ["vocoder: voice later, carrier behind a bus"] = ("at 5 for 4", "at 1 for 8", "", "b", "at 1 for 8"),
        ["vocoder: placed, voice behind a bus"] = ("at 1 for 8", "at 5 for 4", "at 5 for 4", "a", "at 5 for 4"),
        ["vocoder: placed, carrier behind a bus"] = ("at 5 for 4", "at 1 for 8", "at 5 for 4", "b", "at 5 for 4"),
    };

    public static TheoryData<string> Rows() => [.. Forms.Keys];

    private static string Song(int ample, string form, string word = "", bool right = false)
    {
        (string a, string b, string at, string bus, string same) = Forms[form];
        if (right) (at, bus) = (same, "");
        bool vocoder = form.StartsWith("vocoder", StringComparison.Ordinal);
        string Sound(string name, string place, int note)
        {
            string notes = string.Concat(Enumerable.Range(1, int.Parse(place[^1..], System.Globalization.CultureInfo.InvariantCulture)).Select(k => $" {k}:0:3:{note + k}:100"));
            return $"midi-clip {name}_n {place} {{\n  notes{notes}\n}}\nsynth {name} {place} {{\n  wave {(vocoder ? "saw" : "sine")}\n  from {name}_n.notes -> notes\n}}\n";
        }

        return $"composition \"x\" {{ ample {ample}{(ample > 2 ? "  takes 16" : string.Empty)}  tempo 120  master-seed 7 }}\n" + Sound("a", a, 48) + Sound("b", b, vocoder ? 43 : 67)
            + $"silence rest at 1 for 8 {{\n}}\nbus group {{\n  from {(bus.Length > 0 ? bus : "a")}.audio -> audio1\n}}\n"
            + $"{(vocoder ? "vocoder" : "crossfade")} x {at} {{\n{(vocoder ? string.Empty : "  start 2\n  length 3\n")}{word}"
            + $"  from {(bus == "a" ? "group" : "a")}.audio -> {(vocoder ? "modulator" : "a")}\n  from {(bus == "b" ? "group" : "b")}.audio -> {(vocoder ? "carrier" : "b")}\n}}\n"
            + "mixer sum {\n  from x.audio -> audio1\n  from rest.audio -> audio2\n}\nmaster out {\n  tail off\n  from sum.audio -> audio\n}\n";
    }

    private static async Task<short[][]> SoundOf(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        return P.Take(rig, await rig.Engine.BuildAsync(doc), "sum");
    }

    private static string Hash(short[][] x) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData([.. x.SelectMany(c => MemoryMarshal.AsBytes(c.AsSpan()).ToArray())]))[..16];

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task Each_sound_is_heard_at_its_own_bars(string form)
    {
        short[][] want = await SoundOf(Song(4, form, right: true)), got = await SoundOf(Song(4, form)), old = await SoundOf(Song(4, form, Keep));
        Assert.True(want[0].Any(v => Math.Abs((int)v) > 100), "nothing is heard");
        Assert.Equal(0, P.Differ(got, want, 0, want[0].Length));
        Assert.NotEqual(0, P.Differ(old, want, 0, want[0].Length));
    }

    [Theory]
    [MemberData(nameof(Rows))]
    public async Task A_migrated_song_keeps_its_sound_by_the_word_and_the_word_alone(string form)
    {
        foreach (int ample in new[] { 1, 2, 3 })
        {
            string old = Song(ample, form), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
            Assert.Contains(Keep, migrated, StringComparison.Ordinal);
            string heard = Hash(await SoundOf(old));
            Assert.Equal(heard, Hash(await SoundOf(migrated)));
            Assert.NotEqual(heard, Hash(await SoundOf(migrated.Replace(Keep, string.Empty, StringComparison.Ordinal))));
            // with a placement and no bus every version has read the bars of the song: no word, and the same sound
            string placed = Song(ample, form, right: true), after = AmpleMigration.Plan(placed, EngineRig.Spec).Text;
            Assert.DoesNotContain(InputPlaces.Parameter, after, StringComparison.Ordinal);
            Assert.Equal(Hash(await SoundOf(placed)), Hash(await SoundOf(after)));
        }
    }

    // the sums were made by the version before this rule (00d483daa5): of ample 1 to 3, and of the same bars read with a placement, in ample 3 and 4
    private static readonly Dictionary<string, (string Older, string Placed)> Before = new(StringComparer.Ordinal)
    {
        ["a later"] = ("70C39D5761E3C842", "C3655B5CA09DAE29"),
        ["both later"] = ("5E85A74C33962A94", "B1323DC2926C586C"),
        ["placed, a behind a bus"] = ("B1323DC2926C586C", "51E68FC52B688591"),
        ["placed, b behind a bus"] = ("B1323DC2926C586C", "F549F3E7EC38DF62"),
        ["both later, a first"] = ("5E85A74C33962A94", "2210539285692D93"),
        ["a later, b behind a bus"] = ("70C39D5761E3C842", "C3655B5CA09DAE29"),
        ["b later, both sound"] = ("5E85A74C33962A94", "E876B8F2069FA008"),
        ["b later"] = ("5E85A74C33962A94", "23000FAD525E1B19"),
        ["vocoder: voice later"] = ("0E97CEFFA220CE63", "0B13CEE1367CACD7"),
        ["vocoder: carrier later"] = ("347553E86BC285CE", "FD19C56B62D83B34"),
        ["vocoder: both later"] = ("347553E86BC285CE", "DA683B0729AEAE75"),
        ["vocoder: voice later, carrier behind a bus"] = ("0E97CEFFA220CE63", "0B13CEE1367CACD7"),
        ["vocoder: placed, voice behind a bus"] = ("DA683B0729AEAE75", "FD19C56B62D83B34"),
        ["vocoder: placed, carrier behind a bus"] = ("C94EC395956AF511", "C483CC39D7D3519F"),
    };

    [Theory]
    [MemberData(nameof(Sums))]
    public async Task What_keeps_its_sound_keeps_it_to_the_bit(int ample, string form, bool placed, string sum) => Assert.Equal(sum, Hash(await SoundOf(Song(ample, form, right: placed))));

    public static TheoryData<int, string, bool, string> Sums()
    {
        TheoryData<int, string, bool, string> rows = [];
        foreach (string form in Forms.Keys)
        {
            foreach (int ample in new[] { 1, 2, 3 }) rows.Add(ample, form, false, Before[form].Older);
            rows.Add(3, form, true, Before[form].Placed);
            rows.Add(4, form, true, Before[form].Placed);
        }

        return rows;
    }

    // a range has both sounds where the whole song has them, also in a fast draft, which makes what is on the time of the song from one bar before the range
    [Theory]
    [InlineData("b later, both sound", 0)]
    [InlineData("b later, both sound", 1)]
    [InlineData("a later, b behind a bus", 0)]
    [InlineData("a later, b behind a bus", 1)]
    [InlineData("placed, b behind a bus", 1)]
    [InlineData("placed, a behind a bus", 1)]
    [InlineData("vocoder: placed, voice behind a bus", 1)]
    public async Task A_range_reads_the_same_bars(string form, int before)
    {
        using EngineRig rig = await EngineRig.CreateAsync(), part = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(4, form));
        int first = form.Contains("placed", StringComparison.Ordinal) || form.StartsWith("vocoder", StringComparison.Ordinal) ? 6 : 3;
        short[] whole = ChannelAudio.Decode(rig.Master(await rig.Engine.BuildAsync(doc))).Buffer.Left;
        short[] range = ChannelAudio.Decode(part.Master(await part.Engine.BuildAsync(doc, new BuildOptions(Range: new BarRange(first, 2)) { PreRollBars = before }))).Buffer.Left;
        Assert.Equal(whole[((first - 1) * P.Bar)..((first + 1) * P.Bar)], range);
    }

    [Theory]
    [InlineData("b later")]
    [InlineData("a later, b behind a bus")]
    [InlineData("vocoder: carrier later")]
    public async Task The_other_word_in_the_same_project_is_another_take(string form)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string> Built(string word) => Hash(P.Take(rig, await rig.Engine.BuildAsync(EngineRig.Parse(Song(4, form, word))), "sum"));
        string song = Hash(await SoundOf(Song(4, form))), older = Hash(await SoundOf(Song(4, form, Keep)));
        Assert.Equal([song, older, song], [await Built(string.Empty), await Built(Keep), await Built(string.Empty)]);
    }

    // what does not begin later keeps its length and its take, also one shorter than the 8 bars that a block without a length has
    [Theory]
    [InlineData("both later", "at 1 for 8")]
    [InlineData("both later", "at 1 for 4")]
    [InlineData("vocoder: both later", "at 1 for 8")]
    [InlineData("vocoder: both later", "at 1 for 4")]
    public async Task Two_sounds_from_bar_1_are_the_same_with_either_word(string form, string place)
    {
        string song = Song(4, form, "%").Replace("at 5 for 4", place, StringComparison.Ordinal);
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport now = await rig.Engine.BuildAsync(EngineRig.Parse(song.Replace("%", string.Empty, StringComparison.Ordinal)));
        BuildReport old = await rig.Engine.BuildAsync(EngineRig.Parse(song.Replace("%", Keep, StringComparison.Ordinal)));
        Assert.Equal(P.Take(rig, now, "sum"), P.Take(rig, old, "sum"));
        Assert.Equal(now.Blocks.First(b => b.Block == "x").TakeId, old.Blocks.First(b => b.Block == "x").TakeId);
    }

    // with a sound that comes through a bus the block lasts as long as the song, also for what is behind it (a send does the same); two sounds of their own keep the 8 bars
    [Theory]
    [InlineData("crossfade", "group", 4, "", true)]
    [InlineData("crossfade", "group", 4, Keep, false)]
    [InlineData("crossfade", "b", 4, "", false)]
    [InlineData("vocoder", "group", 4, "", true)]
    [InlineData("vocoder", "group", 4, Keep, false)]
    [InlineData("vocoder", "b", 4, "", false)]
    public async Task With_a_sound_through_a_bus_it_lasts_as_long_as_the_song(string block, string from, int ample, string word, bool whole)
    {
        string form = block == "vocoder" ? "vocoder: both later" : "both later";
        string song = Song(ample, form, word).Replace("at 5 for 4", "at 1 for 12", StringComparison.Ordinal).Replace("at 1 for 8", "at 1 for 12", StringComparison.Ordinal)
            .Replace("  notes 1:0", "  notes 10:0:16:55:100 12:0:16:55:100 1:0", StringComparison.Ordinal)
            .Replace("bus group {\n  from a", "bus group {\n  from b", StringComparison.Ordinal)
            .Replace("  from b.audio -> " + (block == "vocoder" ? "carrier" : "b") + "\n", "  from " + from + ".audio -> " + (block == "vocoder" ? "carrier" : "b") + "\n", StringComparison.Ordinal)
            .Replace("mixer sum {\n  from x", "delay echo {\n  time 1/8\n  mix 40 %\n  from x.audio -> audio\n}\nmixer sum {\n  from echo", StringComparison.Ordinal);
        short[] heard = (await SoundOf(song))[0];
        bool Sounds(int bar) => heard.Skip((bar - 1) * P.Bar).Take(P.Bar).Any(v => Math.Abs((int)v) > 100);
        Assert.True(Sounds(1) && Sounds(3), "nothing is heard");
        Assert.Equal(whole, Sounds(12));
    }
}
