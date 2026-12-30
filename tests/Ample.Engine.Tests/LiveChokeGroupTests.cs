using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Choke groups that drums cut, live (L-12 of the live list): a voice of a drum block in a group, and a sampler 2.0 that the hits of a drum block cut. The hits are worked out from the
/// pattern of the block that cuts, with no take of it, and are the output the build writes; the twin is the take of the build bit for bit, in the planner and as the live tree makes it.
/// </summary>
public sealed class LiveChokeGroupTests
{
    private const int Bars = 4;
    private const string Rings = "preset 808-open-hat  noise-decay 1600ms  decay 1900ms";

    private static string Mix(string a, string b) => $"mixer mix {{\n  from {a}.audio -> audio1\n  from {b}.audio -> audio2\n}}\nmaster out {{\n  from mix.audio -> audio\n}}\n";

    // the open hat of one drum-voice block, cut by the pedal of another one
    private static string TwoBlocks(string feet = "pedal:........x.......", string more = "") =>
        P.Header2() + $"drum-voice hats at 1 for {Bars} {{\n  pattern \"open:x...............\"\n  voice open {{ {Rings}  choke {{ group hats }} }}\n{more}}}\n"
        + $"drum-voice feet at 1 for {Bars} {{\n  pattern \"{feet}\"\n  voice pedal {{ preset 808-hat  decay 28ms  choke {{ cuts hats }} }}\n}}\n" + Mix("hats", "feet");

    // the kit cuts itself: its hat cuts its open hat
    private static string OneKit(string kit = "808") =>
        P.Header2() + $"drums hats at 1 for {Bars} {{\n  kit {kit}\n  pattern \"kick:x...x...x...x... open:..x.......x..... hat:....x.........x.\"\n  humanize 20 %\n  swing 30\n"
        + "  voice open { choke { group hats } }\n  voice hat { choke { cuts hats } }\n}\nmaster out {\n  from hats.audio -> audio\n}\n";

    // a sampler that the kick of a drums block cuts
    private static string Sampler(string pattern = "kick:x...x...x..x....", string values = "  humanize 20 %\n") =>
        P.Header2() + $"midi-clip chords at 1 for {Bars} {{\n  chords Am F C G\n}}\n"
        + $"sampler hats at 1 for {Bars} {{\n  from chords.notes -> notes\n  file hit.wav\n  choke {{ group low }}\n}}\n"
        + $"drums beat at 1 for {Bars} {{\n  kit 808\n  pattern \"{pattern}\"\n{values}  voice kick {{ choke {{ cuts low }} }}\n}}\n" + Mix("hats", "beat");

    public static TheoryData<string, string> Songs() => new()
    {
        { "two drum-voice blocks", TwoBlocks() }, { "one kit", OneKit() }, { "another kit", OneKit("909") }, { "a sampler", Sampler() },
        { "a drums block cut by a drum-voice block", TwoBlocks().Replace("drum-voice hats", "drums hats", StringComparison.Ordinal).Replace(Rings, "gain 1 dB", StringComparison.Ordinal) },
    };

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, BuildReport Report, Dictionary<string, byte[]> Notes, short[][] Take)
    {
        public Planner Planner(Start mode = Start.Sequential) => new(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, mode) { ProjectRoot = Rig.ProjectRoot };

        public BlockNode Cut => Doc.Blocks.Single(b => b.Name == "hats");
    }

    private static AmpleDocument Parse(string song)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return EngineRig.Parse(song);
    }

    private static async Task<Made> BuildAsync(EngineRig rig, string song)
    {
        string file = Path.Combine(rig.ProjectRoot, "hit.wav");
        if (!File.Exists(file))
        {
            File.WriteAllBytes(file, Wav.Encode([.. Enumerable.Range(0, 88200).Select(i => (short)(9000 * Math.Exp(-1.5 * i / 44100.0) * Math.Sin(2 * Math.PI * 220 * i / 44100.0)))], 44100));
        }

        AmpleDocument doc = Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        if (doc.Blocks.Any(b => b.Name == "chords")) notes["chords"] = P.NotesOf(rig, report, "chords");
        return new Made(rig, doc, report, notes, P.Take(rig, report, "hats"));
    }

    [Theory]
    [MemberData(nameof(Songs))]
    public async Task A_cut_by_drum_hits_is_heard_live_where_the_build_cuts(string name, string song)
    {
        Assert.NotEmpty(name);
        EngineRig rig = await EngineRig.CreateAsync();
        Made made = await BuildAsync(rig, song);
        Made free = await BuildAsync(rig, song.Replace("choke { cuts hats }", string.Empty, StringComparison.Ordinal).Replace("choke { cuts low }", string.Empty, StringComparison.Ordinal));
        long length = (long)Bars * P.Bar;
        Assert.NotEqual(0, P.Differ(made.Take, free.Take, 0, length));   // the cuts are heard
        Assert.Null(StreamingInstruments.TakeReason(made.Cut, rig.ProjectRoot, DrumKitSources.VoiceBlocks(made.Doc.Blocks), made.Doc.Blocks));
        Assert.Equal(0, P.Differ(made.Planner().Range("hats", 0, length), made.Take, 0, length));
        foreach (long a in (long[])[P.Bar + 4097, (3L * P.Bar) + (P.Bar / 3)])   // a seek
        {
            Assert.Equal(0, P.Differ(made.Planner(Start.Reconstruct).Range("hats", a, a + P.Bar), made.Take, a, a + P.Bar));
        }
    }

    // the hits that cut are the output of the build, byte for byte
    [Fact]
    public async Task The_cuts_are_the_output_of_the_build()
    {
        Made made = await BuildAsync(await EngineRig.CreateAsync(), Sampler());
        FromLine feed = Assert.Single(StreamingInstruments.ChokeFeeds(made.Cut, made.Doc.Blocks));
        BlockNode beat = made.Doc.Blocks.Single(b => b.Name == "beat");
        string id = made.Rig.Bank.GetTake(made.Report.Blocks.Single(b => b.Block == "beat").TakeId!).Data.Single(d => d.Role == feed.Output).DataId;
        using StreamReader built = new(made.Rig.Bank.OpenData(id));
        Assert.Equal(await built.ReadToEndAsync(), System.Text.Encoding.UTF8.GetString(CutsOf(made, beat, feed)!));
    }

    private static byte[]? CutsOf(Made made, BlockNode beat, FromLine feed) => StreamingInstruments.CutsOf(beat, EngineRig.Spec.Templates[beat.Type], feed.Output,
        Ample.Testing.TwinTimings.Sixteen(1, P.Bar, P.Rate, P.Rate) with { AmpleVersion = 2 }, Bars, BuildEngine.RenderSeed(made.Doc, beat), made.Rig.ProjectRoot, null);

    // a key names everything the sound was made from: the pattern that cuts is not in the text of the block that is cut
    [Fact]
    public async Task Another_pattern_that_cuts_is_another_key_and_another_gain_of_it_is_not()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        Made one = await BuildAsync(rig, Sampler());
        string Key(string song) => new Planner(
            EngineRig.Spec, Parse(song), one.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger())
        { ProjectRoot = rig.ProjectRoot }
            .SegKey("hats", P.Bar, 2 * P.Bar);
        Assert.NotEqual(Key(Sampler()), Key(Sampler("kick:x.....x.x..x....")));
        Assert.Equal(Key(Sampler()), Key(Sampler()));
        Assert.Equal(Key(Sampler()), Key(Sampler(values: "  humanize 20 %\n  gain -6 dB\n")));   // a knob that moves no hit leaves the cut sound as it is
    }

    [Fact]
    public void What_cannot_be_cut_live_says_why()
    {
        BlockNode kit = Parse(OneKit()).Blocks.Single(b => b.Name == "hats");
        Assert.NotNull(StreamingInstruments.TakeReason(kit, null));   // a caller that does not know the song cannot know what cuts it
        AmpleDocument legacy = Parse(Sampler().Replace("kit 808", "kit ample-legacy-v0.2.2", StringComparison.Ordinal));
        BlockNode cut = legacy.Blocks.Single(b => b.Name == "hats");
        if (DrumKits.IsLegacy(legacy.Blocks.Single(b => b.Name == "beat"))) Assert.Contains("beat cuts it", StreamingInstruments.TakeReason(cut, null, null, legacy.Blocks), StringComparison.Ordinal);
        AmpleDocument loop = Parse(TwoBlocks(more: "  voice kick { preset 808-kick  choke { cuts feet } }\n")
            .Replace("decay 28ms  choke { cuts hats }", "decay 28ms  choke { cuts hats  group feet }", StringComparison.Ordinal));
        Assert.Contains("cut each other", StreamingInstruments.TakeReason(loop.Blocks.Single(b => b.Name == "hats"), null, null, loop.Blocks), StringComparison.Ordinal);
    }
}
