using System.Security.Cryptography;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Tests that teach the loader a fingerprint (a static of SetTuning) run one after the other and restore it.</summary>
[CollectionDefinition("Set tuning fingerprints", DisableParallelization = true)]
public sealed class SetTuningFingerprintRun;

/// <summary>
/// The pitch of the growlybass pack (issue 2484): its files are named an octave above the pitch they hold (a2.wav is A1, 55 Hz). From ample 3 (tuning exact) a bass
/// block plays a written note an octave under the written note, as the docs say, and a piano block at the written note; ample 1 and 2 (tuning ample-legacy-v0.2.2)
/// play the names as written, so the bass sounded two octaves under. The pack is faked here with sines at the pitch the real files hold (e2 41.2, a2 55, c3 65.4, a3 110 Hz).
/// A copy of the pack in a folder of the project is known by its content (the fingerprint of its wav files, taught to SetTuning for the test).
/// </summary>
[Collection("Set tuning fingerprints")]
public sealed class GrowlybassPitchTests : IDisposable
{
    private const int Rate = 44100;
    private const string Set = "pack:free/growlybass/sustain";
    private const string Copy = "samples/growly";

    private readonly string project = Directory.CreateTempSubdirectory("ample-growly-").FullName;
    private readonly List<IDisposable> taught = [];

    public GrowlybassPitchTests()
    {
        string packs = Path.Combine(project, "fake-packs"), set = Path.Combine(packs, "free", "growlybass", "sustain"), copy = Path.Combine(project, "samples", "growly");
        Directory.CreateDirectory(set);
        Directory.CreateDirectory(copy);
        // the file name and the frequency it holds (the real files: a2.wav measures 54.8 Hz in every take)
        foreach ((string name, double hz) in new[] { ("e2", Hz(28)), ("a2", Hz(33)), ("c3", Hz(36)), ("a3", Hz(45)) })
        {
            byte[] wav = Wav(hz);
            File.WriteAllBytes(Path.Combine(set, name + ".wav"), wav);
            File.WriteAllBytes(Path.Combine(copy, name + ".wav"), wav);
        }

        AmpleHome.RegisterBuildPacks(project, [packs]);
    }

    public void Dispose()
    {
        foreach (IDisposable item in taught) item.Dispose();
        AmpleHome.UnregisterBuildPacks(project);
        Directory.Delete(project, true);
    }

    /// <summary>The frequency of a MIDI note (A4 = 69 = 440 Hz).</summary>
    private static double Hz(int midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

    private static byte[] Wav(double hz, int rate = Rate)
    {
        int count = rate * 3;
        using MemoryStream stream = new();
        using BinaryWriter w = new(stream);
        w.Write(Encoding.ASCII.GetBytes("RIFF")); w.Write(36 + (count * 2)); w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(rate); w.Write(rate * 2); w.Write((short)2); w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data")); w.Write(count * 2);
        for (int i = 0; i < count; i++) w.Write((short)Math.Round(12000 * Math.Sin(2 * Math.PI * hz * i / rate)));
        return stream.ToArray();
    }

    /// <summary>Teaches SetTuning the fingerprint of the folder of the project (as if it were a copy of the real pack).</summary>
    private void Teach(string relative)
    {
        string folder = Path.Combine(project, relative);
        IEnumerable<(string, string)> files = Directory.GetFiles(folder, "*.wav")
            .Select(f => (Path.GetFileNameWithoutExtension(f), "sha256:" + Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f)))));
        taught.Add(SetTuning.Learn(SetTuning.Fingerprint(files), -12));
    }

    /// <summary>The place of a take: the sample rate, the beats of a bar and the first bar of the range.</summary>
    public sealed record Place(int Rate, int Beats, int FirstBar)
    {
        public override string ToString() => $"{Rate} Hz, {Beats} beats, bar {FirstBar}";
    }

    public static TheoryData<int, int, int> Places => new() { { 44100, 4, 1 }, { 48000, 3, 3 } };

    // the bass block strikes four times a bar whatever the meter (found with this test: in 3/4 the fourth strike of a bar lands on the next bar), so it is measured in 4/4 here
    public static TheoryData<int, int, int> BassPlaces => new() { { 44100, 4, 1 }, { 48000, 4, 3 } };

    // one note per bar, a whole bar long; returns the left channel of the block
    private async Task<double[]> RenderAsync(string type, int version, string? tuning, int[] pitches, string set = Set, Place? place = null)
    {
        Place at = place ?? new Place(Rate, 4, 1);
        int bar = (int)(at.Rate * at.Beats * 60.0 / 120);   // 120 BPM
        string line = tuning is null ? string.Empty : $"  tuning {tuning}\n";
        string song = $"composition \"t\" {{ ample {version}  tempo 120  master-seed 7 }}\n\n{type} b {{\n  set {set}\n  humanize 0\n{line}}}\n";
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "b");
        string notes = "{\"notes\":[" + string.Join(",", pitches.Select((p, i) => $"{{\"bar\":{at.FirstBar + i},\"pitch\":{p},\"beat\":0,\"beats\":{at.Beats},\"velocity\":100}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], at.Rate, bar, at.FirstBar, pitches.Length, Enumerable.Range(at.FirstBar, pitches.Length).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, project)
        { AmpleVersion = version, BeatsPerBar = at.Beats };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        return [.. ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer.Left.Select(s => (double)s)];
    }

    // the pitch, in cents against the number worked out by hand, of the first beat of the bar i (counted from the first bar of the range)
    private static double CentsOff(double[] audio, int index, double expectedHz, Place? place = null)
    {
        Place at = place ?? new Place(Rate, 4, 1);
        int bar = (int)(at.Rate * at.Beats * 60.0 / 120);
        return PitchMeter.Measure(audio.Skip(index * bar).Take(bar).ToArray(), at.Rate, 0.12, 0.45, expectedHz).Cents;
    }

    private static void AssertPitches(double[] audio, double[] expected, Place? place = null)
    {
        double[] off = [.. expected.Select((hz, i) => Math.Abs(CentsOff(audio, i, hz, place)))];
        Assert.All(off, cents => Assert.InRange(cents, 0, 8));
    }

    [Theory]
    [MemberData(nameof(BassPlaces))]
    [Trait("Speed", "Slow")]
    public async Task Ample_3_bass_plays_a_written_note_an_octave_under_it(int rate, int beats, int firstBar)
    {
        // written -> sounding: the bass block plays the octave under the written note (docs/samples.md), the set is read at the pitch it holds
        // e2 (40) -> E1 41.20 Hz; g2 (43) -> a2.wav (55 Hz) two semitones down = 49.00 Hz (G1); a2 (45) -> A1 55 Hz; c3 (48) -> 65.41 Hz; d3 (50) -> c3.wav up two = 73.42 Hz (D2)
        Place place = new(rate, beats, firstBar);
        double[] audio = await RenderAsync("bass", 3, null, [40, 43, 45, 48, 50], place: place);
        AssertPitches(audio, [Hz(28), Hz(31), Hz(33), Hz(36), Hz(38)], place);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [Trait("Speed", "Slow")]
    public async Task Ample_2_and_1_bass_keep_the_old_pitch_two_octaves_under_the_name(int version)
    {
        // ample 2 reads the file names as written: written a3 (57) -> pitch 45 -> a2.wav at its pitch (55 Hz); written g3 (55) -> 43 -> two down from a2.wav = 49.00 Hz; written e3 -> e2.wav 41.20 Hz
        double[] audio = await RenderAsync("bass", version, null, [52, 55, 57, 60, 62]);
        AssertPitches(audio, [Hz(28), Hz(31), Hz(33), Hz(36), Hz(38)]);
    }

    [Theory]
    [MemberData(nameof(Places))]
    public async Task Ample_3_piano_plays_the_written_note(int rate, int beats, int firstBar)
    {
        // written a2 (45) -> a2.wav an octave up = 110 Hz (A2); written e2 (40) -> e2.wav up 12 = 82.41 Hz
        Place place = new(rate, beats, firstBar);
        AssertPitches(await RenderAsync("piano", 3, null, [45, 40], place: place), [Hz(45), Hz(40)], place);
    }

    [Fact]
    public async Task Ample_2_piano_keeps_the_old_pitch_an_octave_under_the_name() =>
        AssertPitches(await RenderAsync("piano", 2, null, [45, 40]), [Hz(33), Hz(28)]);

    [Theory]
    [InlineData("bass", 44100, 4, 1)]
    [InlineData("piano", 44100, 4, 1)]
    [InlineData("bass", 48000, 3, 3)]
    [InlineData("piano", 48000, 3, 3)]
    public async Task Writing_the_default_equals_leaving_it_out_and_the_word_overrules_the_version(string type, int rate, int beats, int firstBar)
    {
        Place place = new(rate, beats, firstBar);
        int[] written = [43, 48];
        double[] three = await RenderAsync(type, 3, null, written, place: place), threeExact = await RenderAsync(type, 3, SetTuning.Exact, written, place: place);
        double[] twoExact = await RenderAsync(type, 2, SetTuning.Exact, written, place: place), two = await RenderAsync(type, 2, null, written, place: place);
        double[] twoLegacy = await RenderAsync(type, 2, SetTuning.Legacy, written, place: place), threeLegacy = await RenderAsync(type, 3, SetTuning.Legacy, written, place: place);
        Assert.Equal(three, threeExact);
        Assert.Equal(two, twoLegacy);
        Assert.NotEqual(two, three);
        if (type == "bass" && beats != 4)
        {
            // from ample 3 a sample-set bass counts its notes in the song's meter (#2583), so outside 4/4 an ample 2 and an ample 3 take differ whatever the
            // tuning word says: the word is shown to overrule the version within each version
            Assert.NotEqual(three, threeLegacy);
            Assert.NotEqual(two, twoExact);
            return;
        }

        Assert.Equal(three, twoExact);
        Assert.Equal(two, threeLegacy);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_copy_of_the_pack_in_a_project_folder_is_shifted_in_ample_3_and_left_alone_in_ample_2()
    {
        Teach(Copy);
        double[] three = await RenderAsync("bass", 3, null, [40, 43, 45], Copy), two = await RenderAsync("bass", 2, null, [52, 55, 57], Copy);
        AssertPitches(three, [Hz(28), Hz(31), Hz(33)]);
        AssertPitches(two, [Hz(28), Hz(31), Hz(33)]);
        // the same bytes as the pack: the copy plays what the pack plays
        Assert.Equal(await RenderAsync("bass", 3, null, [40, 43, 45]), three);
        Assert.Equal(await RenderAsync("bass", 2, null, [40, 43, 45]), await RenderAsync("bass", 2, null, [40, 43, 45], Copy));
    }

    [Fact]
    public async Task A_folder_with_one_wav_changed_is_not_taken_for_the_pack()
    {
        Teach(Copy);
        File.WriteAllBytes(Path.Combine(project, "samples", "growly", "a3.wav"), Wav(Hz(45) * 1.0005));
        // not recognised: ample 3 reads the names as written, like ample 2 does
        Assert.Equal(await RenderAsync("bass", 2, null, [40, 43], Copy), await RenderAsync("bass", 3, null, [40, 43], Copy));
    }

    [Fact]
    public async Task A_folder_the_fingerprint_does_not_know_is_left_alone_in_ample_3()
    {
        // without Teach: the fake files are not the real pack
        Assert.Equal(await RenderAsync("bass", 2, null, [40, 43], Copy), await RenderAsync("bass", 3, null, [40, 43], Copy));
    }

    // a sequencer channel keeps the old pitch until it says tuning=exact (its sequence file is not migrated); two bars of the song, from firstBar on
    private async Task<double[]> SequencerAsync(string type, string channelWords, int rate = Rate, int firstBar = 1)
    {
        string notes = type == "bass" ? "1:0:4:57:100 2:0:4:52:100" : "1:0:4:45:100 2:0:4:40:100";
        File.WriteAllText(Path.Combine(project, "band.seq"),
            $"sequencer 1\nchannel n {type} set={Set}{channelWords}\npattern p bars=2\n  n {notes}\nplaylist\n  clip p track=1 at={firstBar} for=2\n");
        AmpleDocument document;
        string song = "composition \"t\" { ample 3  tempo 120  master-seed 7 }\n\nsequencer s {\n  file band.seq\n}\n";
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "s");
        HashSet<int> bars = [firstBar, firstBar + 1];
        RenderRequest request = new(block, EngineRig.Spec.Templates["sequencer"], rate, 4 * rate / 2, firstBar, 2, bars, new Dictionary<string, byte[]>(), 7, project)
        {
            AmpleVersion = 3,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "sequencer").RenderAsync(request, CancellationToken.None);
        return [.. ChannelAudio.Decode(outputs.First(o => o.Role == "mix").Data).Buffer.Left.Select(s => (double)s)];
    }

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(48000, 3)]
    [Trait("Speed", "Slow")]
    public async Task A_notes_channel_keeps_the_old_pitch_without_tuning_and_plays_the_written_note_with_tuning_exact(int rate, int firstBar)
    {
        // written a2 (45) and e2 (40) as written; the old reading plays a2.wav and e2.wav as they are (55 Hz, 41.2 Hz)
        Place place = new(rate, 4, firstBar);
        AssertPitches(await SequencerAsync("notes", string.Empty, rate, firstBar), [Hz(33), Hz(28)], place);
        AssertPitches(await SequencerAsync("notes", " tuning=" + SetTuning.Legacy, rate, firstBar), [Hz(33), Hz(28)], place);
        AssertPitches(await SequencerAsync("notes", " tuning=exact", rate, firstBar), [Hz(45), Hz(40)], place);
    }

    [Theory]
    [InlineData(44100, 1)]
    [InlineData(48000, 3)]
    [Trait("Speed", "Slow")]
    public async Task A_bass_channel_plays_an_octave_under_the_written_note_with_tuning_exact(int rate, int firstBar)
    {
        // the bass channel shifts by -12: written a3 (57) and e3 (52); the old reading plays a2.wav and e2.wav as they are
        Place place = new(rate, 4, firstBar);
        AssertPitches(await SequencerAsync("bass", string.Empty, rate, firstBar), [Hz(33), Hz(28)], place);
        AssertPitches(await SequencerAsync("bass", " tuning=exact", rate, firstBar), [Hz(45), Hz(40)], place);
    }

    [Theory]
    [InlineData(" tuning=\"exact\"")]
    [InlineData(" tuning=Exact")]
    public async Task The_channel_word_is_read_as_the_block_word_is(string words) =>
        AssertPitches(await SequencerAsync("notes", words), [Hz(45), Hz(40)]);

    [Fact]
    public async Task A_channel_word_that_is_no_tuning_is_an_error()
    {
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => SequencerAsync("notes", " tuning=exakt"));
        Assert.Equal("AMP5380", refused.DiagnosticCode);
    }
}
