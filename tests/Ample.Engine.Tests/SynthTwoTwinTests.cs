using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of the synth 2.0 (plan instrument-depth ID15): at the song's rate it gives the samples of the take, in any buffer size, after a jump into the middle of
/// a note and after a restart, with oscillators at quality high, unison, FM operators at quality high, two filters, the shaper and the matrix.
/// </summary>
public sealed class SynthTwoTwinTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;   // 4 beats at 120

    private const string Patch =
        "  osc 1 { wave saw  quality high  filter 1  unison { voices 3  detune 12  spread 60 } }\n  osc 2 { wave square  octave -1  level -8 dB  filter 2 }\n"
        + "  op 1 { output 30 %  quality high }\n  op 2 { ratio 2 }\n  link 1 { from 2  to 1 }\n  filters { routing split }\n"
        + "  filter 1 { type lowpass  model ladder  cutoff 900 Hz  env-amount 40 % }\n  filter 2 { type highpass  cutoff 200 Hz }\n"
        + "  shaper { type soft  drive 6 dB  mix 50 % }\n  env 1 { attack 5 ms  decay 200 ms  sustain 20 % }\n  lfo 1 { rate 4 Hz }\n"
        + "  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n  mod 2 { from env1  to shaper.drive  amount 30 % }\n";

    private static readonly byte[] Notes = Encoding.UTF8.GetBytes(
        "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1.5,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":1,\"beats\":2,\"pitch\":64,\"velocity\":80},"
        + "{\"bar\":1,\"beat\":3,\"beats\":3,\"pitch\":67,\"velocity\":120},{\"bar\":2,\"beat\":2.5,\"beats\":0.5,\"pitch\":55,\"velocity\":60}]}");

    private static string Song(string body) =>
        "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\n"
        + "synth lead {\n  from m.notes -> notes\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static BlockNode Block(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(Song(body), EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "lead");
    }

    private static async Task<StereoBuffer> Take(BlockNode block)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = Notes }, 9,
            Path.GetTempPath())
        {
            BeatsPerBar = 4,
            AmpleVersion = 2,
        };
        return StereoWav.Decode((await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data).Buffer;
    }

    private static IStreamingInstrument Twin(BlockNode block) =>
        StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, AmpleVersion: 2), 2, 9, Path.GetTempPath())
        ?? throw new InvalidOperationException("no twin");

    private static (short[] Left, short[] Right) Play(IStreamingInstrument twin, long frames, Func<int> size)
    {
        short[] l = new short[frames], r = new short[frames];
        int[] buffer = new int[2 * 4096];
        for (long done = 0; done < frames;)
        {
            int n = (int)Math.Min(frames - done, size());
            twin.Render(buffer, n, 2);
            for (int i = 0; i < n; i++)
            {
                l[done + i] = (short)buffer[2 * i];
                r[done + i] = (short)buffer[(2 * i) + 1];
            }

            done += n;
        }

        return (l, r);
    }

    // takes float keeps the take of a synth 2.0 in float, which a twin of 16-bit steps cannot give: the take plays (a plain ample 2 song keeps its twin)
    [Fact]
    public void With_takes_float_a_synth_2_0_has_no_twin_and_its_float_take_plays()
    {
        BlockNode block = Block(Patch);
        Assert.Null(StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, AmpleVersion: 2, FloatTakes: true), 2, 9,
            Path.GetTempPath()));
    }

    [Theory]
    [InlineData(128)]
    [InlineData(4096)]
    [InlineData(0)]   // 0: sizes from a seeded generator
    public async Task The_twin_gives_the_samples_of_the_take(int size)
    {
        BlockNode block = Block(Patch);
        StereoBuffer take = await Take(block);
        IStreamingInstrument twin = Twin(block);
        Assert.Equal(take.Left.Length, twin.LengthFrames);
        System.Random sizes = new(4);
        (short[] l, short[] r) = Play(twin, take.Left.Length, () => size > 0 ? size : sizes.Next(1, 4096));
        Assert.Equal(take.Left, l);
        Assert.Equal(take.Right, r);
        Assert.Contains(l, s => Math.Abs(s) > 1000);
    }

    [Fact]
    public async Task A_jump_into_a_note_and_a_restart_give_the_take_from_there()
    {
        BlockNode block = Block(Patch);
        StereoBuffer take = await Take(block);
        ISeekableInstrument twin = (ISeekableInstrument)Twin(block);
        long middle = (Bar / 2) + 333;   // inside the second and third note
        Assert.True(twin.SkipTo(middle));
        (short[] l, short[] r) = Play(twin, take.Left.Length - middle, () => 500);
        Assert.Equal(take.Left[(int)middle..], l);
        Assert.Equal(take.Right[(int)middle..], r);
        twin.Restart();
        Assert.Equal(take.Left, Play(twin, take.Left.Length, () => 777).Left);
    }

    // the voices of the chains are made ahead (ChainPreparer), so the audio thread makes no garbage when a chain starts, and the samples stay the take's
    [Fact]
    public async Task A_chain_that_starts_while_playing_allocates_nothing_on_the_audio_thread()
    {
        BlockNode block = Block(Patch);
        StereoBuffer take = await Take(block);
        Ample.Audio.Voice.SynthEngine.TakeStream twin = (Ample.Audio.Voice.SynthEngine.TakeStream)Twin(block);
        int[] buffer = new int[2 * 256];
        short[] left = new short[take.Left.Length];
        long used = 0;
        List<string> where = [];
        Play(twin, take.Left.Length, () => 256);   // a first pass warms up the JIT and the array pool of this thread
        twin.Restart();
        long lateBefore = twin.LateVoices;
        for (int done = 0; done < take.Left.Length; done += 256)
        {
            int n = Math.Min(256, take.Left.Length - done);
            twin.PrepareAhead();   // what the thread of the preparer does between two buffers
            // the twin is also registered with the real preparer thread: a voice that thread is making right now is not "late" in the sense of this test, so wait for it
            SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000);
            long before = GC.GetAllocatedBytesForCurrentThread();
            twin.Render(buffer, n, 2);
            long one = GC.GetAllocatedBytesForCurrentThread() - before;
            used += one;
            if (one > 0) where.Add($"{done}:{one}");
            for (int i = 0; i < n; i++) left[done + i] = (short)buffer[2 * i];
        }

        Assert.True(used == 0, string.Join(' ', where));
        Assert.Equal(0, twin.LateVoices - lateBefore);
        Assert.Equal(take.Left, left);
    }

    // a live note from the keyboard: it sounds beside the take, its key lets it go through the release, a later note takes a free place
    [Fact]
    public void A_live_note_sounds_until_its_release_ends_and_the_wheel_bends_it()
    {
        BlockNode block = Block("  osc 1 { wave saw }\n  amp { attack 2 ms  release 50 ms }\n");
        IStreamingInstrument Silent() => StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], null, new StreamTiming(1, Bar, Rate, Rate, AmpleVersion: 2), 2, 9, Path.GetTempPath())
            ?? throw new InvalidOperationException("no twin");
        IStreamingInstrument twin = Silent();
        Assert.Equal(new short[2000], Play(twin, 2000, () => 256).Left);
        Assert.True(twin.NoteOn(60, 100));
        short[] held = Play(twin, 4000, () => 256).Left;
        Assert.Contains(held, s => Math.Abs(s) > 1000);
        twin.NoteOff(60);
        short[] after = Play(twin, 4000, () => 256).Left;
        Assert.Contains(after[..400], s => Math.Abs(s) > 100);   // the release
        Assert.Equal(new short[1000], after[3000..]);   // 4 x 50 ms of release later: the voice is gone

        IStreamingInstrument plain = Silent(), bent = Silent();
        plain.NoteOn(60, 100);
        bent.NoteOn(60, 100);
        bent.Bend(2);
        Assert.NotEqual(Play(plain, 2000, () => 256).Left, Play(bent, 2000, () => 256).Left);
    }

    [Fact]
    public void A_synth_2_with_the_follow_source_plays_its_take()
    {
        BlockNode block = Block("  osc 1 { wave saw }\n  mod 1 { from follow  to amp.level  amount 50 % }\n");
        Assert.Null(StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, AmpleVersion: 2), 2, 9, Path.GetTempPath()));
    }
}
