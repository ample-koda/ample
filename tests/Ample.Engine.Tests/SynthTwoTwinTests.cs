using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// The live twin of the synth 2.0 (plan instrument-depth ID15): at the song's rate it gives the samples of the take, in any buffer size, after a jump into the middle of
/// a note and after a restart, with oscillators at quality high, unison, FM operators at quality high, two filters, the shaper and the matrix.
/// </summary>
public sealed class SynthTwoTwinTests
{
    private const int Rate = 16000;
    private const int Bar = 2 * Rate;   // 4 beats at 120

    internal const string Patch =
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

    internal static BlockNode Block(string body)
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
        StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, 4, 2, false, false), 2, 9, Path.GetTempPath())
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

    // takes float (ample 2): the build writes the take of a synth 2.0 as floats, and its twin gives those floats, bit for bit, in any buffer size
    internal static async Task<(float[] Left, float[] Right)> FloatTakeOf(BlockNode block)
    {
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, new Dictionary<string, byte[]> { ["notes"] = Notes }, 9,
            Path.GetTempPath())
        {
            BeatsPerBar = 4,
            AmpleVersion = 2,
            FloatTakes = true,
        };
        byte[] wav = (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
        Assert.True(FloatTake.Is(wav));
        (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
        return (left, right);
    }

    private static IFloatInstrument FloatTwin(BlockNode block) =>
        StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, 4, 2, true, false), 2, 9,
            Path.GetTempPath()) as IFloatInstrument ?? throw new InvalidOperationException("no float twin");

    private static (float[] Left, float[] Right) PlayFloat(IFloatInstrument twin, long frames, Func<int> size)
    {
        float[] l = new float[frames], r = new float[frames];
        float[] buffer = new float[2 * 8192];
        for (long done = 0; done < frames;)
        {
            int n = (int)Math.Min(frames - done, size());
            twin.RenderFloat(buffer, n, 2);
            for (int i = 0; i < n; i++)
            {
                l[done + i] = buffer[2 * i];
                r[done + i] = buffer[(2 * i) + 1];
            }

            done += n;
        }

        return (l, r);
    }

    // the bits of the floats: an equal sample is the same float, -0 and 0 told apart
    private static int[] Bits(float[] samples) => [.. samples.Select(BitConverter.SingleToInt32Bits)];

    [Theory]
    [InlineData(128)]
    [InlineData(4096)]
    [InlineData(0)]   // 0: sizes from a seeded generator
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_the_twin_gives_the_floats_of_the_take(int size)
    {
        BlockNode block = Block(Patch);
        (float[] left, float[] right) = await FloatTakeOf(block);
        IFloatInstrument twin = FloatTwin(block);
        Assert.True(twin.GivesFloat);
        Assert.Equal(left.Length, twin.LengthFrames);
        System.Random sizes = new(5);
        (float[] l, float[] r) = PlayFloat(twin, left.Length, () => size > 0 ? size : sizes.Next(1, 4096));
        Assert.Equal(Bits(left), Bits(l));
        Assert.Equal(Bits(right), Bits(r));
        Assert.Contains(l, s => Math.Abs(s) > 0.03f);
    }

    // what a new note does to the notes before it (FN-07): the voices are planned with the whole list of notes, in the take and live
    [Theory, Trait("Tracker", "FN-07")]
    [InlineData("  voice { new-note cut }\n")]
    [InlineData("  voice { new-note off  duplicate note  duplicate-action cut }\n")]
    [InlineData("  voice { new-note fade  fade-out 150 ms }\n")]
    [Trait("Speed", "Slow")]
    public async Task The_rules_of_a_new_note_are_the_same_live(string voice)
    {
        BlockNode block = Block(Patch + voice);
        (float[] left, float[] right) = await FloatTakeOf(block);
        Assert.NotEqual(Bits((await FloatTakeOf(Block(Patch))).Left), Bits(left));
        (float[] l, float[] r) = PlayFloat(FloatTwin(block), left.Length, () => 700);
        Assert.Equal(Bits(left), Bits(l));
        Assert.Equal(Bits(right), Bits(r));
        IFloatInstrument late = FloatTwin(block);
        Assert.True(((ISeekableInstrument)late).SkipTo(Bar + 321));   // inside the note that the last one meets
        Assert.Equal(Bits(left[(Bar + 321)..]), Bits(PlayFloat(late, left.Length - Bar - 321, () => 512).Left));
    }

    // a 16-bit reader of the float take reads it rounded (FloatTake.Round, halves away from zero), not the 16-bit take of ample 1
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_the_16_bit_samples_of_the_twin_are_the_float_take_rounded()
    {
        BlockNode block = Block(Patch);
        (float[] left, float[] right) = await FloatTakeOf(block);
        (short[] l, short[] r) = Play(FloatTwin(block), left.Length, () => 333);
        Assert.Equal(left.Select(FloatTake.Round), l);
        Assert.Equal(right.Select(FloatTake.Round), r);
    }

    // a range from an odd frame inside a note gives the frames of the full render from there; a restart gives the whole take again
    [Theory]
    [InlineData(1)]
    [InlineData(12347)]
    [InlineData(Bar + 4999)]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_a_range_from_an_odd_frame_gives_the_full_render_from_there(int from)
    {
        BlockNode block = Block(Patch);
        (float[] left, float[] right) = await FloatTakeOf(block);
        IFloatInstrument twin = FloatTwin(block);
        Assert.True(((ISeekableInstrument)twin).SkipTo(from));
        (float[] l, float[] r) = PlayFloat(twin, left.Length - from, () => 777);
        Assert.Equal(Bits(left[from..]), Bits(l));
        Assert.Equal(Bits(right[from..]), Bits(r));
        twin.Restart();
        Assert.Equal(Bits(left), Bits(PlayFloat(twin, left.Length, () => 1001).Left));
    }

    // a block with channels mono: Build folds the float take to the mean of its two sides as a float; the fold of the twin is the same, and its 16-bit samples
    // are that mean rounded (not the mean of two 16-bit steps)
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_a_mono_fold_is_the_float_mean_of_the_build()
    {
        BlockNode block = Block(Patch);
        (float[] left, float[] right) = await FloatTakeOf(block);
        float[] mean = [.. left.Select((x, i) => (float)((x + (double)right[i]) / 2))];
        IFloatInstrument folded = (IFloatInstrument)ChannelFold.Wrap(FloatTwin(block), "mono");
        Assert.True(folded.GivesFloat);
        (float[] l, float[] r) = PlayFloat(folded, left.Length, () => 500);
        Assert.Equal(Bits(mean), Bits(l));
        Assert.Equal(Bits(mean), Bits(r));
        IStreamingInstrument foldedShort = ChannelFold.Wrap(FloatTwin(block), "mono");
        Assert.Equal(mean.Select(FloatTake.Round), Play(foldedShort, left.Length, () => 1500).Left);
    }

    // the floats of the twin are made on the audio thread with no garbage, as its 16-bit samples
    // the floats of the twin allocate nothing on the audio thread. A full run failed with 2,608 to 8,176 bytes in one buffer, no late voice and a gen2
    // collection in the loop, and every byte was in the decimation loop of the FM operators, which allocates nothing: a background gen2 moved the
    // counter (plan D step 10, piece 3b), so the passes are counted by AudioThreadBytes
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_the_floats_allocate_nothing_on_the_audio_thread()
    {
        BlockNode block = Block(Patch);
        (float[] left, _) = await FloatTakeOf(block);
        Assert.Null(AudioThreadBytes.Measure(() => FloatPass(block, left, trim: false, 256)));
    }

    // the host may ask for any number of frames at once: the twin cuts a buffer into pieces of at most SynthEngine.MaxPiece, the most a voice is made
    // for (ChainVoice's capacity, so its owned and rented buffers), so a buffer of four pieces and three frames allocates nothing either and plays
    // the same bits (plan D step 10, piece 3b: the bound of the buffers is MaxPiece, whatever the host's block)
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_a_buffer_larger_than_a_voice_is_made_for_allocates_nothing_on_the_audio_thread()
    {
        BlockNode block = Block(Patch);
        (float[] left, _) = await FloatTakeOf(block);
        Assert.Null(AudioThreadBytes.Measure(() => FloatPass(block, left, trim: false, (4 * Ample.Audio.Voice.SynthEngine.MaxPiece) + 3)));
    }

    internal static Func<AudioThreadBytes.Pass> FloatPass(BlockNode block, float[] left, bool trim, int size)
    {
        Ample.Audio.Voice.SynthEngine.TakeStream twin = (Ample.Audio.Voice.SynthEngine.TakeStream)FloatTwin(block);
        float[] buffer = new float[2 * size];
        float[] got = new float[left.Length];
        PlayFloat(twin, left.Length, () => size);   // warms up the JIT
        twin.Restart();
        List<(long Frame, long Bytes)> counted = new(left.Length / size);
        return () =>
        {
            long lateBefore = twin.LateVoices;
            for (int done = 0; done < left.Length; done += size)
            {
                int n = Math.Min(size, left.Length - done);
                twin.PrepareAhead();
                Assert.True(SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000));
                if (trim) SharedPoolTrim.EmptyAll();
                long before = GC.GetAllocatedBytesForCurrentThread();
                twin.RenderFloat(buffer, n, 2);
                long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
                if (bytes != 0) counted.Add((done, bytes));
                for (int i = 0; i < n; i++) got[done + i] = buffer[2 * i];
            }

            Assert.Equal(Bits(left), Bits(got));
            return new AudioThreadBytes.Pass(counted, $" late voices {twin.LateVoices - lateBefore}");
        };
    }

    // a voice made ahead while the twin goes back to the start is the old place's: it must not take the slot of the voice made for the new place (plan D step 10,
    // piece 3): before, the late preparer wrote its voice over the new one and then emptied the slot, so the chain was ready with no voice, and the audio thread
    // made it late (the allocation the test above saw once in CI, 5904 bytes); the voices of other threads may be made while one is held
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_voice_made_ahead_before_a_restart_does_not_take_the_place_of_the_one_made_after_it()
    {
        BlockNode block = Block(Patch);
        (float[] left, _) = await FloatTakeOf(block);
        Ample.Audio.Voice.SynthEngine.TakeStream twin = (Ample.Audio.Voice.SynthEngine.TakeStream)FloatTwin(block);
        using ManualResetEventSlim held = new(false), go = new(false), handed = new(false);
        int heldChain = -1, heldThread = -1;
        twin.MadeAhead = (c, done) =>
        {
            if (!done && Interlocked.CompareExchange(ref heldChain, c, -1) == -1)
            {
                Volatile.Write(ref heldThread, Environment.CurrentManagedThreadId);
                held.Set();
                go.Wait(TimeSpan.FromMinutes(1));
            }
            else if (done && c == Volatile.Read(ref heldChain) && Environment.CurrentManagedThreadId == Volatile.Read(ref heldThread))
            {
                handed.Set();
            }
        };
        Thread ahead = new(twin.PrepareAhead) { IsBackground = true };
        ahead.Start();
        Assert.True(held.Wait(TimeSpan.FromMinutes(1)), "no voice was made ahead");
        twin.Restart();
        twin.PrepareAhead();
        Assert.True(SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000));
        go.Set();
        Assert.True(handed.Wait(TimeSpan.FromMinutes(1)), "the held voice was not handed over");
        Assert.True(ahead.Join(TimeSpan.FromMinutes(1)));
        twin.MadeAhead = null;

        long lateBefore = twin.LateVoices;
        float[] buffer = new float[2 * 256];
        float[] got = new float[left.Length];
        for (int done = 0; done < left.Length; done += 256)
        {
            int n = Math.Min(256, left.Length - done);
            twin.PrepareAhead();
            Assert.True(SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000));
            twin.RenderFloat(buffer, n, 2);
            for (int i = 0; i < n; i++) got[done + i] = buffer[2 * i];
        }

        Assert.Equal(0, twin.LateVoices - lateBefore);
        Assert.Equal(Bits(left), Bits(got));
    }

    // a plain ample 2 song (no takes float) keeps the 16-bit twin, and a twin of floats does not take over from it (nor it from one)
    [Fact]
    public void Without_takes_float_the_twin_gives_no_floats_and_the_two_kinds_do_not_take_over()
    {
        BlockNode block = Block(Patch);
        IRetunableInstrument plain = (IRetunableInstrument)Twin(block);
        Assert.False(((IFloatInstrument)plain).GivesFloat);
        Assert.False(((IRetunableInstrument)FloatTwin(block)).TakeOver(plain));
        Assert.False(((IRetunableInstrument)Twin(block)).TakeOver((IStreamingInstrument)FloatTwin(block)));
        Assert.True(((IRetunableInstrument)FloatTwin(block)).TakeOver((IStreamingInstrument)FloatTwin(block)));
    }

    [Theory]
    [InlineData(128)]
    [InlineData(4096)]
    [InlineData(0)]   // 0: sizes from a seeded generator
    [Trait("Speed", "Slow")]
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
    [Trait("Speed", "Slow")]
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
    [Trait("Speed", "Slow")]
    public async Task A_chain_that_starts_while_playing_allocates_nothing_on_the_audio_thread()
    {
        BlockNode block = Block(Patch);
        StereoBuffer take = await Take(block);
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            Ample.Audio.Voice.SynthEngine.TakeStream twin = (Ample.Audio.Voice.SynthEngine.TakeStream)Twin(block);
            int[] buffer = new int[2 * 256];
            short[] left = new short[take.Left.Length];
            List<(long Frame, long Bytes)> counted = [];
            Play(twin, take.Left.Length, () => 256);   // a first pass warms up the JIT and the array pool of this thread
            twin.Restart();
            return () =>
            {
                long lateBefore = twin.LateVoices;
                for (int done = 0; done < take.Left.Length; done += 256)
                {
                    int n = Math.Min(256, take.Left.Length - done);
                    twin.PrepareAhead();   // what the thread of the preparer does between two buffers
                    // the twin is also registered with the real preparer thread: a voice that thread is making right now is not "late" here, so wait for it
                    SpinWait.SpinUntil(() => !twin.AheadIsBeingMade(), 10_000);
                    long before = GC.GetAllocatedBytesForCurrentThread();
                    twin.Render(buffer, n, 2);
                    long one = GC.GetAllocatedBytesForCurrentThread() - before;
                    if (one != 0) counted.Add((done, one));
                    for (int i = 0; i < n; i++) left[done + i] = (short)buffer[2 * i];
                }

                Assert.Equal(0, twin.LateVoices - lateBefore);
                Assert.Equal(take.Left, left);
                return new AudioThreadBytes.Pass(counted, "");
            };
        }));
    }

    // a live note from the keyboard: it sounds beside the take, its key lets it go through the release, a later note takes a free place
    [Fact]
    public void A_live_note_sounds_until_its_release_ends_and_the_wheel_bends_it()
    {
        BlockNode block = Block("  osc 1 { wave saw }\n  amp { attack 2 ms  release 50 ms }\n");
        IStreamingInstrument Silent() => StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], null, new StreamTiming(1, Bar, Rate, Rate, 4, 2, false, false), 2, 9, Path.GetTempPath())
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
    public void A_synth_2_with_the_follow_source_plays_its_take_without_the_key()
    {
        BlockNode block = Block(Follow);
        Assert.Null(StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, new StreamTiming(1, Bar, Rate, Rate, 4, 2, false, false), 2, 9, Path.GetTempPath()));
    }

    private const string Follow = "  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 600 Hz }\n  mod 1 { from follow  to amp.level  amount 60 % }\n"
        + "  mod 2 { from follow  to filter1.cutoff  amount 40 % }\n";

    // a key sound that swells and stops: a 16-bit take of a 110 Hz tone, louder bar by bar, with an odd length
    private static byte[] KeySound()
    {
        short[] key = new short[(2 * Bar) - 77];
        for (int i = 0; i < key.Length; i++) key[i] = (short)(Math.Sin(2 * Math.PI * 110 * i / Rate) * 20000 * (i % (Bar / 2)) / (Bar / 2));
        return Wav.Encode(key, Rate);
    }

    // given the key's sound (as Fuse hands it), the twin of a synth 2.0 that follows it gives the build's take with that key: 16-bit, and floats with takes float
    [Theory]
    [InlineData("src/Ample.Engine/Segments", "SegmentPlanner*.cs")]   // every part of the planner (its twin keys too: LocalKeys)
    [InlineData("src/Ample.Serendipity/Playback", "FuseInstruments.cs")]
    public void The_twins_of_Fuse_and_the_segment_planner_take_the_seed_the_build_renders_with(string folder, string files)
    {
        // guard of the unison seed fix (#2510): a twin or a twin key made here asks BuildEngine.RenderSeed (0 for a seed-free type, as Build), never the song seed
        string root = global::Ample.Testing.RepoRoot.Folder;
        string[] found = Directory.GetFiles(Path.Combine(root, folder), files);
        Assert.NotEmpty(found);
        Assert.Contains(found, f => File.ReadAllText(f).Contains("BuildEngine.RenderSeed(", StringComparison.Ordinal));
        Assert.All(found, f => Assert.DoesNotContain("SongSeed(", File.ReadAllText(f), StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public void A_key_given_to_a_synth_2_without_the_follow_source_changes_nothing(bool floats)
    {
        // the key is the neutral value of the new twin input for a patch that does not listen to it: the same samples as no key
        BlockNode block = Block(Patch);
        StreamTiming timing = new StreamTiming(1, Bar, Rate, Rate, 4, 2, floats, false);
        IStreamingInstrument plain = StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, timing, 2, 9, Path.GetTempPath())!;
        IStreamingInstrument keyed = StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes, timing, 2, 9, Path.GetTempPath(), key: KeySound())!;
        (short[] l, short[] r) = Play(plain, plain.LengthFrames, () => 1000);
        (short[] kl, short[] kr) = Play(keyed, keyed.LengthFrames, () => 1000);
        Assert.Contains(l, v => v != 0);
        Assert.Equal(l, kl);
        Assert.Equal(r, kr);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task With_takes_float_the_twin_is_the_take_at_48_kHz_in_3_4_from_bar_3()
    {
        // outside 44.1 kHz, 4/4 and bar 1: 48 kHz, three beats at 100, a range that starts at bar 3
        const int rate = 48000, bar = 3 * 60 * rate / 100;
        byte[] notes = Encoding.UTF8.GetBytes(
            "{\"notes\":[{\"bar\":3,\"beat\":0,\"beats\":1.5,\"pitch\":57,\"velocity\":100},{\"bar\":3,\"beat\":2,\"beats\":2,\"pitch\":64,\"velocity\":90},"
            + "{\"bar\":4,\"beat\":1.5,\"beats\":1,\"pitch\":69,\"velocity\":110}]}");
        BlockNode block = Block(Patch);
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], rate, bar, 3, 2, new HashSet<int> { 3, 4 }, new Dictionary<string, byte[]> { ["notes"] = notes },
            9, Path.GetTempPath())
        {
            BeatsPerBar = 3,
            AmpleVersion = 2,
            FloatTakes = true,
        };
        (float[] left, float[] right, _, _) = FloatTake.Decode((await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data);
        IFloatInstrument twin = StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], notes,
            new StreamTiming(3, bar, rate, rate, 3, 2, true, false), 2, 9, Path.GetTempPath()) as IFloatInstrument
            ?? throw new InvalidOperationException("no float twin");
        Assert.Equal(left.Length, twin.LengthFrames);
        (float[] l, float[] r) = PlayFloat(twin, left.Length, () => 997);
        Assert.Contains(left, v => Math.Abs(v) > 0.01);
        Assert.Equal(Bits(left), Bits(l));
        Assert.Equal(Bits(right), Bits(r));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_synth_2_with_the_follow_source_follows_the_key_it_is_given(bool floats)
    {
        BlockNode block = Block(Follow);
        byte[] key = KeySound();
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = Notes, ["key"] = key }, 9, Path.GetTempPath())
        {
            BeatsPerBar = 4,
            AmpleVersion = 2,
            FloatTakes = floats,
        };
        byte[] wav = (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
        (float[] left, float[] right, _, _) = FloatTake.Decode(wav);
        IStreamingInstrument twin = StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], Notes,
            new StreamTiming(1, Bar, Rate, Rate, 4, 2, floats, false), 2, 9, Path.GetTempPath(), key: key) ?? throw new InvalidOperationException("no twin");
        if (floats)
        {
            (float[] l, float[] r) = PlayFloat((IFloatInstrument)twin, left.Length, () => 700);
            Assert.Equal(Bits(left), Bits(l));
            Assert.Equal(Bits(right), Bits(r));
        }
        else
        {
            (short[] l, _) = Play(twin, left.Length, () => 700);
            Assert.Equal(left.Select(x => (short)Math.Round(x * 32768f)), l);
        }

        // the key is heard: without it (the follow curve flat) the take is another one
        RenderRequest flat = request with { Inputs = new Dictionary<string, byte[]> { ["notes"] = Notes, ["key"] = Wav.Encode(new short[(2 * Bar) - 77], Rate) } };
        (float[] still, _, _, _) = FloatTake.Decode((await new SynthRenderer().RenderAsync(flat, CancellationToken.None)).Single().Data);
        Assert.NotEqual(Bits(left), Bits(still));
    }

    // in a song the build renders a synth (a seed-free type) with seed 0: the twin made with BuildEngine.RenderSeed has the unison phases of the take, also in float
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    [Trait("Speed", "Slow")]
    public async Task In_a_built_song_the_twin_with_the_build_seed_is_the_take_with_unison(bool floats)
    {
        string song = "composition \"u\" { ample 2" + (floats ? "  takes float" : string.Empty) + "  tempo 120  master-seed 7 }\n\n"
            + "midi-clip melody at 1 for 2 {\n  notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120\n}\n\n"
            + "synth lead {\n  from melody.notes -> notes\n  osc 1 { wave saw  unison { voices 3  detune 15 } }\n}\n\nmaster final {\n  from lead.audio -> audio\n}\n";
        using EngineRig r = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Ample.Engine.Engine.BuildReport report = await r.Engine.BuildAsync(doc, new Ample.Engine.Engine.BuildOptions());
        byte[] Data(string name)
        {
            using Stream s = r.Bank.OpenData(r.Bank.GetTake(report.Blocks.Single(b => b.Block == name).TakeId!).Data[0].DataId);
            using MemoryStream ms = new();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        (float[] left, float[] right, _, _) = FloatTake.Decode(Data("lead"));
        BlockNode lead = doc.Blocks.Single(b => b.Name == "lead");
        (int rate, int spb) = Ample.Engine.Engine.BuildEngine.Clock(doc);
        ulong seed = Ample.Engine.Engine.BuildEngine.RenderSeed(doc, lead);
        Assert.Equal(0UL, seed);
        IStreamingInstrument twin = StreamingInstruments.Create(lead, EngineRig.Spec.Templates["synth"], Data("melody"),
            new StreamTiming(1, spb, rate, rate, 4, 2, floats, false),
            Ample.Engine.Engine.BuildEngine.EffectiveBars(lead, doc, Ample.Audio.Engine.BuildFiles.Of(r.ProjectRoot, null), EngineRig.Spec), seed,
            r.ProjectRoot) ?? throw new InvalidOperationException("no twin");
        if (floats)
        {
            (float[] l, float[] rr) = PlayFloat((IFloatInstrument)twin, left.Length, () => 1024);
            Assert.Equal(Bits(left), Bits(l));
            Assert.Equal(Bits(right), Bits(rr));
        }
        else
        {
            Assert.Equal(left.Select(x => (short)Math.Round(x * 32768f)), Play(twin, left.Length, () => 1024).Left);
        }
    }
}
