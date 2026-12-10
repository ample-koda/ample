using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse phase 4 (T5): <c>drums</c> (the built-in kit and a kit of WAV files) and a <c>piano</c> or <c>bass</c> with a sample set have local segment keys.
/// A drum block plays from its own text and keeps no state between bars, so its key is the block, its seed and its files; a sampled piano or bass picks a round
/// robin and a layer by the number of hits before the note, so a bar's key holds every note before it. What is made from a key is compared with a fresh Build.
/// </summary>
public sealed class PulseSampleLocalKeyTests(ITestOutputHelper output)
{
    private const int Bars = 8;
    private const string Chords = "Am F C G Am F C G";

    private static short[] Tone(double hz, int frames, double decay = 4.0)
    {
        short[] x = new short[frames];
        for (int i = 0; i < frames; i++) x[i] = (short)(12000 * Math.Exp(-decay * i / frames) * Math.Sin(2 * Math.PI * hz * i / 44100));
        return x;
    }

    private static void Put(string folder, string name, short[] samples)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, name + ".wav"), Wav.Encode(samples, 44100));
    }

    // synthetic WAVs (written here, not the installed packs): round robins of the hat, an open hat and a crash that ring past the bar line
    private static void WriteKit(string root, double shift = 0)
    {
        string kit = Path.Combine(root, "samples", "kit");
        Put(kit, "kick", Tone(60, 20000));
        Put(kit, "hat", Tone(5000 + shift, 6000));
        Put(kit, "hat_r2", Tone(5200, 6500));
        Put(kit, "hat_r3", Tone(5400, 7000));
        Put(kit, "open", Tone(3000, 140000, 2));
        Put(kit, "open_r2", Tone(3100, 150000, 2));
        Put(kit, "crash", Tone(2000, 150000, 1.5));
    }

    private static void WriteKeys(string root)
    {
        string keys = Path.Combine(root, "samples", "keys");
        (string, double, int)[] files =
        [
            ("c3", 130.8, 70000), ("c4", 261.6, 60000), ("c4_r2", 262.5, 65000), ("c4_r3", 263.0, 62000),
            ("e4", 329.6, 60000), ("g4", 392.0, 50000), ("c5", 523.3, 120000),
        ];
        foreach ((string name, double hz, int frames) in files)
        {
            Put(keys, name, Tone(hz, frames, 3));
        }
    }

    private static string Header() => P.Header();

    private static string Drums(string extra = "") => Header()
        + $"drums beat at 1 for {Bars} {{\n  kit samples/kit\n  pattern \"kick:x...x...x...x... hat:x.x.x.x.x.x.x.x. open:.....x.......x..x crash:x...............\"\n  choke open:hat\n{extra}}}\n";

    private static string Keys(string type, string chords, string extra = "") => Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords {chords}\n}}\n"
        + $"{type} inst at 1 for {Bars} {{\n  set samples/keys\n{extra}  from chords.notes -> notes\n}}\n";

    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take, string Block)
    {
        public Planner Planner(Start mode = Start.Sequential, StateLedger? ledger = null) =>
            ledger is null
                ? new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, mode) { ProjectRoot = Rig.ProjectRoot }
                : new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger) { ProjectRoot = Rig.ProjectRoot };

        public string Key(long a, long b) => Planner(ledger: new StateLedger()).SegKey(Block, a, b);
    }

    private static async Task<Made> Build(EngineRig rig, string song, string block)
    {
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal);
        if (report.Blocks.Any(b => b.Block == "chords")) notes["chords"] = P.NotesOf(rig, report, "chords");
        return new Made(rig, doc, notes, P.Take(rig, report, block), block);
    }

    private static async Task<(EngineRig Rig, Made Made)> Drummed(string extra = "")
    {
        EngineRig rig = await EngineRig.CreateAsync();
        WriteKit(rig.ProjectRoot);
        return (rig, await Build(rig, Drums(extra), "beat"));
    }

    // frames that sit inside a choke (just after a hat cuts the open hat) and inside the long tail of the crash, in bars after the first
    private static readonly long[] Odd = [(2L * P.Bar) + (10L * (P.Bar / 16)) + 100, (3L * P.Bar) + (P.Bar / 3) + 1, (5L * P.Bar) + 7, P.Bar + 12345, (6L * P.Bar) + (13L * (P.Bar / 16)) + 5];

    private async Task Equal_to_build(Made m, string label)
    {
        long length = (long)Bars * P.Bar;
        Assert.Contains(m.Take[0], s => s != 0);
        Assert.Equal(0, P.Differ(m.Planner().Range(m.Block, 0, length), m.Take, 0, length));
        foreach (long a in Odd)
        {
            Assert.Equal(0, P.Differ(m.Planner(Start.Reconstruct).Range(m.Block, a, a + P.Bar), m.Take, a, a + P.Bar));
            Assert.Equal(0, P.Differ(m.Planner(Start.Reconstruct).Range(m.Block, a, a + 4097), m.Take, a, a + 4097));
        }

        StateLedger ledger = new();
        int differ = 0;
        foreach (int bar in new[] { 5, 2, 7, 0, 3, 6, 1, 4 })
        {
            long a = ((long)bar * P.Bar) + 11, b = a + (P.Bar / 2) + 3;
            differ += P.Differ(m.Planner(ledger: ledger).Range(m.Block, a, b), m.Take, a, b);
        }

        output.WriteLine($"{label}: whole take, {Odd.Length} odd ranges and 8 shuffled bars through one ledger: {differ} samples differ");
        Assert.Equal(0, differ);
        await Task.CompletedTask;
    }

    [Theory]
    [InlineData("")]
    [InlineData("  humanize 60 %\n")]
    public async Task A_kit_of_files_through_the_planner_is_Builds_take_whole_from_the_middle_and_over_shuffled_bars(string extra)
    {
        (EngineRig rig, Made m) = await Drummed(extra);
        using (rig) await Equal_to_build(m, "kit " + extra.Trim());
    }

    [Fact]
    public async Task The_built_in_drums_through_the_planner_are_Builds_take()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Made m = await Build(rig, Header() + $"drums beat at 1 for {Bars} {{\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x...x...x...x... hat:x.x.x.x.x.x.x.x.\"\n  humanize 40 %\n}}\n", "beat");
        await Equal_to_build(m, "built-in drums");
    }

    [Theory]
    [InlineData("piano", "")]
    [InlineData("piano", "  humanize 50 %\n")]
    [InlineData("bass", "")]
    [InlineData("bass", "  humanize 50 %\n")]
    public async Task A_piano_or_bass_with_a_sample_set_through_the_planner_is_Builds_take(string type, string extra)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        WriteKeys(rig.ProjectRoot);
        Made m = await Build(rig, Keys(type, Chords, extra), "inst");
        await Equal_to_build(m, type + " set " + extra.Trim());
    }

    [Fact]
    public async Task A_drum_key_is_the_text_the_seed_and_the_files_and_an_unrelated_change_leaves_it_alone()
    {
        (EngineRig rig, Made basis) = await Drummed();
        using (rig)
        {
            string key = basis.Key(P.Bar, 2 * P.Bar);
            string later = basis.Key(5 * P.Bar, 6 * P.Bar);
            Assert.NotEqual(key, later);   // another bar is another segment
            Assert.Equal(key, (await Build(rig, Drums(), "beat")).Key(P.Bar, 2 * P.Bar));   // the control: the same block, the same key

            // an unrelated change: a block that is not the drums, a non-wav file in the kit, a change of the kit's unrelated name
            string unrelated = Drums() + "midi-clip other at 1 for 2 {\n  chords Am F\n}\nsynth lead at 1 for 2 {\n  from other.notes -> notes\n}\n";
            Made u = await Build(rig, unrelated, "beat");
            Assert.Equal(key, u.Key(P.Bar, 2 * P.Bar));
            File.WriteAllText(Path.Combine(rig.ProjectRoot, "samples", "kit", "readme.txt"), "not a sample");
            Assert.Equal(key, basis.Key(P.Bar, 2 * P.Bar));

            // a parameter, the seed (the humanize and the round robins come from it), the choke rule and the pattern
            Assert.NotEqual(key, (await Build(rig, Drums("  humanize 10 %\n"), "beat")).Key(P.Bar, 2 * P.Bar));
            Assert.NotEqual(key, (await Build(rig, Drums("  seed 5\n"), "beat")).Key(P.Bar, 2 * P.Bar));
            Assert.NotEqual(key, (await Build(rig, Drums().Replace("choke open:hat\n", "choke open:hat,kick\n", StringComparison.Ordinal), "beat")).Key(P.Bar, 2 * P.Bar));
            Assert.NotEqual(key, (await Build(rig, Drums().Replace("hat:x.x.x.x.x.x.x.x.", "hat:x.x.x.x.x.x.x.xx", StringComparison.Ordinal), "beat")).Key(P.Bar, 2 * P.Bar));

            // a kit file: other bytes (a round robin of the hat), the same bytes with a new write time, a new file, a removed file
            string hat = Path.Combine(rig.ProjectRoot, "samples", "kit", "hat_r2.wav");
            string original = Path.Combine(rig.ProjectRoot, "samples", "kit", "hat_r2.copy");
            File.Copy(hat, original);
            File.SetLastWriteTimeUtc(hat, File.GetLastWriteTimeUtc(hat).AddHours(1));
            string touched = basis.Key(P.Bar, 2 * P.Bar);
            Assert.NotEqual(key, touched);
            Put(Path.Combine(rig.ProjectRoot, "samples", "kit"), "hat_r2", Tone(7777, 6500));
            string changed = basis.Key(P.Bar, 2 * P.Bar);
            Assert.NotEqual(touched, changed);
            Put(Path.Combine(rig.ProjectRoot, "samples", "kit"), "hat_r4", Tone(5600, 6000));
            string added = basis.Key(P.Bar, 2 * P.Bar);
            Assert.NotEqual(changed, added);
            File.Delete(Path.Combine(rig.ProjectRoot, "samples", "kit", "hat_r4.wav"));
            Assert.NotEqual(added, basis.Key(P.Bar, 2 * P.Bar));
            // a fallback kit (a voice the kit lacks comes from it) is part of the take too
            string alt = Path.Combine(rig.ProjectRoot, "samples", "alt");
            Put(alt, "clap", Tone(1500, 9000));
            string withFallback = Drums("  fallback samples/alt\n").Replace("crash:x...............", "crash:x............... clap:....x...", StringComparison.Ordinal);
            string fallbackKey = (await Build(rig, withFallback, "beat")).Key(P.Bar, 2 * P.Bar);
            Put(alt, "clap", Tone(1600, 9000));
            Assert.NotEqual(fallbackKey, (await Build(rig, withFallback, "beat")).Key(P.Bar, 2 * P.Bar));
            output.WriteLine("drums: text, seed, choke, pattern, a file's bytes, its write time, a new file and a removed file each change the key; a block elsewhere and a text file do not");
        }
    }

    // soundness: a bar that sounds different has another key; precision: a bar before the edit keeps its key
    [Theory]
    [InlineData("piano", "", "Am F C G Dm F C G")]
    [InlineData("piano", "  humanize 50 %\n", "Am F C G Dm F C G")]
    [InlineData("bass", "", "Am F C G Dm F C G")]
    [InlineData("piano", "", "Am F C G Am7 F C G")]   // one more note: every round robin after it moves, in bars the edit cannot reach by its tail
    public async Task A_note_edit_changes_the_key_of_every_bar_that_sounds_different_and_not_the_bars_before_it(string type, string extra, string edited)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        WriteKeys(rig.ProjectRoot);
        Made a = await Build(rig, Keys(type, Chords, extra), "inst");
        Made b = await Build(rig, Keys(type, edited, extra), "inst");   // the chord of bar 5
        int soundDiffers = 0, keyKept = 0;
        for (int bar = 0; bar < Bars; bar++)
        {
            long from = (long)bar * P.Bar;
            bool SameChannel(int c) => a.Take[c].AsSpan((int)from, P.Bar).SequenceEqual(b.Take[c].AsSpan((int)from, P.Bar));
            bool soundEqual = SameChannel(0) && SameChannel(1);
            bool keyEqual = a.Key(from, from + P.Bar) == b.Key(from, from + P.Bar);
            if (!soundEqual) soundDiffers++;
            if (keyEqual) keyKept++;
            if (!soundEqual) Assert.False(keyEqual, $"bar {bar + 1} sounds different and keeps its key");
            if (bar < (extra.Length == 0 ? 4 : 3)) Assert.True(keyEqual, $"bar {bar + 1} lies before the edit and has to keep its key");
        }

        output.WriteLine($"{type} {extra.Trim()}: {soundDiffers} of {Bars} bars sound different, {keyKept} keep their key");
        Assert.True(soundDiffers > 0);
    }

    [Fact]
    public async Task A_set_file_and_a_set_value_change_the_key_of_a_sampled_piano()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        WriteKeys(rig.ProjectRoot);
        Made basis = await Build(rig, Keys("piano", Chords), "inst");
        string key = basis.Key(0, P.Bar);
        Assert.Equal(key, (await Build(rig, Keys("piano", Chords), "inst")).Key(0, P.Bar));
        Assert.NotEqual(key, (await Build(rig, Keys("piano", Chords, "  gain -3 dB\n"), "inst")).Key(0, P.Bar));
        string file = Path.Combine(rig.ProjectRoot, "samples", "keys", "c4_r2.wav");
        File.SetLastWriteTimeUtc(file, File.GetLastWriteTimeUtc(file).AddHours(1));
        string touched = basis.Key(0, P.Bar);
        Assert.NotEqual(key, touched);
        Put(Path.Combine(rig.ProjectRoot, "samples", "keys"), "c4_r2", Tone(300, 65000, 3));
        string rewritten = basis.Key(0, P.Bar);
        Assert.NotEqual(touched, rewritten);
        File.WriteAllText(Path.Combine(rig.ProjectRoot, "samples", "keys", "set.json"), "{ \"gain\": -6 }");
        Assert.NotEqual(rewritten, basis.Key(0, P.Bar));   // the settings file of the set
    }

    private static string Sampled(string chords, string extra) => Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords {chords}\n}}\n"
        + $"sampler inst at 1 for {Bars} {{\n  file samples/one.wav\n  root 60\n{extra}  from chords.notes -> notes\n}}\n";

    [Theory]
    [InlineData("  mode oneshot\n")]
    [InlineData("  mode hold\n  release 400 ms\n")]
    public async Task A_sampler_through_the_planner_is_Builds_take(string extra)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Put(Path.Combine(rig.ProjectRoot, "samples"), "one", Tone(261.6, 200000, 2));   // rings past two bar lines
        Made m = await Build(rig, Sampled(Chords, extra), "inst");
        await Equal_to_build(m, "sampler " + extra.Trim());
    }

    [Fact]
    public async Task A_sampler_edit_of_a_note_the_file_or_a_value_changes_the_key()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string folder = Path.Combine(rig.ProjectRoot, "samples");
        Put(folder, "one", Tone(261.6, 30000));
        Made a = await Build(rig, Sampled(Chords, ""), "inst");
        Made b = await Build(rig, Sampled("Am F C G Dm F C G", ""), "inst");
        Assert.Equal(a.Key(P.Bar, 2 * P.Bar), b.Key(P.Bar, 2 * P.Bar));
        Assert.NotEqual(a.Key(4 * P.Bar, 5 * P.Bar), b.Key(4 * P.Bar, 5 * P.Bar));
        string key = a.Key(0, P.Bar);
        Assert.NotEqual(key, (await Build(rig, Sampled(Chords, "  gain -3 dB\n"), "inst")).Key(0, P.Bar));
        Put(folder, "one", Tone(300, 31000));
        Assert.NotEqual(key, a.Key(0, P.Bar));
    }

    [Fact]
    public async Task A_kit_made_of_voices_is_still_refused_with_its_reason()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(Header() + $"drums beat at 1 for {Bars} {{\n  kit drums/kit.ampledrum\n}}\n");
        Planner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), Bars, P.FromStart) { ProjectRoot = rig.ProjectRoot };
        NotSupportedException e = Assert.Throws<NotSupportedException>(() => planner.SegKey("beat", 0, P.Bar));
        Assert.Contains("a kit made of voices", e.Message, StringComparison.Ordinal);
    }

    private static bool Installed(string relative) => Directory.Exists(Path.Combine(AmpleHome.DefaultPath(), "audio-packs", "free", relative));

    [Fact]
    public async Task The_installed_hat_kit_with_its_choke_and_the_pizzicato_set_are_Builds_take()
    {
        if (!Installed("the-hat-with-the-phat/hihat") || !Installed("vsco-2-ce/violin-pizzicato"))
        {
            output.WriteLine("the packs are not installed here (AMPLE_HOME/audio-packs/free): this case did not run");
            return;
        }

        using EngineRig rig = await EngineRig.CreateAsync();
        Made hats = await Build(rig, Header() + $"drums hats at 1 for {Bars} {{\n  kit pack:free/the-hat-with-the-phat/hihat\n  choke open:hat\n"
            + "  pattern \"hat:.373.373.373.373 open:..6...6...6...6.\"\n  humanize 30 %\n}\n", "hats");
        await Equal_to_build(hats, "pack kit with choke");
        Made pizz = await Build(rig, Keys("piano", Chords, "  gain 10 dB\n").Replace("set samples/keys", "set pack:free/vsco-2-ce/violin-pizzicato", StringComparison.Ordinal), "inst");
        await Equal_to_build(pizz, "pack set");
        Assert.NotEqual(hats.Key(0, P.Bar), hats.Key(P.Bar, 2 * P.Bar));
    }
}
