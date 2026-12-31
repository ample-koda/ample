using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Fuse plays a drums block with a <c>synth:</c> kit (the voices of a drum-voice block of the song) and a sampler 2.0 that notes cut (<c>choke</c>) from the live twin, as Pulse
/// does: FuseInstruments gives the twin the song's drum-voice blocks, and the host builds the clips that cut a sampler and gives their notes as its choke inputs. Each twin is
/// the engine's take sample for sample, in buffers of an odd size. Every new input of the twin has a test that it changes the output and a test that its default
/// (an empty list, the built-in kit written out) is the same as leaving it out.
/// </summary>
public sealed class FuseDrumVoiceChokeTests : IAsyncLifetime
{
    private const int Rate = 44100;   // the rate the song builds at (BuildEngine.Clock), so the twin is compared with its take
    private const int Odd = 777;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-fuse-dv-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;
    private string songPath = string.Empty;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        songPath = session.FirstSong;
        // a file that rings for a second and a half, so that a cut inside it is heard; written once (its write time is part of a key)
        short[] x = [.. Enumerable.Range(0, 72000).Select(i => (short)(9000 * Math.Exp(-1.5 * i / (double)Rate) * Math.Sin(2 * Math.PI * 220 * i / Rate)))];
        await File.WriteAllBytesAsync(Path.Combine(session.ProjectRoot, "hit.wav"), Ample.Audio.Engine.StereoWav.Encode(new(x, x), Rate));
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    private const string Header = "composition \"fuse-dv\" { ample 2  tempo 120  master-seed 7 }\n";

    private static string Pad(string decay) =>
        $"drum-voice pad {{\n  voice kick {{\n    preset 808-kick\n    decay {decay}\n  }}\n  voice snare {{\n    preset 909-snare\n  }}\n}}\n";

    private static string DrumSong(string kit, string decay = "300ms") =>
        Header + Pad(decay)
        + $"drums beat at 1 for 2 {{\n{kit}  pattern \"kick:x...x...x..x.... snare:....x.......x...\"\n}}\nmaster out {{\n  from beat.audio -> audio\n}}\n";

    private static string SamplerSong(string cut, string lead) =>
        Header
        + "midi-clip chords at 1 for 4 {\n  chords Am F C G\n}\n"   // the shape of PulseSamplerChokeTests, whose cuts are heard
        + $"midi-clip cutter at 1 for 4 {{\n  chords {cut}\n}}\n"
        + $"sampler lead at 1 for 4 {{\n  from chords.notes -> notes\n  file hit.wav\n{lead}}}\nmaster out {{\n  from lead.audio -> audio\n}}\n";

    private const string Cut = "  from cutter.notes -> choke\n  choke { }\n";

    [Fact]
    public async Task A_synth_kit_plays_live_in_Fuse_as_Build_makes_it()
    {
        string song = DrumSong("  kit synth:pad\n");
        AmpleDocument parsed = session!.ParseForPlay(song);
        IStreamingInstrument twin = Twin(parsed, "beat", null, null);
        short[][] take = await TakeOf(song, "beat");
        AssertSame(take, Play(twin, Odd));
        Assert.Null(StreamingInstruments.TakeReason(parsed.Blocks.Single(b => b.Name == "beat"), session.ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(parsed.Blocks)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task A_loud_kit_of_a_song_without_the_word_plays_as_its_take_in_every_ample(int ample)
    {
        string song = DrumSong("  kit synth:pad\n").Replace("ample 2 ", $"ample {ample}  takes 16 ", StringComparison.Ordinal)
            .Replace("    preset 909-snare\n", "    preset 909-snare\n    level 9 dB\n", StringComparison.Ordinal);
        Assert.DoesNotContain(VoicePeaks.Parameter, song, StringComparison.Ordinal);
        short[][] take = await TakeOf(song, "beat"), cut = await TakeOf(song.Replace("  kit synth:pad\n", "  kit synth:pad\n  voice-peaks ample-legacy-v0.3.2\n", StringComparison.Ordinal), "beat");
        Assert.Equal(ample == 4, !take[0].AsSpan().SequenceEqual(cut[0]));   // only ample 4 has the new reading
        AssertSame(take, Play(Twin(session!.ParseForPlay(song), "beat", null, null), Odd));
    }

    [Fact]
    public async Task The_text_of_the_drum_voice_block_changes_what_a_synth_kit_plays()
    {
        string slow = DrumSong("  kit synth:pad\n", "300ms"), quick = DrumSong("  kit synth:pad\n", "40ms");
        short[][] a = Play(Twin(session!.ParseForPlay(slow), "beat", null, null), Odd), b = Play(Twin(session.ParseForPlay(quick), "beat", null, null), Odd);
        Assert.NotEqual(0, Differing(a, b));
        AssertSame(await TakeOf(quick, "beat"), b);   // and the short one is still the build's
    }

    [Fact]
    public void A_synth_kit_that_the_caller_gives_no_blocks_for_has_no_twin()
    {
        // the voices are the song's drum-voice blocks: without them the twin cannot be made, and its take plays (the reason is given before)
        AmpleDocument parsed = session!.ParseForPlay(DrumSong("  kit synth:pad\n"));
        BlockNode node = parsed.Blocks.Single(b => b.Name == "beat");
        Assert.NotNull(StreamingInstruments.TakeReason(node, session.ProjectRoot));
        Assert.Null(StreamingInstruments.TakeReason(node, session.ProjectRoot, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(parsed.Blocks)));
    }

    [Fact]
    public void The_built_in_kit_written_out_is_the_kit_left_out()
    {
        short[][] written = Play(Twin(session!.ParseForPlay(DrumSong("  kit ample-circuit\n")), "beat", null, null), Odd);
        short[][] omitted = Play(Twin(session.ParseForPlay(DrumSong(string.Empty)), "beat", null, null), Odd);
        Assert.Equal(0, Differing(written, omitted));
        Assert.Contains(written[0], s => s != 0);   // not two silences that are the same
    }

    [Fact]
    public async Task A_sampler_cut_by_a_clip_plays_live_in_Fuse_as_Build_makes_it()
    {
        string song = SamplerSong("Dm Bb F C", Cut);
        AmpleDocument parsed = session!.ParseForPlay(song);
        BlockNode lead = parsed.Blocks.Single(b => b.Name == "lead");
        (IReadOnlyDictionary<string, byte[]>? cuts, string why) = await FuseChainHost.ChokeNotesAsync(session, songPath, song, parsed, lead, Rate);
        Assert.Equal(string.Empty, why);
        Assert.Equal(["choke"], cuts!.Keys);
        short[][] heard = Play(Twin(parsed, "lead", await NotesOf(song, "chords"), cuts), Odd);
        AssertSame(await TakeOf(song, "lead"), heard);
    }

    // the group is in another block, so the sampler itself cannot say that it misses its cuts: a turned knob made a twin that rang on
    [Fact]
    public async Task A_knob_on_a_sampler_that_a_drum_group_cuts_keeps_the_cuts()
    {
        string song = Header + "midi-clip chords at 1 for 2 {\n  chords Am F\n}\n"
            + "sampler lead at 1 for 2 {\n  from chords.notes -> notes\n  file hit.wav\n  choke { group low }\n}\n"
            + "drums beat at 1 for 2 {\n  kit 808\n  pattern \"kick:..x...x...x..x..\"\n  voice kick { choke { cuts low } }\n}\n"
            + "mixer mix {\n  from lead.audio -> audio1\n  from beat.audio -> audio2\n}\nmaster out {\n  from mix.audio -> audio\n}\n";
        AmpleDocument parsed = session!.ParseForPlay(song), turned = session.ParseForPlay(song.Replace("  file hit.wav\n", "  file hit.wav\n  gain -3 dB\n", StringComparison.Ordinal));
        BlockNode lead = turned.Blocks.Single(b => b.Name == "lead");
        (IReadOnlyDictionary<string, byte[]>? cuts, string why) = await FuseChainHost.ChokeNotesAsync(session, songPath, song, parsed, lead, Rate);
        Assert.Equal(string.Empty, why);
        byte[] chords = await NotesOf(song, "chords");
        InstrumentInput place = new(Twin(parsed, "lead", chords, cuts), Rate, 2, chords) { Cuts = cuts };
        IStreamingInstrument fresh = Assert.IsType<IStreamingInstrument>(
            FuseChainHost.Retuned(session.Spec, session.ProjectRoot, turned, lead, place, place.Instrument, null), exactMatch: false);
        short[][] heard = Play(fresh, Odd);
        AssertSame(Play(Twin(turned, "lead", chords, cuts), Odd), heard);
        Assert.NotEqual(0, Differing(Play(Twin(turned, "lead", chords, null), Odd), heard));
    }

    [Fact]
    public async Task The_cuts_change_what_a_sampler_plays()
    {
        string song = SamplerSong("Dm Bb F C", Cut), plain = SamplerSong("Dm Bb F C", "  choke { }\n");
        AmpleDocument parsed = session!.ParseForPlay(song);
        (IReadOnlyDictionary<string, byte[]>? cuts, _) = await FuseChainHost.ChokeNotesAsync(session, songPath, song, parsed, parsed.Blocks.Single(b => b.Name == "lead"), Rate);
        byte[] chords = await NotesOf(song, "chords");
        short[][] cut = Play(Twin(parsed, "lead", chords, cuts), Odd);
        short[][] free = Play(Twin(session.ParseForPlay(plain), "lead", chords, null), Odd);
        Assert.NotEqual(0, Differing(cut, free));
    }

    [Fact]
    public async Task A_sampler_that_is_cut_and_gets_no_cuts_has_no_twin()
    {
        string song = SamplerSong("Dm Bb F C", Cut);
        AmpleDocument parsed = session!.ParseForPlay(song);
        Assert.Null(FuseInstruments.Create(session.Spec, session.ProjectRoot, parsed, parsed.Blocks.Single(b => b.Name == "lead"), await NotesOf(song, "chords"), Rate));
    }

    [Fact]
    public async Task An_empty_list_of_cuts_is_no_list_for_a_sampler_nothing_cuts()
    {
        string song = SamplerSong("Dm Bb F C", "  choke { }\n");
        AmpleDocument parsed = session!.ParseForPlay(song);
        byte[] chords = await NotesOf(song, "chords");
        short[][] omitted = Play(Twin(parsed, "lead", chords, null), Odd);
        short[][] empty = Play(Twin(parsed, "lead", chords, new Dictionary<string, byte[]>()), Odd);
        Assert.Equal(0, Differing(omitted, empty));
        Assert.Contains(omitted[0], s => s != 0);
        (IReadOnlyDictionary<string, byte[]>? cuts, string why) = await FuseChainHost.ChokeNotesAsync(session!, songPath, song, parsed, parsed.Blocks.Single(b => b.Name == "lead"), Rate);
        Assert.Null(cuts);
        Assert.Equal(string.Empty, why);
    }

    private IStreamingInstrument Twin(AmpleDocument parsed, string block, byte[]? notes, IReadOnlyDictionary<string, byte[]>? cuts)
    {
        IStreamingInstrument? twin = FuseInstruments.Create(
            session!.Spec, session.ProjectRoot, parsed, parsed.Blocks.Single(b => b.Name == block), notes, Rate, chokeInputs: cuts);
        Assert.NotNull(twin);
        return twin;
    }

    private async Task<byte[]> NotesOf(string song, string clip)
    {
        (byte[]? notes, _, string message) = await session!.BuildBlockDataAsync(songPath, song, clip, "notes");
        Assert.True(notes is not null, message);
        return notes!;
    }

    private static short[][] Play(IStreamingInstrument twin, int buffer)
    {
        long frames = twin.LengthFrames;
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++)
            {
                y[0][at + f] = (short)chunk[2 * f];
                y[1][at + f] = (short)chunk[(2 * f) + 1];
            }
        }

        return y;
    }

    private static int Differing(short[][] a, short[][] b)
    {
        int n = Math.Min(a[0].Length, b[0].Length), count = Math.Abs(a[0].Length - b[0].Length);
        for (int i = 0; i < n; i++)
        {
            if (a[0][i] != b[0][i] || a[1][i] != b[1][i]) count++;
        }

        return count;
    }

    private static void AssertSame(short[][] take, short[][] twin)
    {
        Assert.Equal(take[0].Length, twin[0].Length);
        short[] right = take.Length > 1 ? take[1] : take[0];
        Assert.Equal(0, Differing([take[0], right], twin));
        Assert.Contains(twin[0], s => s != 0);
    }

    private async Task<short[][]> TakeOf(string song, string block)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(songPath, song, block);
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        Assert.Equal(Rate, reader.WaveFormat.SampleRate);
        int channels = reader.WaveFormat.Channels;
        byte[] bytes = new byte[reader.Length];
        int frames = reader.Read(bytes, 0, bytes.Length) / (2 * channels);
        short[][] result = [.. Enumerable.Range(0, channels).Select(_ => new short[frames])];
        for (int f = 0; f < frames; f++)
        {
            for (int c = 0; c < channels; c++) result[c][f] = BitConverter.ToInt16(bytes, ((f * channels) + c) * 2);
        }

        return result;
    }

    private static string RepoRoot() => global::Ample.Testing.RepoRoot.Folder;
}
