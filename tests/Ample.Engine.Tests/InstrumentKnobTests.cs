using System.Globalization;
using System.Reflection;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Audio.Voice;
using Ample.Language;
using Ample.Testing;

namespace Ample.Core.Tests;

/// <summary>
/// Instrument knobs while the song plays (plan/pulse-live P2): a twin of the new values takes over from the twin that plays (<see cref="IRetunableInstrument"/>).
/// The same values change no sample; the hit instruments and synth 2.0 keep the notes that sound and play the next ones with the new values; synth 1.x also
/// takes the gain and the cutoff into the notes that sound. What a twin of a value gives is Build's take (the twin tests prove that); here the take-over is checked
/// against an uninterrupted twin of the old and of the new text, and against numbers worked out by hand.
/// </summary>
public sealed class InstrumentKnobTests
{
    private const int Rate = 44100;
    private const int Bar = 88200;   // 4 beats at 120
    private const int Bars = 4;
    private const string Head = "composition \"k\" { ample 1  tempo 120  master-seed 7 }\n";

    // notes that overlap, some held long, over four bars
    private static readonly byte[] Notes = Encoding.UTF8.GetBytes("{\"notes\":[" + string.Join(",", Enumerable.Range(0, 24).Select(i => string.Create(
        CultureInfo.InvariantCulture,
        $"{{\"bar\":{1 + (i / 6)},\"beat\":{(i % 6) * 0.6m},\"beats\":{0.4m + (i % 5 * 0.7m)},\"pitch\":{45 + (i * 7 % 24)},\"velocity\":{70 + (i * 13 % 50)}}}"))) + "]}");

    // one held note over the first two bars and a short one later (the synth's sounding-note tests)
    private static readonly byte[] Held = Encoding.UTF8.GetBytes(
        "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":7,\"pitch\":48,\"velocity\":100},{\"bar\":3,\"beat\":1,\"beats\":1,\"pitch\":55,\"velocity\":90}]}");

    private static BlockNode Block(string type, string body)
    {
        AmpleDocument doc = EngineRig.Parse(Head + $"{type} inst at 1 for {Bars} {{\n{body}}}\n");
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "inst");
    }

    private static IStreamingInstrument Twin(string type, string body, byte[]? notes) =>
        StreamingInstruments.Create(Block(type, body), EngineRig.Spec.Templates[type], notes, new StreamTiming(1, Bar, Rate, Rate, 4, 1, false, false), Bars, 1, Path.GetTempPath())
        ?? throw new InvalidOperationException("no twin for " + type);

    private static byte[]? NotesOf(string type) => type == "drums" ? null : Notes;

    // the frames of a twin in buffers of changing sizes, stereo interleaved; at frame `at` the twin `then` takes over (null: none)
    private static int[] Play(IStreamingInstrument twin, long frames, long at = -1, IStreamingInstrument? then = null)
    {
        int[] sizes = [1, 480, 33, 4096, 7, 512, 1024];
        int[] all = new int[frames * 2];
        int[] buffer = new int[2 * 4096];
        IStreamingInstrument playing = twin;
        for (long done = 0, i = 0; done < frames; i++)
        {
            if (done == at && then is not null)
            {
                Assert.True(((IRetunableInstrument)then).TakeOver(playing));
                playing = then;
            }

            long until = at > done ? at : frames;
            int n = (int)Math.Min(sizes[i % sizes.Length], until - done);
            playing.Render(buffer, n, 2);
            Array.Copy(buffer, 0, all, done * 2, n * 2);
            done += n;
        }

        return all;
    }

    // the first frame two plays differ at in [from, to), or -1 (never a whole-array assert: a diff of two long arrays is huge). The end is counted in
    // frames: to * 2 of the open end (long.MaxValue) overflowed to -2 in round 1 and 2, so every open-ended comparison found nothing
    private static long FirstDifference(int[] a, int[] b, long from = 0, long to = long.MaxValue)
    {
        long end = Math.Min(Math.Min(a.Length, b.Length) / 2, to);
        for (long frame = from; frame < end; frame++)
        {
            if (a[frame * 2] != b[frame * 2] || a[(frame * 2) + 1] != b[(frame * 2) + 1]) return frame;
        }

        return -1;
    }

    [Fact]
    public void The_comparison_finds_a_difference_anywhere()
    {
        // the helper itself: an open end, a closed end, the last frame and the right channel
        int[] a = new int[2000], b = new int[2000];
        b[1999] = 1;
        Assert.Equal(999, FirstDifference(a, b));
        Assert.Equal(999, FirstDifference(a, b, 500));
        Assert.Equal(-1, FirstDifference(a, b, 0, 999));
        b[800] = 1;
        Assert.Equal(400, FirstDifference(a, b, 10, long.MaxValue));
    }

    private static double Rms(int[] play, long from, long to)
    {
        double sum = 0;
        for (long i = from * 2; i < to * 2; i++) sum += (double)play[i] * play[i];
        return Math.Sqrt(sum / Math.Max(1, (to - from) * 2));
    }

    [Theory]
    [InlineData("synth", "  cutoff 900 Hz\n")]
    [InlineData("synth", "  cutoff 20000 Hz\n  wave square\n")]
    [InlineData("bass", "")]
    [InlineData("piano", "")]
    [InlineData("drums", "  kit ample-legacy-v0.1.32\n  pattern beat-A\n")]
    public void Taking_over_with_the_same_values_changes_no_sample(string type, string body)
    {
        // the take-over moves the sounding notes to the new twin; with the same values that is the twin that never stopped
        const long frames = (long)Bars * Bar;
        int[] plain = Play(Twin(type, body, NotesOf(type)), frames);
        Assert.Contains(plain, v => v != 0);
        foreach (long at in new long[] { 30011, 100003, 250000 })
        {
            int[] turned = Play(Twin(type, body, NotesOf(type)), frames, at, Twin(type, body, NotesOf(type)));
            Assert.Equal(-1, FirstDifference(plain, turned));
        }
    }

    [Theory]
    [InlineData("bass")]
    [InlineData("piano")]
    [InlineData("synth")]
    public void The_default_written_takes_over_as_leaving_it_out(string type)
    {
        // the template's gain written out is the block without a gain line (one reading of the value in the build and here)
        string written = type == "synth" ? "  gain -6 dB\n" : "  gain 0 dB\n";
        const long frames = (long)Bars * Bar;
        int[] plain = Play(Twin(type, string.Empty, Notes), frames);
        int[] turned = Play(Twin(type, string.Empty, Notes), frames, 100003, Twin(type, written, Notes));
        Assert.Equal(-1, FirstDifference(plain, turned));
    }

    [Fact]
    public void A_new_bass_gain_reaches_the_next_notes_and_the_sounding_ones_keep_theirs()
    {
        // 0 dB to -6 dB at a frame inside notes: the notes that sound keep 0 dB, the next ones play at -6 dB; once the old notes are gone it is the take of the new text
        const long frames = (long)Bars * Bar;
        const long at = 100003;
        IStreamingInstrument old = Twin("bass", "  gain 0 dB\n", Notes);
        IStreamingInstrument fresh = Twin("bass", "  gain -6 dB\n", Notes);
        long longest = Math.Max(((ISeekableInstrument)old).LongestHitFrames, ((ISeekableInstrument)fresh).LongestHitFrames);
        Assert.InRange(at + longest, at, frames - 20000);
        int[] turned = Play(old, frames, at, fresh);
        int[] before = Play(Twin("bass", "  gain 0 dB\n", Notes), frames);
        int[] after = Play(Twin("bass", "  gain -6 dB\n", Notes), frames);

        Assert.Equal(-1, FirstDifference(before, turned, 0, at));   // before the turn: the old values
        Assert.Equal(-1, FirstDifference(after, turned, at + longest));   // every old note gone: the take of the new values

        // the hand-worked number: -6 dB is a factor of 10^(-6/20) = 0.5012 on the notes that start after the turn
        double ratio = Rms(turned, at + longest, frames) / Rms(before, at + longest, frames);
        Assert.InRange(ratio, 0.5012 - 0.01, 0.5012 + 0.01);

        // the notes that sound at the turn keep 0 dB: up to the next note's start the sum is the old one (a rounding of one step per note at most)
        long nextStart = NextHitStart(Twin("bass", "  gain -6 dB\n", Notes), at);
        long worst = 0;
        for (long f = at; f < nextStart; f++) worst = Math.Max(worst, Math.Abs(turned[f * 2] - before[f * 2]));
        Assert.InRange(worst, 0, 6);
        Assert.True(Rms(before, at, nextStart) > 100, "notes sound at the turn");
    }

    // the first frame a hit of a twin of hits starts at, after a frame
    private static long NextHitStart(IStreamingInstrument twin, long frame)
    {
        ToneHit[][] hits = (ToneHit[][])twin.GetType().GetField("hits", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(twin)!;
        return hits.SelectMany(c => c).Select(h => h.Start).Where(start => start > frame).Min();
    }

    [Fact]
    public void A_new_synth_gain_reaches_the_sounding_note_after_the_glide()
    {
        // synth 1.x without its low pass: -6 dB to -18 dB in the middle of a held note; after 256 frames the voice gives exactly what the new text gives
        const long frames = 2L * Bar;
        const long at = 60001;
        int[] turned = Play(Twin("synth", "  cutoff 20000 Hz\n  gain -6 dB\n", Held), frames, at, Twin("synth", "  cutoff 20000 Hz\n  gain -18 dB\n", Held));
        int[] before = Play(Twin("synth", "  cutoff 20000 Hz\n  gain -6 dB\n", Held), frames);
        int[] after = Play(Twin("synth", "  cutoff 20000 Hz\n  gain -18 dB\n", Held), frames);
        Assert.Equal(-1, FirstDifference(before, turned, 0, at));
        Assert.Equal(-1, FirstDifference(after, turned, at + StreamingInstruments.KnobGlide, Bar * 2));

        // the hand-worked number: 12 dB less is a factor of 10^(-12/20) = 0.2512 on the same note
        double ratio = Rms(turned, at + 1000, at + 20000) / Rms(before, at + 1000, at + 20000);
        Assert.InRange(ratio, 0.2512 - 0.005, 0.2512 + 0.005);

        // the glide: no step larger than the note's own steps
        long biggest = 0, jump = 0;
        for (long f = at - 2000; f < at; f++) biggest = Math.Max(biggest, Math.Abs(before[(f + 1) * 2] - before[f * 2]));
        for (long f = at - 1; f < at + StreamingInstruments.KnobGlide; f++) jump = Math.Max(jump, Math.Abs(turned[(f + 1) * 2] - turned[f * 2]));
        Assert.True(jump <= biggest, $"a step of {jump} in the glide, the note's own steps are up to {biggest}");
    }

    [Fact]
    public void A_new_synth_cutoff_keeps_the_low_pass_state_and_reaches_the_sounding_note()
    {
        // 6000 Hz to 400 Hz in a held saw note: the low pass goes on from its state (no jump at the turn) and comes to the low pass of the new text
        const long frames = 2L * Bar;
        const long at = 60001;
        int[] turned = Play(Twin("synth", "  cutoff 6000 Hz\n", Held), frames, at, Twin("synth", "  cutoff 400 Hz\n", Held));
        int[] before = Play(Twin("synth", "  cutoff 6000 Hz\n", Held), frames);
        int[] after = Play(Twin("synth", "  cutoff 400 Hz\n", Held), frames);
        Assert.Equal(-1, FirstDifference(before, turned, 0, at));
        // the low pass goes on from its state, its coefficient a 256th of the way to the new one: the first frame is close to the old sound
        Assert.InRange(Math.Abs(turned[at * 2] - before[at * 2]), 0, 50);

        // a one-pole low pass forgets its state: 4000 frames after the glide the sounding note is the one of the new text, give or take the rounding of the state
        long worst = 0;
        for (long f = at + 4000; f < at + 20000; f++) worst = Math.Max(worst, Math.Abs(turned[f * 2] - after[f * 2]));
        Assert.InRange(worst, 0, 40);
        // the two texts differ in the window, so the match above means something (most of a saw at 131 Hz is under 400 Hz: the level drops a little only)
        long apart = 0;
        for (long f = at + 4000; f < at + 20000; f++) apart = Math.Max(apart, Math.Abs(before[f * 2] - after[f * 2]));
        Assert.True(apart > 100, $"6000 Hz and 400 Hz differ by {apart} at most");
        Assert.True(Rms(after, at, at + 20000) < Rms(before, at, at + 20000), "400 Hz is darker than 6000 Hz");
    }

    [Theory]
    [InlineData("  osc 1 { wave {0} }\n  env 1 { attack 5 ms  decay 200 ms  sustain 20 % }\n", "saw", "square")]
    [InlineData("  osc 1 { wave saw  filter 1 }\n  filter 1 { type lowpass  cutoff {0} }\n  env 1 { attack 5 ms  decay 200 ms  sustain 20 % }\n", "900 Hz", "3000 Hz")]
    public void A_synth_2_0_keeps_its_sounding_chains_and_plays_the_next_ones_with_the_new_values(string patch, string was, string now)
    {
        const int rate = 16000, bar = 2 * rate;
        byte[] notes = Encoding.UTF8.GetBytes(
            "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1.5,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":1,\"beats\":2,\"pitch\":64,\"velocity\":80},"
            + "{\"bar\":1,\"beat\":3,\"beats\":1,\"pitch\":67,\"velocity\":120},{\"bar\":2,\"beat\":2.5,\"beats\":0.5,\"pitch\":55,\"velocity\":60}]}");
        IStreamingInstrument Two(string value)
        {
            using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
            string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\nsynth lead {\n  from m.notes -> notes\n"
                + patch.Replace("{0}", value, StringComparison.Ordinal) + "}\n";
            BlockNode block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
            return StreamingInstruments.Create(block, EngineRig.Spec.Templates["synth"], notes, new StreamTiming(1, bar, rate, rate, 4, 2, false, false), 2, 9, Path.GetTempPath())
                ?? throw new InvalidOperationException("no twin");
        }

        const long frames = 2L * bar;
        const long at = 26000;   // the third note sounds, the first two are in their release
        IStreamingInstrument old = Two(was), fresh = Two(now);
        long lastEnd = Math.Max(LastEndBefore(old, at), LastEndBefore(fresh, at));
        const long next = bar + (bar * 5 / 8);   // the fourth note
        Assert.InRange(lastEnd, at, next - 1);   // the old chains are gone before the next note starts
        int[] turned = Play(old, frames, at, fresh);
        int[] before = Play(Two(was), frames);
        int[] after = Play(Two(now), frames);
        Assert.True(Rms(before, at, next) > 50, "the chains sound at the turn");
        Assert.True(Rms(after, next, next + 4000) > 50, "the next note sounds");
        Assert.Equal(-1, FirstDifference(before, turned, 0, next));   // the sounding chains keep the saw up to the next note
        Assert.Equal(-1, FirstDifference(after, turned, next));   // the next note plays the square, as the take of the new text
        Assert.NotEqual(-1, FirstDifference(before, after, next));   // the two texts differ in the next note (else the line above proves nothing)
        Assert.Equal(-1, FirstDifference(Play(Two(was), frames), Play(Two(was), frames, at, Two(was))));   // the same values: no change
    }

    // the last frame a chain of a synth 2.0 twin that starts before a frame sounds to
    private static long LastEndBefore(IStreamingInstrument twin, long frame)
    {
        SynthEngine.Take take = (SynthEngine.Take)twin.GetType().GetField("take", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(twin)!;
        return take.Chains.Where(c => c.From < frame).Select(c => c.To).DefaultIfEmpty(frame).Max();
    }

    [Theory]
    [InlineData("synth", "  cutoff 900 Hz\n", "  cutoff 300 Hz\n  gain -12 dB\n")]
    [InlineData("bass", "", "  gain -6 dB\n")]
    [InlineData("drums", "  kit ample-legacy-v0.1.32\n  pattern beat-A\n", "  kit ample-legacy-v0.1.32\n  pattern beat-A\n  humanize 10\n")]
    public void A_take_over_allocates_nothing(string type, string body, string changed)
    {
        int[] buffer = new int[2 * 480];
        IStreamingInstrument Sounding()
        {
            IStreamingInstrument old = Twin(type, body, NotesOf(type));
            for (int i = 0; i < 200; i++) old.Render(buffer, 480, 2);   // notes sound
            return old;
        }

        // the first run of each path (the JIT) is not counted
        IStreamingInstrument warm = Twin(type, changed, NotesOf(type));
        Assert.True(((IRetunableInstrument)warm).TakeOver(Sounding()));
        for (int i = 0; i < 20; i++) warm.Render(buffer, 480, 2);
        Assert.Null(AudioThreadBytes.Measure(() =>
        {
            // a fresh pair per pass: a twin takes over a sounding one once; the take-over is counted first, then the 20 buffers
            IStreamingInstrument old = Sounding();
            IStreamingInstrument fresh = Twin(type, changed, NotesOf(type));
            IRetunableInstrument twin = (IRetunableInstrument)fresh;
            return () =>
            {
                List<(long Frame, long Bytes)> counted = [];
                long was = GC.GetAllocatedBytesForCurrentThread();
                Assert.True(twin.TakeOver(old));
                long bytes = GC.GetAllocatedBytesForCurrentThread() - was;
                if (bytes != 0) counted.Add((-1, bytes));
                for (int i = 0; i < 20; i++)
                {
                    was = GC.GetAllocatedBytesForCurrentThread();
                    fresh.Render(buffer, 480, 2);
                    bytes = GC.GetAllocatedBytesForCurrentThread() - was;
                    if (bytes != 0) counted.Add((i, bytes));
                }

                return new AudioThreadBytes.Pass(counted, string.Empty);
            };
        }));
    }

    // a key that went down after the last buffer waits in the twin; the twin that takes over plays it
    [Theory]
    [InlineData("mda-piano")]
    [InlineData("modal")]
    public void A_key_that_waits_in_the_twin_of_before_is_not_lost(string type)
    {
        byte[] none = Encoding.UTF8.GetBytes("{\"notes\":[]}");
        IStreamingInstrument old = Twin(type, string.Empty, none), fresh = Twin(type, "  gain -3\n", none);
        int[] buffer = new int[2 * 4096];
        old.Render(buffer, 4096, 2);
        Assert.All(buffer, s => Assert.Equal(0, s));
        Assert.True(old.NoteOn(60, 110));
        Assert.True(((IRetunableInstrument)fresh).TakeOver(old));
        fresh.Render(buffer, 4096, 2);
        Assert.Contains(buffer, s => Math.Abs(s) > 100);
    }

    [Fact]
    public void A_twin_of_another_kind_or_length_is_refused()
    {
        IStreamingInstrument bass = Twin("bass", string.Empty, Notes);
        Assert.False(((IRetunableInstrument)Twin("piano", string.Empty, Notes)).TakeOver(bass));
        Assert.False(((IRetunableInstrument)Twin("synth", string.Empty, Notes)).TakeOver(bass));
        IStreamingInstrument shorter = StreamingInstruments.Create(Block("bass", string.Empty), EngineRig.Spec.Templates["bass"], Notes, new StreamTiming(1, Bar, Rate, Rate, 4, 1, false, false), 2, 1,
            Path.GetTempPath())!;
        Assert.False(((IRetunableInstrument)shorter).TakeOver(bass));
    }
}
