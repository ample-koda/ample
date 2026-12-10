using System.Text.Json;
using Ample.Audio.Voice;

namespace Ample.Audio.Tests;

/// <summary>The core of the voice engine (plan instrument-depth ID01): the shared corpus that web/lib/test/voice-core.test.mjs reads too, and the renderer.</summary>
public sealed class VoiceCoreTests
{
    private static JsonDocument Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-core", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-core/cases.json not found");
    }

    private static string S(JsonElement e, string name, string fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetString()! : fallback;

    private static double D(JsonElement e, string name, double fallback) => e.TryGetProperty(name, out JsonElement v) ? v.GetDouble() : fallback;

    private static VoiceSettings Settings(JsonElement e) => new(
        (int)D(e, "polyphony", 16), S(e, "mode", "poly"), S(e, "priority", "last"), S(e, "steal", "oldest"), S(e, "glide", "off"),
        (long)D(e, "glideFrames", 0), S(e, "glideCurve", "linear"), (long)D(e, "releaseFrames", 0), (int)D(e, "accentThreshold", 128));

    private static EnvelopeSpec Envelope(JsonElement e) => new(
        D(e, "delay", 0), D(e, "attack", 2), D(e, "hold", 0), D(e, "decay", 200), D(e, "sustain", 1), D(e, "release", 50),
        S(e, "attackCurve", "linear"), S(e, "decayCurve", "exponential"), S(e, "releaseCurve", "exponential"), D(e, "tension", 0.5), S(e, "retrigger", "zero"),
        D(e, "velocityAmount", 0), D(e, "velocityAttack", 0), D(e, "keyScaling", 0));

    private static List<VoiceEvent> Events(JsonElement e) => [.. e.EnumerateArray().Select(x => new VoiceEvent(
        x.GetProperty("frame").GetInt64(),
        x.GetProperty("kind").GetString() switch { "on" => VoiceEventKind.On, "off" => VoiceEventKind.Off, "pedalDown" => VoiceEventKind.PedalDown, _ => VoiceEventKind.PedalUp },
        x.TryGetProperty("note", out JsonElement n) ? n.GetInt32() : 0,
        x.TryGetProperty("velocity", out JsonElement v) ? v.GetInt32() : 0))];

    private static long Big(long v) => v == long.MaxValue ? -1 : v;

    private static long Unbig(long v) => v == -1 ? long.MaxValue : v;

    [Fact]
    public void Voice_handling_gives_the_voices_of_the_corpus()
    {
        using JsonDocument doc = Read();
        foreach (JsonElement c in doc.RootElement.GetProperty("allocations").EnumerateArray())
        {
            IReadOnlyList<VoiceSegment> got = VoiceAllocator.Allocate(Events(c.GetProperty("events")), Settings(c.GetProperty("settings")));
            string expected = string.Join('|', c.GetProperty("segments").EnumerateArray().Select(s => "[" + string.Join(',', s.EnumerateArray().Select(x => x.GetRawText())) + "]"));
            string actual = string.Join('|', got.Select(s =>
                $"[{s.Slot},{s.Start},{Big(s.End)},{Big(s.GateOff)},{s.Note},{s.Velocity},{(s.Retrigger ? "true" : "false")},{s.GlideFrom},{(s.Accent ? "true" : "false")}]"));
            Assert.True(expected == actual, c.GetProperty("id").GetString() + "\n" + expected + "\n" + actual);
        }
    }

    [Fact]
    public void The_envelope_glide_and_envelope_times_give_the_numbers_of_the_corpus()
    {
        using JsonDocument doc = Read();
        foreach (JsonElement c in doc.RootElement.GetProperty("envelopes").EnumerateArray())
        {
            EnvelopeSpec spec = Envelope(c.GetProperty("spec"));
            long[] frames = [.. c.GetProperty("frames").EnumerateArray().Select(f => f.GetInt64())];
            double[] levels = [.. c.GetProperty("levels").EnumerateArray().Select(f => f.GetDouble())];
            for (int i = 0; i < frames.Length; i++)
            {
                double got = Ample.Audio.Voice.Envelope.Level(spec, frames[i], Unbig(c.GetProperty("gateOff").GetInt64()), c.GetProperty("rate").GetInt32(),
                    (int)D(c, "velocity", 127), (int)D(c, "note", 60), D(c, "startLevel", 0));
                Assert.True(Math.Abs(got - levels[i]) <= 1e-9, $"{c.GetProperty("id").GetString()} {frames[i]}: {got} against {levels[i]}");
            }
        }

        foreach (JsonElement c in doc.RootElement.GetProperty("glides").EnumerateArray())
        {
            JsonElement s = c.GetProperty("segment");
            VoiceSegment segment = new(0, s.GetProperty("start").GetInt64(), long.MaxValue, long.MaxValue, s.GetProperty("note").GetInt32(), 100, true, s.GetProperty("glideFrom").GetInt32(), false);
            long[] frames = [.. c.GetProperty("frames").EnumerateArray().Select(f => f.GetInt64())];
            double[] pitches = [.. c.GetProperty("pitches").EnumerateArray().Select(f => f.GetDouble())];
            for (int i = 0; i < frames.Length; i++) Assert.True(Math.Abs(VoiceAllocator.PitchAt(segment, frames[i], Settings(c.GetProperty("settings"))) - pitches[i]) <= 1e-9);
        }

        foreach (JsonElement c in doc.RootElement.GetProperty("times").EnumerateArray())
        {
            IReadOnlyList<VoiceSegment> segments = VoiceAllocator.Allocate(Events(c.GetProperty("events")), Settings(c.GetProperty("settings")));
            var got = VoiceEngine.EnvelopeTimes(segments, Envelope(c.GetProperty("envelope")), c.GetProperty("rate").GetInt32());
            JsonElement[] expected = [.. c.GetProperty("times").EnumerateArray()];
            Assert.Equal(expected.Length, got.Count);
            for (int i = 0; i < got.Count; i++)
            {
                Assert.Equal(expected[i][0].GetInt64(), got[i].EnvelopeStart);
                Assert.Equal(expected[i][1].GetInt64(), Big(got[i].GateOff));
                Assert.True(Math.Abs(expected[i][2].GetDouble() - got[i].StartLevel) <= 1e-9);
            }
        }
    }

    [Fact]
    public void The_core_renders_the_voices_with_the_amp_envelope_and_the_same_bytes_every_time()
    {
        VoiceSettings settings = new(Polyphony: 4, ReleaseFrames: 4410);
        EnvelopeSpec amp = new(Attack: 5, Decay: 50, Sustain: 0.5, Release: 100);
        List<VoiceEvent> events = [new(0, VoiceEventKind.On, 60, 100), new(0, VoiceEventKind.On, 64, 100), new(22050, VoiceEventKind.Off, 60), new(22050, VoiceEventKind.Off, 64)];
        IReadOnlyList<VoiceSegment> segments = VoiceAllocator.Allocate(events, settings);
        double[] a = VoiceEngine.Render(segments, settings, amp, 44100, 44100, VoiceEngine.Sine(44100));
        Assert.Equal(a, VoiceEngine.Render(segments, settings, amp, 44100, 44100, VoiceEngine.Sine(44100)));
        Assert.Equal(0, a[0], 9);
        Assert.True(a.Skip(1000).Take(1000).Max(Math.Abs) > 0.5);                 // two voices near the sustain level
        Assert.True(a.Skip(30000).Max(Math.Abs) < 1e-6);                         // 100 ms after the gate closed the release has ended
        Assert.True(a.Skip(22100).Take(2000).Max(Math.Abs) > 0.05);              // and during the release there is still sound
    }

    [Theory]
    [InlineData("mono", "linear")]
    [InlineData("legato", "linear")]
    [InlineData("poly", "linear")]
    [InlineData("mono", "exponential")]
    [InlineData("legato", "smooth")]
    [InlineData("poly", "exponential")]
    public void A_glide_that_starts_during_a_glide_starts_from_the_pitch_it_had_reached(string mode, string curve)
    {
        // owner 2026-12-01: it started from the note before, so the pitch jumped (twin: web/lib/test/voice-core.test.mjs)
        VoiceSettings settings = new(Polyphony: 1, Mode: mode, Glide: "always", GlideFrames: 1000, GlideCurve: curve);
        List<VoiceEvent> events =
        [
            new(0, VoiceEventKind.On, 48, 100), new(900, VoiceEventKind.Off, 48), new(1000, VoiceEventKind.On, 60, 100), new(1499, VoiceEventKind.Off, 60),
            new(1500, VoiceEventKind.On, 72, 100),
        ];
        IReadOnlyList<VoiceSegment> s = VoiceAllocator.Allocate(events, settings);
        double reached = VoiceAllocator.PitchAt(s[1], 1500, settings);
        if (curve == "linear") Assert.Equal(54, reached, 9);   // halfway from 48 to 60
        Assert.InRange(reached, 50, 59.5);   // under way, for every curve (exponential 59.09, smooth 54)
        Assert.Equal(reached, VoiceAllocator.PitchAt(s[2], 1500, settings), 9);
        Assert.Equal(72, VoiceAllocator.PitchAt(s[2], 2500, settings), 9);
    }

    [Fact]
    public void The_smooth_glide_is_an_s_curve()
    {
        VoiceSettings settings = new(GlideFrames: 1000, GlideCurve: "smooth");
        VoiceSegment s = new(0, 0, long.MaxValue, long.MaxValue, 72, 100, true, 60, false);
        Assert.Equal(66, VoiceAllocator.PitchAt(s, 500, settings), 9);
        Assert.True(VoiceAllocator.PitchAt(s, 50, settings) - 60 < 0.1);   // linear would be at 60.6
        Assert.True(72 - VoiceAllocator.PitchAt(s, 950, settings) < 0.1);
        Assert.Equal(72, VoiceAllocator.PitchAt(s, 1000, settings), 9);
    }

    [Theory]
    [InlineData("legato", "legato", "linear")]
    [InlineData("mono", "always", "exponential")]
    [InlineData("legato", "off", "linear")]
    public void A_voice_has_no_click_where_a_legato_note_takes_over_or_a_glide_starts(string mode, string glide, string curve)
    {
        // the owner heard clicks in the legato line of the voice-core demo: the source started its phase again at every legato note (a jump of up to 0.36)
        const int Rate = 44100;
        VoiceSettings settings = new(Mode: mode, Glide: glide, GlideFrames: 5292, GlideCurve: curve, ReleaseFrames: 22050);
        EnvelopeSpec amp = new(Attack: 8, Decay: 300, Sustain: 0.75, Release: 120);
        int[] notes = [57, 60, 64, 62, 60, 57, 69, 45];
        List<VoiceEvent> events = [];
        for (int i = 0; i < notes.Length; i++)
        {
            long at = 9000 + (i * 22111L);   // odd lengths, so a change never falls on a whole cycle
            events.Add(new(at, VoiceEventKind.On, notes[i], 100));
            events.Add(new(at + 22111 + 2646, VoiceEventKind.Off, notes[i]));   // 60 ms of overlap
        }

        double[] x = VoiceEngine.Render(VoiceAllocator.Allocate(events, settings), settings, amp, Rate, 9000 + (notes.Length * 22111) + 30000, VoiceEngine.Sine(Rate));
        // a sine of at most A5 (880 Hz) at a level of at most 1 moves by at most 2 pi 880 / 44100 = 0.125 a frame
        double jump = Enumerable.Range(1, x.Length - 1).Max(i => Math.Abs(x[i] - x[i - 1]));
        Assert.True(jump < 0.13, $"a jump of {jump:F3} between two frames");
    }
}
