using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>
/// The allocation budget of the voice engine (the buffer review, owner 2026-12-01): a render allocates its output and almost nothing else. Before the review a
/// long note of three oscillators with seven-voice unison allocated 15 MB (work buffers of 25 bytes per frame per oscillator, all on the large-object heap) and the
/// 18 drum presets 69 MB (an envelope made for every sample). The budgets below fail on those numbers.
/// </summary>
[Collection("Allocation budgets (one thread measures at a time)")]
public sealed class VoiceAllocationTests
{
    private const long Slack = 256 * 1024;   // small things: the specs, the lists of rented buffers, the unison offsets, the JIT

    private static readonly OscillatorSpec[] Synth =
    [
        new("saw", Unison: new UnisonSpec(7, 20, "supersaw", 80)),
        new("saw-down", Octave: -1, Unison: new UnisonSpec(7, 15, "linear", 60)),
        new("square", Semitones: 7, LevelDb: -6, Unison: new UnisonSpec(7, 10, "exponential", 40)),
    ];

    // The work buffers come from the shared array pool, which other tests (running at the same time) draw from and which trims itself at a GC: a buffer warmed up here can be
    // gone at the measured run, and the run then makes a new one (seen on Linux). A leak allocates in every run, so the least of several runs is what the code needs.
    private static long Allocated(Action run, int attempts = 8)
    {
        run();   // warm up: tables, the pool, the JIT
        long least = long.MaxValue;
        for (int attempt = 0; attempt < attempts && least > 0; attempt++)
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            run();
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        return least;
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Rendering_into_buffers_of_the_caller_allocates_no_frame_sized_buffer()
    {
        const int frames = 4 * 44100;
        double[] left = new double[frames], right = new double[frames];
        long used = Allocated(() => Oscillators.RenderInto(Synth, _ => 48, frames, 44100, 7, left, right));
        Assert.True(used < Slack, $"RenderInto allocated {used / 1024} KB for 4 s of 3 oscillators with 7-voice unison");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void Render_allocates_its_output_and_little_more()
    {
        const int frames = 4 * 44100;
        long used = Allocated(() => Oscillators.Render(Synth, _ => 48, frames, 44100, 7));
        Assert.True(used < (2L * frames * sizeof(double)) + Slack, $"Render allocated {used / 1024} KB for 4 s (the output is {2L * frames * 8 / 1024} KB)");
    }

    [Fact]
    public void A_note_that_asks_for_more_voice_work_than_the_limit_is_refused_before_any_work()
    {
        OscillatorSpec heavy = new("saw", Quality: "high", Unison: new UnisonSpec(64));   // 64 voices, 4 times oversampled: 256 each
        double[] left = new double[16], right = new double[16];
        Oscillators.RenderInto([.. Enumerable.Repeat(heavy, 256)], _ => 60, 16, 44100, 1, left, right);   // 65536: the most allowed
        Assert.Throws<ArgumentException>(() => Oscillators.RenderInto([.. Enumerable.Repeat(heavy, 257)], _ => 60, 16, 44100, 1, left, right));
    }

    [Fact]
    public void A_prepared_lfo_gives_the_values_of_lfo_and_allocates_nothing_per_frame()
    {
        foreach (string shape in LfoSpec.Shapes)
        {
            LfoSpec lfo = new(shape, 7.3, Seed: 5, Points: [(0, -1), (0.4, 1), (0.8, -0.2)], Output: shape == "saw-up" ? "one-shot" : "bipolar");
            Modulators.PreparedLfo prepared = new(lfo, 44100, 128, 3);
            for (long f = 0; f < 20000; f += 97) Assert.Equal(Modulators.Lfo(lfo, f, f + 12345, 44100, 128, 3), prepared.Value(f, f + 12345));
            double sum = 0;
            long used = Allocated(() => { for (long f = 0; f < 100_000; f++) sum += prepared.Value(f, f); });
            Assert.True(used < 16 * 1024, $"{shape}: {used} bytes for 100000 frames");
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public void A_drum_hit_allocates_its_output_and_little_more()
    {
        foreach ((string name, DrumVoiceSpec voice) in Ample.Audio.Voice.DrumVoice.Presets)
        {
            int frames = Ample.Audio.Voice.DrumVoice.Render(voice, 100, 44100, 3).Length;
            long used = Allocated(() => Ample.Audio.Voice.DrumVoice.Render(voice, 100, 44100, 3));
            Assert.True(used < ((long)frames * sizeof(double)) + Slack, $"{name}: {used / 1024} KB for a hit of {frames * 8L / 1024} KB");
        }
    }
}
