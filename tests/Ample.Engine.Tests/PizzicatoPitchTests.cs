using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The pitch of vsco-2-ce/violin-pizzicato (issue 2576): every file sounds one octave above its name (g2.wav is G3). Ample 3 is released and reads the names as
/// written, so the set sounds an octave high there; from <see cref="AmpleVersions.PizzicatoOctaveFrom"/> a block plays the written note, and
/// <c>tuning ample-legacy-v0.3.0</c> keeps ample 3's reading. The pack is faked with sines at the pitch the real files hold.
/// </summary>
[Collection("Set tuning fingerprints")]
public sealed class PizzicatoPitchTests : IDisposable
{
    private const int Rate = 44100;
    private const string Set = "pack:free/vsco-2-ce/violin-pizzicato";
    private const int Four = AmpleVersions.PizzicatoOctaveFrom;

    private readonly string project = Directory.CreateTempSubdirectory("ample-pizz-").FullName;

    public PizzicatoPitchTests()
    {
        string packs = Path.Combine(project, "fake-packs"), set = Path.Combine(packs, "free", "vsco-2-ce", "violin-pizzicato");
        Directory.CreateDirectory(set);
        // the file name and the note it holds: one octave above the name, as measured on the real files
        foreach ((string name, int midi) in new[] { ("g2", 43), ("b2", 47), ("d3", 50), ("f#3", 54) }) File.WriteAllBytes(Path.Combine(set, name + ".wav"), Wav(Hz(midi + 12)));
        AmpleHome.RegisterBuildPacks(project, [packs]);
    }

    public void Dispose()
    {
        AmpleHome.UnregisterBuildPacks(project);
        Directory.Delete(project, true);
    }

    private static double Hz(int midi) => 440.0 * Math.Pow(2, (midi - 69) / 12.0);

    private static byte[] Wav(double hz)
    {
        int count = Rate * 3;
        using MemoryStream stream = new();
        using BinaryWriter w = new(stream);
        w.Write(Encoding.ASCII.GetBytes("RIFF"));
        w.Write(36 + (count * 2));
        w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        w.Write(16);
        w.Write((short)1);
        w.Write((short)1);
        w.Write(Rate);
        w.Write(Rate * 2);
        w.Write((short)2);
        w.Write((short)16);
        w.Write(Encoding.ASCII.GetBytes("data"));
        w.Write(count * 2);
        for (int i = 0; i < count; i++) w.Write((short)Math.Round(12000 * Math.Sin(2 * Math.PI * hz * i / Rate)));
        return stream.ToArray();
    }

    // one note per bar, a whole bar long, of a piano block (the song text says ample 3; the version the renderer is given decides, as the build gives it)
    private async Task<double[]> RenderAsync(int version, string? tuning, int[] pitches)
    {
        int bar = Rate * 2;   // 4 beats at 120 BPM
        string line = tuning is null ? string.Empty : $"  tuning {tuning}\n";
        string song = $"composition \"t\" {{ ample 3  tempo 120  master-seed 7 }}\n\npiano b {{\n  set {Set}\n  humanize 0\n{line}}}\n";
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) document = Parser.Parse(song, EngineRig.Spec);
        BlockNode block = document.Blocks.Single(b => b.Name == "b");
        string notes = "{\"notes\":[" + string.Join(",", pitches.Select((p, i) => $"{{\"bar\":{1 + i},\"pitch\":{p},\"beat\":0,\"beats\":4,\"velocity\":100}}")) + "]}";
        RenderRequest request = new(block, EngineRig.Spec.Templates["piano"], Rate, bar, 1, pitches.Length, Enumerable.Range(1, pitches.Length).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Encoding.UTF8.GetBytes(notes) }, 7, project)
        { AmpleVersion = version, BeatsPerBar = 4 };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "piano").RenderAsync(request, CancellationToken.None);
        return [.. ChannelAudio.Decode(outputs.First(o => o.Role == "audio").Data).Buffer.Left.Select(s => (double)s)];
    }

    private static void AssertPitches(double[] audio, double[] expected)
    {
        int bar = Rate * 2;
        double[] off = [.. expected.Select((hz, i) => Math.Abs(PitchMeter.Measure(audio.Skip(i * bar).Take(bar).ToArray(), Rate, 0.12, 0.45, hz).Cents))];
        Assert.All(off, cents => Assert.InRange(cents, 0, 8));
    }

    [Fact]
    public async Task Ample_3_keeps_the_names_as_written_so_the_set_sounds_an_octave_high()
    {
        // 0.3.0 played it so: a released version never moves (the bytes of ample 3 with and without the legacy word of 0.3.0 are the same)
        double[] three = await RenderAsync(3, null, [43, 50]);
        AssertPitches(three, [Hz(55), Hz(62)]);
        Assert.Equal(three, await RenderAsync(3, SetTuning.Legacy030, [43, 50]));
        Assert.Equal(three, await RenderAsync(3, SetTuning.Exact, [43, 50]));
    }

    [Fact]
    public async Task From_ample_4_a_block_plays_the_written_note() => AssertPitches(await RenderAsync(Four, null, [55, 62]), [Hz(55), Hz(62)]);

    [Fact]
    public async Task The_legacy_word_of_0_3_0_keeps_the_sound_of_ample_3_in_ample_4() =>
        AssertPitches(await RenderAsync(Four, SetTuning.Legacy030, [43, 50]), [Hz(55), Hz(62)]);

    [Fact]
    public async Task The_legacy_word_of_0_2_2_reads_the_names_as_written_in_ample_4_too() =>
        AssertPitches(await RenderAsync(Four, SetTuning.Legacy, [43, 50]), [Hz(55), Hz(62)]);

    // a sequencer channel: its own word decides; exact reads the table of the song's version
    private async Task<double[]> SequencerAsync(int version, string channelWords)
    {
        File.WriteAllText(Path.Combine(project, "band.seq"),
            $"sequencer 1\nchannel n notes set={Set}{channelWords}\npattern p bars=2\n  n 1:0:4:55:100 2:0:4:62:100\nplaylist\n  clip p track=1 at=1 for=2\n");
        AmpleDocument document;
        using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented))
        {
            document = Parser.Parse("composition \"t\" { ample 3  tempo 120  master-seed 7 }\n\nsequencer s {\n  file band.seq\n}\n", EngineRig.Spec);
        }

        BlockNode block = document.Blocks.Single(b => b.Name == "s");
        RenderRequest request = new(block, EngineRig.Spec.Templates["sequencer"], Rate, Rate * 2, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]>(), 7, project)
        {
            AmpleVersion = version,
        };
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "sequencer").RenderAsync(request, CancellationToken.None);
        return [.. ChannelAudio.Decode(outputs.First(o => o.Role == "mix").Data).Buffer.Left.Select(s => (double)s)];
    }

    [Fact]
    public async Task A_channel_with_tuning_exact_moves_only_from_ample_4()
    {
        AssertPitches(await SequencerAsync(3, " tuning=exact"), [Hz(67), Hz(74)]);   // ample 3: names as written, one octave high
        AssertPitches(await SequencerAsync(Four, " tuning=exact"), [Hz(55), Hz(62)]);
        AssertPitches(await SequencerAsync(Four, string.Empty), [Hz(67), Hz(74)]);   // no word: the names as written, whatever the version
        AssertPitches(await SequencerAsync(Four, " tuning=" + SetTuning.Legacy030), [Hz(67), Hz(74)]);
    }
}
