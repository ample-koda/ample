using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// The float twin against the float take for the instruments that play files in ample 3 (sampler, gm, midi-render, ambience), with fixtures made in the test:
/// a sine WAV for the sampler and the ambience, <see cref="Sf2Songs.Plain"/> for the font. The miauw has no live twin: it is checked
/// as takes (a float take at ample 3, a 16-bit take at ample 2, the same sound within a 16-bit step).
/// </summary>
public sealed class FloatInstrumentFileTwinTests
{
    private const int Bars = 2;
    private const string Melody = "1:0:1.5:57:110 1:1:1:64:120 1:2.5:0.75:60:127 2:0:2:55:127 2:1:0.5:67:120 2:3.5:0.5:62:127";

    public static TheoryData<string, string> Families() => new()
    {
        { "sampler", "sampler inst at 1 for 2 {\n  from tune.notes -> notes\n  file samples/sine.wav\n  root 60\n}\n" },
        { "gm", "gm inst at 1 for 2 {\n  file \"font.sf2\"\n  program 5\n  from tune.notes -> notes\n}\n" },
        { "midi-render", "midi-render inst at 1 for 2 {\n  file \"font.sf2\"\n  program 5\n  from tune.notes -> notes\n}\n" },
        { "ambience", "ambience inst at 1 for 2 {\n  file samples/sine.wav\n}\n" },
    };

    private static string Song(int ample, string block) =>
        $"composition \"twin\" {{ ample {ample}  tempo 120  master-seed 7 }}\n"
        + $"midi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n}}\n" + block
        + "master master {\n  from inst.audio -> audio\n}\n";

    // two seconds of a sine at middle C, 16-bit mono at the song's rate
    private static byte[] SineWav()
    {
        short[] samples = [.. Enumerable.Range(0, 2 * P.Rate).Select(i => (short)Math.Round(12000 * Math.Sin(2 * Math.PI * 261.6256 * i / P.Rate)))];
        return Wav.Encode(samples, P.Rate);
    }

    private static async Task<(AmpleDocument Doc, byte[] Notes, byte[] Take, string Root)> BuildAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "samples", "sine.wav"), SineWav());
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Plain());
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(result.TakeId is not null, $"inst: {result.Status} {result.Message}");
        return (doc, TakeBytes(rig, result.TakeId!, "notes", false), TakeBytes(rig, result.TakeId!, "audio", true), rig.ProjectRoot);
    }

    private static byte[] TakeBytes(EngineRig rig, string takeId, string role, bool audio)
    {
        TakeRecord take = rig.Bank.GetTake(takeId);
        TakeDataRef? pick = audio ? take.Data.First(d => d.Role is "mix" or "audio" or "out") : take.Data.FirstOrDefault(d => d.Role == role);
        if (pick is null) return [];
        using Stream data = rig.Bank.OpenData(pick.DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }

    [Theory]
    [MemberData(nameof(Families))]
    public async Task The_float_twin_gives_the_samples_of_the_float_take(string family, string block)
    {
        string song = Song(3, block);
        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "samples"));
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "samples", "sine.wav"), SineWav());
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Plain());
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(result.TakeId is not null, $"{family}: {result.Status} {result.Message}");
        byte[] take = TakeBytes(rig, result.TakeId!, "audio", true);
        byte[] notes = P.NotesOf(rig, report, "tune");
        Assert.True(FloatTake.Is(take), family);
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(take);
        BlockNode node = doc.Blocks.Single(b => b.Name == "inst");
        StreamTiming timing = new StreamTiming(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(doc), false, true);
        IStreamingInstrument twin = StreamingInstruments.Create(node, EngineRig.Spec.Templates[node.Type], notes, timing, Bars, BuildEngine.SongSeed(doc, node), rig.ProjectRoot)
            ?? throw new InvalidOperationException(family + ": no twin");
        IFloatInstrument floating = Assert.IsAssignableFrom<IFloatInstrument>(twin);
        Assert.True(floating.GivesFloat, family);
        int frames = Math.Min(left.Length, Bars * P.Bar);
        float[] got = new float[frames * 2];
        for (int at = 0; at < frames; at += 1000)
        {
            int n = Math.Min(1000, frames - at);
            floating.RenderFloat(got.AsSpan(at * 2, n * 2), n, 2);
        }

        double loudest = 0;
        for (int i = 0; i < frames; i++)
        {
            loudest = Math.Max(loudest, Math.Abs(left[i]));
            Assert.True(got[i * 2] == left[i], $"{family} left at {i}: {got[i * 2]} against {left[i]}");
            Assert.True(got[(i * 2) + 1] == (stereo ? right[i] : left[i]), $"{family} right at {i}");
        }

        Assert.True(loudest > 0.001, family + " is silent");
    }

    [Theory]
    [MemberData(nameof(Families))]
    public async Task The_same_song_at_ample_2_is_a_16_bit_take(string family, string block)
    {
        (_, _, byte[] take, _) = await BuildAsync(Song(2, block));
        Assert.False(FloatTake.Is(take), family);
    }

    [Theory]
    [InlineData("miauw", "miauw inst at 1 for 2 {\n  from tune.notes -> notes\n}\n")]
    public async Task A_block_without_a_live_twin_is_a_float_take_at_ample_3_and_a_16_bit_take_at_ample_2(string family, string block)
    {
        string? setup = family == "sequencer" ? "sequences" : null;
        (_, _, byte[] four, _) = await TryBuildAsync(Song(3, block), setup);
        (_, _, byte[] three, _) = await TryBuildAsync(Song(2, block), setup);
        Assert.NotEmpty(four);
        Assert.NotEmpty(three);
        Assert.True(FloatTake.Is(four), family);
        Assert.False(FloatTake.Is(three), family);
        SameSound(family, four, three);
    }

    // channel by channel (a stereo 16-bit take is interleaved: its samples are not the left channel): the float take is the 16-bit one within a step
    private static void SameSound(string family, byte[] four, byte[] three)
    {
        (float[] fl, float[] fr, _, _) = FloatTake.Decode(four);
        (float[] sl, float[] sr, _, _) = FloatTake.Decode(three);
        Assert.True(fl.Any(v => Math.Abs(v) > 0.001f), family + ": the float take is silent");
        int n = Math.Min(fl.Length, sl.Length);
        for (int i = 0; i < n; i++)
        {
            Assert.True(Math.Abs((fl[i] - sl[i]) * 32768.0) <= 1.0, $"{family} left at {i}: {fl[i] * 32768.0} against {sl[i] * 32768.0}");
            Assert.True(Math.Abs((fr[i] - sr[i]) * 32768.0) <= 1.0, $"{family} right at {i}: {fr[i] * 32768.0} against {sr[i] * 32768.0}");
        }
    }

    private static async Task<(AmpleDocument? Doc, byte[] Notes, byte[] Take, string Root)> TryBuildAsync(string song, string? folder)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        if (folder is not null) Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, folder));
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        return result.TakeId is null ? (doc, [], [], rig.ProjectRoot) : (doc, [], TakeBytes(rig, result.TakeId, "audio", true), rig.ProjectRoot);
    }

    // a small format 0 MIDI file at 480 ppq: C4 for a beat, then E4 and G4 for two beats
    private static byte[] SmallMid()
    {
        byte[] body =
        [
            0, 0x90, 60, 100, 0x83, 0x60, 0x80, 60, 0, 0, 0x90, 64, 110, 0x87, 0x40, 0x80, 64, 0, 0, 0x90, 67, 110, 0x87, 0x40, 0x80, 67, 0, 0, 0xFF, 0x2F, 0,
        ];
        List<byte> file = [.. "MThd"u8.ToArray(), 0, 0, 0, 6, 0, 0, 0, 1, 0x01, 0xE0, .. "MTrk"u8.ToArray(), 0, 0, 0, (byte)body.Length, .. body];
        return [.. file];
    }

    [Fact]
    public async Task A_midi_block_with_a_font_is_a_float_take_at_ample_3_and_a_16_bit_take_at_ample_2()
    {
        const string Block = "midi inst at 1 for 2 {\n  file \"tune.mid\"\n}\n";
        byte[] four = await MidiTakeAsync(3, Block);
        byte[] three = await MidiTakeAsync(2, Block);
        Assert.NotEmpty(four);   // the block makes an audio take of its own (no font needed)
        Assert.NotEmpty(three);
        Assert.True(FloatTake.Is(four));
        Assert.False(FloatTake.Is(three));
        SameSound("midi", four, three);
    }

    private static async Task<byte[]> MidiTakeAsync(int ample, string block)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "tune.mid"), SmallMid());
        await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Plain());
        string song = $"composition \"twin\" {{ ample {ample}  tempo 120  master-seed 7 }}\n" + block + "master master {\n  from inst.audio -> audio\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        BlockResult result = report.Blocks.Single(b => b.Block == "inst");
        Assert.True(result.TakeId is not null, $"midi: {result.Status} {result.Message}");
        return TakeBytes(rig, result.TakeId!, "audio", true);
    }
}
