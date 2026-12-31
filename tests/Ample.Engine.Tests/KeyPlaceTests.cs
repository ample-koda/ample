using System.Runtime.InteropServices;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>G8: a key is heard at its own bars of the song from ample 4 on (InputPlaces.Keys). Ample 1 to 3, and the word of a block, keep the sound they had to the bit.</summary>
[Trait("Category", "Engine")]
public sealed class KeyPlaceTests
{
    private const string Keep = "  input-place ample-legacy-v0.3.2\n";

    // the block of each type that listens to a key, with values with which the key is heard; %at its placement, %main its own sound, %key what it listens to
    private static readonly Dictionary<string, string> Blocks = new(StringComparer.Ordinal)
    {
        ["compressor"] = "compressor x %at {\n  threshold -40 dB\n  ratio 20\n  attack 1 ms\n%word  from %main -> audio\n  from %key -> key\n}\n",
        ["gate"] = "gate x %at {\n  threshold -30 dB\n%word  from %main -> audio\n  from %key -> key\n}\n",
        ["limiter"] = "limiter x %at {\n  ceiling -30 dB\n%word  from %main -> audio\n  from %key -> key\n}\n",
        ["talkbox"] = "talkbox x %at {\n%word  from %main -> audio\n  from %key -> modulator\n}\n",
        ["synth"] = "synth x %at {\n  wave saw\n  mod 1 {\n    from follow\n    to amp.level\n    amount 100 %\n  }\n%word  from tune.notes -> notes\n  from %key -> key\n}\n",
        ["modal"] = "modal x %at {\n  blow 80\n  strike 0\n%word  from tune.notes -> notes\n  from %key -> blow-in\n}\n",
        ["macro"] = "macro x %at {\n%word  from tune.notes -> notes\n  from %key -> level-in\n}\n",
    };

    public static TheoryData<string, string> Rows()
    {
        TheoryData<string, string> rows = [];
        foreach (string type in Blocks.Keys)
        {
            foreach (string form in new[] { "key at 5", "main at 5", "key behind a bus", "placed, key behind a bus", "main behind a bus" })
            {
                if (form != "main behind a bus" || Effect(type)) rows.Add(type, form);
            }
        }

        return rows;
    }

    private static bool Effect(string type) => type is "compressor" or "gate" or "limiter" or "talkbox";

    // right: the same sounds with a placement on the block and no bus between, which every version has read at the bars of the song
    private static string Song(int ample, string type, string form, string word = "", bool right = false)
    {
        bool late = form is not ("key at 5" or "main behind a bus");
        string place = late ? "at 5 for 4" : "at 1 for 8", key = late ? "at 1 for 8" : "at 5 for 4";
        if (form.Contains("beat", StringComparison.Ordinal))
        {
            // the block and its key both begin at bar 1, one of them on the time of the song
            (form, place, key) = (form.StartsWith("placed", StringComparison.Ordinal) ? "placed, key behind a bus" : "main behind a bus", "at 1 for 8", "at 1 for 8");
            late = false;
        }

        string Notes(int note, int bars) => string.Concat(Enumerable.Range(1, bars).Select(b => $" {b}:0:3:{note}:100"));
        string block = Blocks[type].Replace("%at", right || form.StartsWith("placed", StringComparison.Ordinal) ? place : string.Empty, StringComparison.Ordinal)
            .Replace("%word", word, StringComparison.Ordinal)
            .Replace("%main", form == "main behind a bus" && !right ? "group.audio" : "main.audio", StringComparison.Ordinal)
            .Replace("%key", form.EndsWith("key behind a bus", StringComparison.Ordinal) && !right ? "group.audio" : "kick.audio", StringComparison.Ordinal);
        return $"composition \"x\" {{ ample {ample}{(ample > 2 ? "  takes 16" : string.Empty)}  tempo 120  master-seed 7 }}\n"
            + $"midi-clip tune {place} {{\n  notes{Notes(48, late ? 4 : 8)}\n}}\nsynth main {place} {{\n  wave sine\n  from tune.notes -> notes\n}}\n"
            + $"midi-clip hits {key} {{\n  notes 1:0:3:60:110 {(key[3] == '1' ? "6" : "3")}:0:3:60:110\n}}\nsynth kick {key} {{\n  wave sine\n  from hits.notes -> notes\n}}\n"
            + $"silence rest at 1 for 8 {{\n}}\nbus group {{\n  from {(form == "main behind a bus" ? "main" : "kick")}.audio -> audio1\n}}\n{block}"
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
    public async Task A_key_is_heard_at_its_own_bars(string type, string form)
    {
        short[][] want = await SoundOf(Song(4, type, form, right: true)), got = await SoundOf(Song(4, type, form)), old = await SoundOf(Song(4, type, form, Keep));
        Assert.True(want[0].Any(v => Math.Abs((int)v) > 100), "nothing is heard");
        Assert.Equal(0, P.Differ(got, want, 0, want[0].Length));
        Assert.NotEqual(0, P.Differ(old, want, 0, want[0].Length));   // the key is heard, so it matters where it lies
    }

    // a gate and a limiter of ample 3 without sections do not hear a key (KeyInput): nothing moves there
    [Theory]
    [MemberData(nameof(Rows))]
    public async Task A_migrated_song_keeps_its_sound_by_the_word_and_the_word_alone(string type, string form)
    {
        bool hears = type is not ("gate" or "limiter");
        foreach (int ample in new[] { 1, 2, 3 })
        {
            string old = Song(ample, type, form), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
            Assert.Equal(hears, migrated.Contains(Keep, StringComparison.Ordinal));
            string heard = Hash(await SoundOf(old));
            Assert.Equal(heard, Hash(await SoundOf(migrated)));
            if (hears) Assert.NotEqual(heard, Hash(await SoundOf(migrated.Replace(Keep, string.Empty, StringComparison.Ordinal))));
        }
    }

    // a placed block has read an instrument in its bars in every version: its sound does not change and it gets no word
    [Theory]
    [InlineData("compressor")]
    [InlineData("talkbox")]
    [InlineData("synth")]
    [InlineData("modal")]
    [InlineData("macro")]
    public async Task A_late_key_of_a_placed_block_was_right_already(string type)
    {
        foreach (string form in new[] { "key at 5", "main at 5" })
        {
            string now = Song(4, type, form, right: true), old = Song(3, type, form, right: true);
            Assert.DoesNotContain(InputPlaces.Parameter, AmpleMigration.Plan(old, EngineRig.Spec).Text, StringComparison.Ordinal);
            Assert.Equal(0, P.Differ(await SoundOf(now), await SoundOf(Song(4, type, form, Keep, right: true)), 0, 8 * P.Bar));
        }
    }

    // the sums were made by the version before this rule (8ada9db167)
    [Theory]
    [MemberData(nameof(Sums))]
    public async Task What_keeps_its_sound_keeps_it_to_the_bit(int ample, string type, string form, bool placed, string sum) =>
        Assert.Equal(sum, Hash(await SoundOf(Song(ample, type, form, right: placed))));

    public static TheoryData<int, string, string, bool, string> Sums() => new()
    {
        { 3, "compressor", "key at 5", false, "F9AF1AD29363CF51" },
        { 3, "compressor", "main at 5", false, "FBF250CDA00BBFA9" },
        { 3, "compressor", "key behind a bus", false, "FBF250CDA00BBFA9" },
        { 3, "compressor", "placed, key behind a bus", false, "FBF250CDA00BBFA9" },
        { 3, "compressor", "main behind a bus", false, "F9AF1AD29363CF51" },
        { 3, "compressor", "key at 5", true, "9051DECE9BE0E343" },
        { 4, "compressor", "key at 5", true, "9051DECE9BE0E343" },
        { 3, "compressor", "main at 5", true, "5657146D8CF993DD" },
        { 4, "compressor", "main at 5", true, "5657146D8CF993DD" },
        { 3, "gate", "key at 5", false, "1451255BC246C1D7" },
        { 3, "gate", "main at 5", false, "A398746F1E40698D" },
        { 3, "gate", "key behind a bus", false, "A398746F1E40698D" },
        { 3, "gate", "placed, key behind a bus", false, "A398746F1E40698D" },
        { 3, "gate", "main behind a bus", false, "1451255BC246C1D7" },
        { 3, "gate", "key at 5", true, "1451255BC246C1D7" },
        { 4, "gate", "key at 5", true, "0BFB13A76B771BF5" },
        { 3, "gate", "main at 5", true, "A398746F1E40698D" },
        { 4, "gate", "main at 5", true, "6B2444CCD80F9C7D" },
        { 3, "limiter", "key at 5", false, "218D7CE0D3389D40" },
        { 3, "limiter", "main at 5", false, "1ECFE84DC237CA55" },
        { 3, "limiter", "key behind a bus", false, "1ECFE84DC237CA55" },
        { 3, "limiter", "placed, key behind a bus", false, "1ECFE84DC237CA55" },
        { 3, "limiter", "main behind a bus", false, "218D7CE0D3389D40" },
        { 3, "limiter", "key at 5", true, "218D7CE0D3389D40" },
        { 4, "limiter", "key at 5", true, "56536DC29308B6FB" },
        { 3, "limiter", "main at 5", true, "1ECFE84DC237CA55" },
        { 4, "limiter", "main at 5", true, "5507272F2DE35948" },
        { 3, "talkbox", "key at 5", false, "778CD775FF6FA2C5" },
        { 3, "talkbox", "main at 5", false, "8D75CA7688400C7B" },
        { 3, "talkbox", "key behind a bus", false, "8D75CA7688400C7B" },
        { 3, "talkbox", "placed, key behind a bus", false, "8D75CA7688400C7B" },
        { 3, "talkbox", "main behind a bus", false, "778CD775FF6FA2C5" },
        { 3, "talkbox", "key at 5", true, "06A4917A48CD452A" },
        { 4, "talkbox", "key at 5", true, "06A4917A48CD452A" },
        { 3, "talkbox", "main at 5", true, "D9A6E4972EC2EC76" },
        { 4, "talkbox", "main at 5", true, "D9A6E4972EC2EC76" },
        { 3, "synth", "key at 5", false, "9E9940504D71D150" },
        { 3, "synth", "main at 5", false, "4FE64772C714713B" },
        { 3, "synth", "key behind a bus", false, "4FE64772C714713B" },
        { 3, "synth", "placed, key behind a bus", false, "4FE64772C714713B" },
        { 3, "synth", "key at 5", true, "A95701AD8A31A378" },
        { 4, "synth", "key at 5", true, "A95701AD8A31A378" },
        { 3, "synth", "main at 5", true, "8EF1165749B5AAF9" },
        { 4, "synth", "main at 5", true, "8EF1165749B5AAF9" },
        { 3, "modal", "key at 5", false, "E20858FB89A27CD7" },
        { 3, "modal", "main at 5", false, "15728E3F6AF05742" },
        { 3, "modal", "key behind a bus", false, "15728E3F6AF05742" },
        { 3, "modal", "placed, key behind a bus", false, "15728E3F6AF05742" },
        { 3, "modal", "key at 5", true, "94C71832873A86A4" },
        { 4, "modal", "key at 5", true, "94C71832873A86A4" },
        { 3, "modal", "main at 5", true, "77492F3E30806A57" },
        { 4, "modal", "main at 5", true, "77492F3E30806A57" },
        { 3, "macro", "key at 5", false, "8332A20D131EB2EF" },
        { 3, "macro", "main at 5", false, "75B03F3F27ECBB27" },
        { 3, "macro", "key behind a bus", false, "75B03F3F27ECBB27" },
        { 3, "macro", "placed, key behind a bus", false, "75B03F3F27ECBB27" },
        { 3, "macro", "key at 5", true, "5BF531F83855B4EC" },
        { 4, "macro", "key at 5", true, "5BF531F83855B4EC" },
        { 3, "macro", "main at 5", true, "F5FFCFF6BF8B5E73" },
        { 4, "macro", "main at 5", true, "F5FFCFF6BF8B5E73" },
        { 1, "compressor", "key at 5", false, "F9AF1AD29363CF51" },
        { 1, "talkbox", "key at 5", false, "778CD775FF6FA2C5" },
        { 1, "modal", "key at 5", false, "E20858FB89A27CD7" },
        { 2, "compressor", "key at 5", false, "F9AF1AD29363CF51" },
        { 2, "talkbox", "key at 5", false, "778CD775FF6FA2C5" },
        { 2, "modal", "key at 5", false, "E20858FB89A27CD7" },
    };

    // the planner reads no key at a place of its own: it says so, and the build plays
    [Theory]
    [InlineData("compressor", "key at 5")]
    [InlineData("compressor", "main behind a bus")]
    [InlineData("compressor", "placed, key behind a bus")]
    public async Task The_planner_refuses_a_key_at_another_bar(string type, string form)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(4, type, form));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        Planner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["tune"] = P.NotesOf(rig, built, "tune"), ["hits"] = P.NotesOf(rig, built, "hits") },
            8, P.FromStart);
        Exception refused = Assert.ThrowsAny<Exception>(() => planner.Range("sum", 0, P.Bar));
        Assert.True(refused is NotSupportedException && refused.Message.Contains("built, not live", StringComparison.Ordinal), refused.ToString());
    }

    // a range has the key where the whole song has it, also in a fast draft, which makes a block on the time of the song from one bar before the range
    [Theory]
    [InlineData("compressor", "main behind a bus", 0)]
    [InlineData("compressor", "main behind a bus", 1)]
    [InlineData("compressor", "key at 5", 1)]
    [InlineData("compressor", "placed, key behind a bus", 1)]
    [InlineData("compressor", "main behind a bus, beat", 1)]
    [InlineData("compressor", "placed, beat behind a bus", 1)]
    [InlineData("synth", "main at 5", 1)]
    [InlineData("synth", "key behind a bus", 1)]
    public async Task A_range_reads_the_same_bars(string type, string form, int before)
    {
        using EngineRig rig = await EngineRig.CreateAsync(), part = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Song(4, type, form));
        short[] whole = ChannelAudio.Decode(rig.Master(await rig.Engine.BuildAsync(doc))).Buffer.Left;
        short[] range = ChannelAudio.Decode(part.Master(await part.Engine.BuildAsync(doc, new BuildOptions(Range: new BarRange(6, 2)) { PreRollBars = before }))).Buffer.Left;
        Assert.Equal(2 * P.Bar, range.Length);
        double Level(short[] x, int bar) => Math.Sqrt(x.AsSpan(bar * P.Bar, P.Bar).ToArray().Average(v => (double)v * v));
        Assert.NotInRange(Level(whole, 5) / Math.Max(1, Level(whole, 6)), 0.5, 2);   // the key is heard in one of the two
        for (int bar = 0; bar < 2; bar++) Assert.InRange(Level(range, bar) / Level(whole, 5 + bar), 0.98, 1.02);
        if (before == 0) Assert.Equal(whole[(5 * P.Bar)..(7 * P.Bar)], range);
    }

    public static TheoryData<string> OlderSongs() =>
        [.. Directory.GetFiles(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "key-places"), "*.amplet").Select(f => Path.GetFileName(f)).Order()];

    // seven forms in one song (a late key, an early one, one from a bus, from a send, from an echo behind a send, from two sends in a row): a send above keeps its own older reading
    [Theory]
    [MemberData(nameof(OlderSongs))]
    public async Task An_older_song_with_every_way_to_a_key_is_migrated_with_its_sound(string file)
    {
        string old = await File.ReadAllTextAsync(Path.Combine(Ample.Testing.RepoRoot.Folder, "spec-tests", "key-places", file)), migrated = AmpleMigration.Plan(old, EngineRig.Spec).Text;
        // two sends, and the seven blocks (a crossfade has eight, a vocoder nine); a gate and a limiter without sections did not hear a key
        Assert.Equal(file.StartsWith("gate-a", StringComparison.Ordinal) || file.StartsWith("limiter-a", StringComparison.Ordinal) ? 2
            : file.StartsWith("crossfade", StringComparison.Ordinal) ? 10 : file.StartsWith("vocoder", StringComparison.Ordinal) ? 11 : 9, migrated.Split(Keep).Length - 1);
        Assert.Equal(Hash(await SoundOf(old)), Hash(await SoundOf(migrated)));
    }

    // the word is in no take name, but the bars that it moves are: the other reading is another take
    [Theory]
    [InlineData("compressor", "key at 5")]
    [InlineData("compressor", "main behind a bus")]
    [InlineData("synth", "key at 5")]
    public async Task The_other_word_in_the_same_project_is_another_take(string type, string form)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        async Task<string> Built(string word) => Hash(P.Take(rig, await rig.Engine.BuildAsync(EngineRig.Parse(Song(4, type, form, word))), "sum"));
        string song = Hash(await SoundOf(Song(4, type, form))), older = Hash(await SoundOf(Song(4, type, form, Keep)));
        Assert.Equal([song, older, song], [await Built(string.Empty), await Built(Keep), await Built(string.Empty)]);
    }
}
