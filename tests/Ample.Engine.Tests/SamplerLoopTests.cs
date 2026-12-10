using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The loops of the sampler 2.0: forward, ping-pong, backward, crossfade and the release mode, with exact values.</summary>
public sealed class SamplerLoopTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    private static readonly short[] Sample = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];

    private static SampleLoopSpec Spec(string mode, double xf = 0, string release = "loop") => new(mode, 100, 200, xf, release);

    private static byte[] Taken { get; set; } = [];

    private static short[] Body => Sample[800..1600];

    private static readonly short[] Tick = [.. Enumerable.Range(0, 100).Select(i => (short)((i * 90) - 4000))];

    [Fact]
    public void Forward_repeats_the_part_between_the_points()
    {
        short[] x = SampleLoop.Extend(Sample, Spec("forward"), Rate, 4000, long.MaxValue);
        for (int i = 0; i < 4000; i++) Assert.Equal(i < 1600 ? Sample[i] : Body[(i - 800) % 800], x[i]);
    }

    [Fact]
    public void Backward_plays_the_loop_reversed_after_the_start_and_ping_pong_goes_there_and_back()
    {
        short[] back = SampleLoop.Extend(Sample, Spec("backward"), Rate, 4000, long.MaxValue);
        short[] reversed = [.. Body.Reverse()];
        for (int i = 0; i < 4000; i++) Assert.Equal(i < 800 ? Sample[i] : reversed[(i - 800) % 800], back[i]);
        short[] pong = SampleLoop.Extend(Sample, Spec("ping-pong"), Rate, 4000, long.MaxValue);
        short[] cycle = [.. Body, .. reversed];
        for (int i = 0; i < 4000; i++) Assert.Equal(i < 800 ? Sample[i] : cycle[(i - 800) % 1600], pong[i]);
    }

    [Fact]
    public void A_crossfade_blends_the_end_of_the_loop_into_its_start()
    {
        short[] x = SampleLoop.Extend(Sample, Spec("forward", 10), Rate, 4000, long.MaxValue);   // 10 ms = 80 samples
        short Mix(int j) => (short)(((Body[720 + j] * (long)(80 - j)) + (Body[j] * (long)j)) / 80);
        for (int i = 0; i < 800 + 720; i++) Assert.Equal(i < 800 ? Sample[i] : Body[i - 800], x[i]);
        for (int j = 0; j < 80; j++) Assert.Equal(Mix(j), x[1520 + j]);
        for (int i = 1600; i < 1600 + 640; i++) Assert.Equal(Body[80 + i - 1600], x[i]);
        for (int j = 0; j < 80; j++) Assert.Equal(Mix(j), x[2240 + j]);
    }

    [Fact]
    public void Play_on_leaves_the_loop_where_the_note_ends_and_plays_the_rest_of_the_part()
    {
        short[] looped = SampleLoop.Extend(Sample, Spec("forward"), Rate, 6000, long.MaxValue);
        short[] x = SampleLoop.Extend(Sample, Spec("forward", 0, "play-on"), Rate, 6000, 4000);
        Assert.Equal(looped[..4000], x[..4000]);
        for (int d = 0; d < 64; d++) Assert.Equal((short)(((looped[4000 + d] * (long)(64 - d)) + (Sample[1600 + d] * (long)d)) / 64), x[4000 + d]);
        for (int d = 64; d < 2000; d++) Assert.Equal(Sample[1600 + d], x[4000 + d]);
    }

    [Fact]
    public void Play_on_with_a_note_that_ends_before_the_loop_goes_on_with_the_part_without_a_jump()
    {
        // the loop starts at 800 and the note ends at 400: the sample was never in the loop, so it plays on as the file says
        short[] x = SampleLoop.Extend(Sample, Spec("forward", 0, "play-on"), Rate, 3000, 400);
        for (int i = 0; i < 3000; i++) Assert.Equal(Sample[i], x[i]);
    }

    [Fact]
    public void A_part_after_the_end_of_the_file_is_silent()
    {
        short[] x = SampleLoop.Extend(Sample[..2000], new SampleLoopSpec("forward", 100, 200, 0, "play-on"), Rate, 5000, 1700);
        Assert.Equal(0, x[1700 + 64 + 500]);
    }

    private static async Task<short[]> Render(string body, double beats = 1, int pitch = 60, int velocity = 127, string head = "",
        object[]? played = null, string? sfzText = null, object[]? controls = null)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-loop-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(Sample, Rate));
            await File.WriteAllBytesAsync(Path.Combine(root, "rel.wav"), Wav.Encode(Tick, Rate));
            await File.WriteAllTextAsync(Path.Combine(root, "kit.sfz"), sfzText ??
                "<group> group=1 off_by=2\n<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60\n"
                + "<group> group=2\n<region> sample=rel.wav lokey=64 hikey=64 pitch_keycenter=64\n");
            string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\nsampler lead {\n  from m.notes -> notes\n  file hit.wav\n" + head
                + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
            AmpleDocument doc;
            using (IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(song, EngineRig.Spec);
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal)
            {
                ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new Dictionary<string, object>
                {
                    ["notes"] = played ?? new object[] { new { bar = 1, beat = 0, beats, pitch, velocity } },
                    ["controls"] = controls ?? [],
                }),
            };
            RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            byte[] data = (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
            Taken = data;
            return ChannelAudio.IsStereo(data) ? ChannelAudio.Decode(data).Buffer.Left : Wav.Decode(data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task The_block_loops_the_note_for_its_length_and_without_a_loop_nothing_changes()
    {
        short[] plain = await Render("  play { }\n");
        short[] none = await Render("  loop { mode off }\n");
        Assert.Equal(plain, none);
        short[] x = await Render("  loop { mode forward  start 100 ms  end 200 ms }\n  amp { release 0 ms }\n", 2);   // 2 beats = 8000 samples (the take is 16000)
        for (int i = 0; i < 8000; i++) Assert.Equal(i < 1600 ? Sample[i] : Body[(i - 800) % 800], x[i]);
        Assert.All(x[8100..], v => Assert.Equal(0, v));
        Assert.Equal(x, await Render("  loop { mode forward  start 100 ms  end 200 ms }\n  amp { release 0 ms }\n", 2));
    }

    [Fact]
    public async Task Key_tracking_moves_the_pitch_by_its_share_of_the_distance_to_the_root()
    {
        // the file is played from the root 60: a note a octave up with 100 % is the file moved 12 semitones, with 50 % moved 6
        short[] full = await Render("  tracking { pitch 100 % }\n", 1, 72);
        Assert.Equal(SampleSet.Shift(Sample, 12), full[..SampleSet.Shift(Sample, 12).Length]);
        Assert.Equal(await Render(string.Empty, 1, 72), full);
        short[] half = await Render("  tracking { pitch 50 % }\n", 1, 72);
        Assert.Equal(SampleSet.ShiftCents(Sample, 600), half[..SampleSet.ShiftCents(Sample, 600).Length]);
        short[] none = await Render("  tracking { pitch 0 % }\n", 1, 72);
        Assert.Equal(Sample, none[..Sample.Length]);
        short[] down = await Render("  tracking { pitch -100 % }\n", 1, 62);
        Assert.Equal(SampleSet.Shift(Sample, -2)[..3000], down[..3000]);
    }

    [Fact]
    public async Task Tune_adds_its_cents_to_every_note_also_with_key_tracking_off_and_to_slices()
    {
        short[] up = await Render("  tracking { tune 100 cents }\n", 1, 60);
        SameStart(SampleSet.ShiftCents(Sample, 100), up, 3000);
        short[] fixedKey = await Render("  tracking { pitch 0 %  tune -37 cents }\n", 1, 67);
        SameStart(SampleSet.ShiftCents(Sample, -37), fixedKey, 3000);
        short[] both = await Render("  tracking { pitch 50 %  tune 30 cents }\n", 1, 72);
        SameStart(SampleSet.ShiftCents(Sample, 630), both, 3000);
        short[] slice = await Render("  tracking { tune 1200 cents }\n  slices { count 4  first-key 60 }\n", 1, 61);
        SameStart(SampleSet.ShiftCents(Sample[2000..4000], 1200), slice, 900);
    }

    [Fact]
    public async Task Transient_slices_of_a_sound_with_no_hit_are_one_part_and_points_are_refused_with_them()
    {
        short[] first = await Render("  slices { mode transients  first-key 60 }\n", 1, 60);
        SameStart(Sample, first, 3000);
        Assert.All(await Render("  slices { mode transients  first-key 60 }\n", 1, 61), v => Assert.Equal(0, v));
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  slices { mode transients  points 100 }\n"));
    }

    // the first n samples are the same; on a difference, the first index that differs is named
    private static void SameStart(short[] expected, short[] got, int n)
    {
        for (int i = 0; i < n; i++)
        {
            if (expected[i] != got[i]) Assert.Fail($"sample {i}: expected {expected[i]}, got {got[i]}");
        }
    }

    // a note at velocity v plays the file at v/127 of its level (gain 0 dB)
    private static short[] Scaled(short[] x, int v) => [.. x.Select(s => (short)(((long)s * (v * 32768L / 127)) >> 15))];

    [Fact]
    public async Task Velocity_routes_move_the_pitch_and_the_start()
    {
        Assert.Equal(Scaled(Sample, 1), (await Render("  velocity { pitch 100 cents }\n", 1, 60, 1))[..Sample.Length]);
        short[] loud = await Render("  velocity { pitch 100 cents }\n", 1, 60, 127);
        Assert.Equal(SampleSet.ShiftCents(Sample, 100)[..3000], loud[..3000]);
        short[] mid = await Render("  velocity { pitch 100 cents }\n", 1, 60, 64);
        Assert.Equal(Scaled(SampleSet.ShiftCents(Sample, 50), 64)[..3000], mid[..3000]);
        Assert.Equal(Scaled(Sample[800..], 1), (await Render("  velocity { start 100 ms }\n", 1, 60, 1))[..(Sample.Length - 800)]);
        Assert.Equal(Sample, (await Render("  velocity { start 100 ms }\n", 1, 60, 127))[..Sample.Length]);
    }

    [Fact]
    public async Task A_filter_runs_the_note_through_the_voice_filter_with_the_cutoff_of_the_note()
    {
        short[] x = await Render("  filter 1 { type lowpass  cutoff 1500 Hz  resonance 30 % }\n");
        Filters filter = new(new FilterSpec("lowpass", "clean", 12, 1500, 30), Rate);
        double cutoff = Filters.CutoffFor(new FilterSpec("lowpass", "clean", 12, 1500, 30), 60, 127, 0, Rate);
        for (int i = 0; i < Sample.Length; i++) Assert.Equal(FixedAudio.Clip((int)Math.Round(filter.Process(Sample[i], cutoff, 30))), x[i]);
        short[] tracked = await Render("  filter 1 { type lowpass  cutoff 1500 Hz  key-tracking 100 % }\n", 1, 72);
        short[] untracked = await Render("  filter 1 { type lowpass  cutoff 1500 Hz }\n", 1, 72);
        Assert.NotEqual(untracked, tracked);
    }

    [Fact]
    public async Task The_matrix_moves_the_level_the_pitch_and_the_filter_of_a_note()
    {
        short[] quiet = await Render("  mod 1 { from constant  to amp.level  amount -50 % }\n");
        for (int i = 0; i < Sample.Length; i += 7) Assert.Equal((int)Math.Round(Sample[i] * EngineMath.Exp10(-24 / 20.0)), quiet[i]);
        short[] up = await Render("  mod 1 { from constant  to amp.pitch  amount 25 % }\n");   // 25 % of 48 semitones: an octave up
        for (int i = 0; i < 2000; i += 11) Assert.InRange(up[i], Sample[2 * i] - 2, Sample[2 * i] + 2);
        string vibrato = "  lfo 1 { rate 6 Hz }\n  filter 1 { cutoff 800 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 80 % }\n";
        short[] moved = await Render(vibrato);
        Assert.NotEqual(await Render("  filter 1 { cutoff 800 Hz }\n"), moved);
        Assert.Equal(moved, await Render(vibrato));
    }

    [Theory]
    [InlineData("  mod 1 { from constant  to osc1.pitch }\n")]
    [InlineData("  mod 1 { from constant  to filter1.cutoff }\n")]
    [InlineData("  filter 3 { cutoff 800 Hz }\n")]
    public async Task A_destination_the_sampler_does_not_have_is_refused(string body)
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Render(body));
    }

    [Fact]
    public async Task Slices_cut_the_file_and_each_key_plays_its_part_at_the_recorded_pitch()
    {
        short[] second = await Render("  slices { count 4  first-key 60 }\n", 1, 61);
        Assert.Equal(Sample[2000..4000], second[..2000]);
        Assert.Equal(Sample[6000..], (await Render("  slices { count 4  first-key 60 }\n", 1, 63))[..2000]);
        Assert.All(await Render("  slices { count 4  first-key 60 }\n", 1, 64), v => Assert.Equal(0, v));
        Assert.All(await Render("  slices { count 4  first-key 60 }\n", 1, 59), v => Assert.Equal(0, v));
        short[] points = await Render("  slices { points 250 600  first-key 60 }\n  play { }\n", 1, 61);   // 250 ms = 2000 samples, 600 ms = 4800
        Assert.Equal(Sample[2000..4800], points[..2800]);
        Assert.Equal(Sample[4800..], (await Render("  slices { points 250 ms, 600 ms  first-key 60 }\n", 1, 62))[..3200]);
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  slices { points 600 250 }\n"));
    }

    [Fact]
    public async Task A_release_sample_sounds_where_the_note_ends_and_follows_the_velocity()
    {
        string hold = "  amp { release 0 ms }\n  release-sample { file rel.wav }\n";
        short[] x = await Render(hold, 1, 60, 127, "  mode hold\n");
        Assert.Equal(Sample[..4000], x[..4000]);
        Assert.Equal(Tick, x[4000..4100]);
        Assert.All(x[4100..], v => Assert.Equal(0, v));
        short[] soft = await Render("  amp { release 0 ms }\n  release-sample { file rel.wav  gain -6 dB  velocity 100 % }\n", 1, 60, 64, "  mode hold\n");
        long gain = (long)Math.Round(FixedAudio.GainFromCentiDb(-600) * (64 / 127.0));
        for (int i = 0; i < 100; i++) Assert.Equal((short)((Tick[i] * gain) >> 15), soft[4000 + i]);
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  release-sample { file missing.wav }\n"));
    }

    private static object Note(int pitch, int beat, int velocity = 127) => new { bar = 1, beat, beats = 1, pitch, velocity };

    private const string Zones = "  zone 1 { file hit.wav  keys 0-63  root 60  group 1 }\n  zone 2 { file rel.wav  keys 64-127  velocity 1-127  root 64  group 2 }\n";

    [Fact]
    public async Task Zones_answer_their_keys_and_velocities_with_their_own_file_root_and_level()
    {
        short[] low = await Render(Zones, 1, 60);
        Assert.Equal(Sample[..4000], low[..4000]);
        short[] high = await Render(Zones, 1, 64);
        Assert.Equal(Tick, high[..100]);
        Assert.All(high[100..], v => Assert.Equal(0, v));
        short[] layers = await Render("  zone 1 { file hit.wav  velocity 1-90  root 60 }\n  zone 2 { file rel.wav  velocity 91-127  root 60  gain -6 dB }\n", 1, 60, 127);
        long gain = FixedAudio.GainFromCentiDb(-600);
        for (int i = 0; i < 100; i++) Assert.Equal((short)((Tick[i] * gain) >> 15), layers[i]);
        short[] soft = await Render("  zone 1 { file hit.wav  velocity 1-90  root 60 }\n  zone 2 { file rel.wav  velocity 91-127  root 60 }\n", 1, 60, 64);
        Assert.Equal(Scaled(Sample, 64)[..2000], soft[..2000]);
        short[] up = await Render("  zone 1 { file hit.wav  root 48 }\n", 1, 60);   // an octave above the root of the zone
        Assert.Equal(SampleSet.Shift(Sample, 12)[..1000], up[..1000]);
        short[] tuned = await Render("  zone 1 { file hit.wav  root 60  tune 50 cents }\n", 1, 60);
        Assert.Equal(SampleSet.ShiftCents(Sample, 50)[..1000], tuned[..1000]);
    }

    [Fact]
    public async Task A_zone_with_a_loop_section_loops_as_a_block_with_that_loop_and_leaves_the_other_zones_alone()
    {
        const string Loop = "mode forward  start 100 ms  end 200 ms  crossfade 5 ms";
        short[] viaBlock = await Render($"  loop {{ {Loop} }}\n  zone 1 {{ file hit.wav  root 60 }}\n", 1, 60);
        short[] viaZone = await Render($"  zone 1 {{ file hit.wav  root 60\n    loop {{ {Loop} }}\n  }}\n", 1, 60);
        Assert.Equal(viaBlock, viaZone);
        Assert.NotEqual(await Render("  zone 1 { file hit.wav  root 60 }\n", 1, 60), viaZone);
        // the loop of a zone beats the loop of the block, and a zone without one takes the loop of the block
        string zones = "  loop { mode backward  start 50 ms  end 150 ms }\n" + $"  zone 1 {{ file hit.wav  keys 0-63  root 60\n    loop {{ {Loop} }}\n  }}\n"
            + "  zone 2 { file hit.wav  keys 64-127  root 64 }\n";
        Assert.Equal(viaBlock, await Render(zones, 1, 60));
        Assert.Equal(await Render("  loop { mode backward  start 50 ms  end 150 ms }\n  zone 2 { file hit.wav  keys 64-127  root 64 }\n", 1, 64), await Render(zones, 1, 64));
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  zone 1 { file hit.wav\n    loop { mode forward  start 200 ms  end 100 ms }\n  }\n"));
    }

    [Fact]
    public async Task A_note_of_a_group_cuts_the_sounding_notes_of_the_group_it_names()
    {
        object[] played = [Note(60, 0), Note(64, 1)];
        short[] x = await Render(Zones.Replace("group 2", "group 2  cuts 1"), 1, 60, 127, string.Empty, played);
        Assert.Equal(Sample[..4000], x[..4000]);
        for (int k = 0; k < 40; k++) Assert.Equal(((int)((long)Sample[4000 + k] * (40 - k) / 40)) + Tick[k], x[4000 + k]);
        Assert.Equal(Tick[40..100], x[4040..4100]);
        Assert.All(x[4100..], v => Assert.Equal(0, v));
        short[] free = await Render(Zones, 1, 60, 127, string.Empty, played);   // no cuts: the first note goes on
        Assert.Equal(Sample[4100..6000], free[4100..6000]);
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  zone 1 { file hit.wav  cuts 2 }\n"));
    }

    [Fact]
    public async Task An_sfz_file_gives_the_zones_and_its_off_by_cuts_the_group()
    {
        object[] played = [Note(60, 0), Note(64, 1)];
        short[] x = await Render("  sfz { file kit.sfz }\n", 1, 60, 127, string.Empty, played);
        Assert.Equal(Sample[..4000], x[..4000]);
        Assert.Equal(string.Join(",", Tick[40..50]), string.Join(",", x[4040..4050]));
        for (int k = 0; k < 40; k++) Assert.Equal(((int)((long)Sample[4000 + k] * (40 - k) / 40)) + Tick[k], x[4000 + k]);
        Assert.Equal(Tick[40..100], x[4040..4100]);
        Assert.All(x[4100..], v => Assert.Equal(0, v));
    }

    private static short[] RightOf(byte[] data) => ChannelAudio.Decode(data).Buffer.Right;

    [Fact]
    public async Task A_pan_makes_the_output_stereo_with_equal_power_for_a_mono_file()
    {
        short[] center = await Render("  amp { pan 0 % }\n");
        Assert.False(ChannelAudio.IsStereo(Taken));
        short[] hard = await Render("  amp { pan -100 % }\n");
        Assert.True(ChannelAudio.IsStereo(Taken));
        for (int i = 0; i < 2000; i += 13) Assert.InRange(hard[i], Sample[i] - 2, Sample[i] + 2);
        Assert.All(RightOf(Taken)[..2000], v => Assert.InRange(v, -2, 2));
        short[] half = await Render("  amp { pan 50 % }\n");
        double angle = 1.5 * Math.PI / 4;
        short[] right = RightOf(Taken);
        for (int i = 0; i < 2000; i += 13)
        {
            Assert.InRange(half[i], Math.Round(Sample[i] * Math.Cos(angle)) - 2, Math.Round(Sample[i] * Math.Cos(angle)) + 2);
            Assert.InRange(right[i], Math.Round(Sample[i] * Math.Sin(angle)) - 2, Math.Round(Sample[i] * Math.Sin(angle)) + 2);
        }

        Assert.Equal(center.Length, half.Length);
    }

    [Fact]
    public async Task An_amp_pan_route_moves_the_pan_and_a_stereo_file_pans_as_a_balance()
    {
        await Render("  lfo 1 { rate 4 Hz }\n  mod 1 { from lfo1  to amp.pan  amount 100 % }\n");
        short[] left = ChannelAudio.Decode(Taken).Buffer.Left, right = RightOf(Taken);
        Assert.NotEqual(left, right);
        Assert.Equal(1, SamplerVoice.PanGain(1, 0, true));
        Assert.Equal(1, SamplerVoice.PanGain(2, 0.5, true));
        Assert.Equal(0.5, SamplerVoice.PanGain(1, 0.5, true));
        Assert.Equal(0, SamplerVoice.PanGain(2, -1, true));
        Assert.Equal(SamplerVoice.PanGain(1, 0, false), SamplerVoice.PanGain(2, 0, false), 12);
    }

    private static string Sfz(params string[] lines) => string.Join(Environment.NewLine, lines) + Environment.NewLine;

    [Fact]
    public async Task Sfz_round_robin_takes_turns_and_a_random_range_picks_by_the_seeded_value()
    {
        string kit = Sfz("<group> seq_length=2 lokey=60 hikey=60 pitch_keycenter=60", "<region> sample=hit.wav seq_position=1", "<region> sample=rel.wav seq_position=2");
        object[] played = [Note(60, 0), Note(60, 1), Note(60, 2)];
        short[] x = await Render("  sfz { file kit.sfz }\n", 1, 60, 127, string.Empty, played, kit);
        Assert.Equal(Sample[..4000], x[..4000]);
        for (int i = 0; i < 100; i++) Assert.Equal(Sample[4000 + i] + Tick[i], x[4000 + i]);
        Assert.Equal(Sample[..100], x[8000..8100]);
        string random = Sfz("<group> lokey=60 hikey=60 pitch_keycenter=60", "<region> sample=hit.wav lorand=0 hirand=0.5", "<region> sample=rel.wav lorand=0.5 hirand=1");
        object[] six = [.. Enumerable.Range(0, 4).Select(i => Note(60, i))];
        short[] y = await Render("  sfz { file kit.sfz }\n  amp { release 0 ms }\n", 1, 60, 127, "  mode hold\n", six, random);
        for (int n = 0; n < 4; n++)
        {
            bool first = ModSources.Random(5, n) < 0.5;
            Assert.Equal(first ? Sample[..100] : Tick, y[(n * 4000)..((n * 4000) + 100)]);
        }
    }

    [Fact]
    public async Task Sfz_release_regions_loops_and_one_shot_are_played()
    {
        string release = Sfz("<group> lokey=60 hikey=60 pitch_keycenter=60", "<region> sample=hit.wav", "<region> sample=rel.wav trigger=release");
        short[] r = await Render("  sfz { file kit.sfz }\n  amp { release 0 ms }\n", 1, 60, 127, "  mode hold\n", null, release);
        Assert.Equal(Sample[..4000], r[..4000]);
        Assert.Equal(Tick, r[4000..4100]);
        string looped = Sfz("<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 loop_mode=loop_continuous loop_start=800 loop_end=1600");
        short[] l = await Render("  sfz { file kit.sfz }\n  amp { release 0 ms }\n", 1, 60, 127, "  mode hold\n", null, looped);
        Assert.Equal(SampleLoop.Extend(Sample, new SampleLoopSpec("forward", 100, 200, 0, "loop"), Rate, 4000, long.MaxValue), l[..4000]);
        string once = Sfz("<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 loop_mode=one_shot");
        short[] o = await Render("  sfz { file kit.sfz }\n  amp { release 0 ms }\n", 1, 60, 127, "  mode hold\n", null, once);
        Assert.Equal(Sample[..6000], o[..6000]);
    }

    [Fact]
    public async Task A_release_region_keeps_its_static_volume_when_a_controller_also_moves_the_volume()
    {
        const string head = "<group> lokey=60 hikey=60 pitch_keycenter=60";
        string moved = Sfz(head, "<region> sample=hit.wav", "<region> sample=rel.wav trigger=release volume=-12 volume_oncc1=6");
        string fixedVolume = Sfz(head, "<region> sample=hit.wav", "<region> sample=rel.wav trigger=release volume=-12");
        string block = "  sfz { file kit.sfz }" + Environment.NewLine + "  amp { release 0 ms }" + Environment.NewLine;
        string hold = "  mode hold" + Environment.NewLine;
        short[] withCc = await Render(block, 1, 60, 127, hold, null, moved, [Control(1, "0")]);
        short[] plain = await Render(block, 1, 60, 127, hold, null, fixedVolume, [Control(1, "0")]);
        Assert.Equal(plain[4000..4100], withCc[4000..4100]);
        Assert.Contains(plain[4000..4100], v => v != 0);
    }

    [Fact]
    public async Task Sfz_trigger_first_plays_when_nothing_sounds_and_legato_when_another_note_does()
    {
        string kit = Sfz("<group> lokey=60 hikey=60 pitch_keycenter=60", "<region> sample=hit.wav trigger=first", "<region> sample=rel.wav trigger=legato");
        object[] played =
        [
            new { bar = 1, beat = 0, beats = 2, pitch = 60, velocity = 127 }, new { bar = 1, beat = 1, beats = 1, pitch = 60, velocity = 127 },
            new { bar = 1, beat = 3, beats = 1, pitch = 60, velocity = 127 },
        ];
        short[] x = await Render("  sfz { file kit.sfz }\n", 1, 60, 127, string.Empty, played, kit);
        Assert.Equal(Sample[..4000], x[..4000]);
        for (int i = 0; i < 100; i++) Assert.Equal(Sample[4000 + i] + Tick[i], x[4000 + i]);
        Assert.Equal(Sample[..100], x[12000..12100]);
        short[] attackOnly = await Render("  sfz { file kit.sfz }\n", 1, 60, 127, string.Empty, played, Sfz("<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60"));
        Assert.Equal(Sample[4000..4100], attackOnly[4000..4100].Zip(Sample[..100], (a, b) => (short)(a - b)).ToArray());
    }

    [Fact]
    public async Task A_zone_pan_and_an_sfz_pan_place_that_zone_in_the_stereo_image()
    {
        short[] x = await Render("  zone 1 { file hit.wav  keys 0-127  root 60  pan -100 % }\n");
        Assert.True(ChannelAudio.IsStereo(Taken));
        Assert.All(RightOf(Taken)[..2000], v => Assert.InRange(v, -2, 2));
        for (int i = 0; i < 2000; i += 13) Assert.InRange(x[i], Sample[i] - 2, Sample[i] + 2);
        string kit = Sfz("<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 pan=100");
        short[] y = await Render("  sfz { file kit.sfz }\n", 1, 60, 127, string.Empty, null, kit);
        Assert.True(ChannelAudio.IsStereo(Taken));
        Assert.All(y[..2000], v => Assert.InRange(v, -2, 2));
        short[] right = RightOf(Taken);
        for (int i = 0; i < 2000; i += 13) Assert.InRange(right[i], Sample[i] - 2, Sample[i] + 2);
    }

    [Fact]
    public async Task A_loop_that_ends_before_it_starts_is_refused()
    {
        await Assert.ThrowsAnyAsync<Exception>(() => Render("  loop { mode forward  start 200 ms  end 100 ms }\n"));
    }

    private static readonly string UseSfz = "  sfz { file kit.sfz }" + (char)10;

    private static double Energy(short[] x, int from, int to) => x[from..to].Sum(v => (double)v * v);

    [Fact]
    public async Task An_sfz_region_with_an_eq_band_a_second_filter_an_envelope_or_an_sfz2_lfo_changes_its_sound_and_a_band_without_gain_does_not()
    {
        const string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60";
        short[] plain = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region));
        short[] flat = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eq1_freq=500 eq1_bw=1"));
        Assert.Equal(plain, flat);
        short[] boosted = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eq1_freq=300 eq1_gain=12"));
        Assert.NotEqual(plain[..4000], boosted[..4000]);
        short[] dull = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " cutoff2=300 fil2_type=lpf_2p"));
        Assert.True(Energy(dull, 0, 4000) < Energy(plain, 0, 4000) / 2);
        short[] bent = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eg01_time1=0 eg01_level1=1 eg01_pitch=1200"));
        Assert.NotEqual(plain[..4000], bent[..4000]);
        short[] wobble = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " lfo01_freq=6 lfo01_wave=1 lfo01_volume=-12"));
        Assert.NotEqual(plain[..4000], wobble[..4000]);
        short[] swelling = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eq1_freq=300 eq1_bw=1 eg01_time1=0.2 eg01_level1=1 eg01_eq1gain=18"));
        Assert.NotEqual(plain[..4000], swelling[..4000]);
        short[] velocity = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eq1_freq=300 eq1_gain=1 eq1_vel2gain=18"));
        short[] flatVelocity = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " eq1_freq=300 eq1_gain=1"));
        Assert.NotEqual(flatVelocity[..4000], velocity[..4000]);
    }

    private static object Control(int cc, string value) => new { cc, value, unit = "raw" };

    [Fact]
    public async Task A_controller_of_the_clip_moves_the_cutoff_of_an_sfz_region_per_sample_and_set_cc_is_the_value_without_it()
    {
        string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 cutoff=8000 fil_type=lpf_2p cutoff_oncc74=-9600";
        short[] open = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(74, "0")]);
        short[] closed = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(74, "127")]);
        Assert.True(Energy(closed, 0, 4000) < Energy(open, 0, 4000) / 2, $"{Energy(closed, 0, 4000)} against {Energy(open, 0, 4000)}");
        // the controller follows the song: a sweep from 0 to 127 over the bar is open at the start and closed at the end
        short[] sweep = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(74, "auto(1:0, 2:127)")]);
        Assert.Equal(open[..100], sweep[..100]);
        Assert.NotEqual(closed[..4000], sweep[..4000]);
        int late = Rate - 6000;
        Assert.True(Energy(sweep, late, late + 4000) < Energy(open, late, late + 4000));
        Assert.True(Energy(sweep, late, late + 4000) > Energy(closed, late, late + 4000));
        // the value a region gives a controller the clip does not write
        short[] given = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " set_cc74=127"));
        Assert.Equal(closed, given);
        Assert.Equal(open, await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region)));
    }

    [Fact]
    public async Task A_controller_of_the_clip_moves_the_level_of_an_sfz_region_and_a_group_line_of_loop_and_envelope_does_not_stop_it()
    {
        string[] lines =
        [
            "<group> loop_mode=loop_continuous loop_start=100 loop_end=200",
            "<group> volume=-30 volume_oncc1=30 volume_curvecc1=4",
            "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60",
        ];
        string region = string.Join(Environment.NewLine, lines);
        string[] variants =
        [
            "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 volume=-24 volume_oncc1=24",
            "<group> volume=-24 volume_oncc1=24" + Environment.NewLine + "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60",
        ];
        foreach (string variant in variants)
        {
            short[] a0 = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(variant), [Control(1, "0")]);
            short[] a1 = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(variant), [Control(1, "127")]);
            Assert.True(Energy(a1, 0, 4000) > Energy(a0, 0, 4000) * 4, variant + ": " + Energy(a1, 0, 4000) + " against " + Energy(a0, 0, 4000));
        }

        short[] low = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(1, "0")]);
        short[] high = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(1, "127")]);
        Assert.True(Energy(high, 0, 4000) > Energy(low, 0, 4000) * 4, $"{Energy(high, 0, 4000)} against {Energy(low, 0, 4000)}");
    }

    [Fact]
    public async Task The_volume_of_an_sfz_region_and_its_controllers_add_in_decibels_without_a_cap_at_twelve()
    {
        const string head = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60";
        short[] plain = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head));
        short[] low = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head + " volume=-30 volume_oncc1=30"), [Control(1, "0")]);
        short[] high = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head + " volume=-30 volume_oncc1=30"), [Control(1, "127")]);
        double dbLow = 10 * Math.Log10(Energy(low, 0, 4000) / Energy(plain, 0, 4000)), dbHigh = 10 * Math.Log10(Energy(high, 0, 4000) / Energy(plain, 0, 4000));
        Assert.InRange(dbLow, -30.5, -29.5);
        Assert.InRange(dbHigh, -0.5, 0.5);
    }

    [Fact]
    public async Task Ampeg_vel2attack_lengthens_the_attack_of_a_hard_note_by_the_given_seconds()
    {
        const string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 ampeg_attack=0 ampeg_vel2attack=0.2";
        const string plainRegion = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 ampeg_attack=0";
        short[] plain = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(plainRegion));
        short[] soft = await Render(UseSfz, 1, 60, 1, string.Empty, null, Sfz(region));
        short[] hard = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region));
        short[] explicitly = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz("<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 ampeg_attack=0.2"));
        Assert.Equal(explicitly, hard);
        Assert.True(Energy(hard, 0, 800) < 0.2 * Energy(plain, 0, 800), "a hard note rises slowly");
        short[] softPlain = await Render(UseSfz, 1, 60, 1, string.Empty, null, Sfz(plainRegion));
        Assert.True(Energy(soft, 0, 800) > 0.5 * Energy(softPlain, 0, 800), "a soft note is almost as quick as without the opcode");
    }

    [Fact]
    public async Task Ampeg_start_lets_the_attack_of_an_sfz_region_begin_above_silence_and_a_controller_moves_it()
    {
        const string head = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 ampeg_attack=0.2 ";
        short[] zero = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head));
        short[] half = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head + "ampeg_start=50"));
        short[] moved = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(head + "ampeg_start_oncc1=100"), [Control(1, "127")]);
        Assert.True(Energy(half, 0, 400) > 4 * Energy(zero, 0, 400));
        Assert.True(Energy(moved, 0, 400) > 2 * Energy(half, 0, 400));
    }

    [Fact]
    public async Task A_controller_of_the_clip_moves_the_attack_of_the_amplifier_envelope_of_an_sfz_region_at_the_start_of_the_note()
    {
        string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60 ampeg_attack=0 ampeg_attack_oncc1=0.5";
        short[] quick = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(1, "0")]);
        short[] slow = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(1, "127")]);
        Assert.True(Energy(slow, 0, 1000) < Energy(quick, 0, 1000) / 10, "a half second of attack is nearly silent at the start");
        Assert.True(Energy(slow, 3000, 4000) > Energy(slow, 0, 1000));
        // the value of the controller at the start of the note counts, not a later one: a sweep that is 0 at the start gives the quick attack
        short[] sweep = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region), [Control(1, "auto(1:0, 2:127)")]);
        Assert.Equal(quick[..200], sweep[..200]);
        short[] given = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " set_cc1=127"));
        Assert.Equal(slow, given);
    }

    [Fact]
    public async Task An_sfz_region_with_a_cutoff_a_pitch_envelope_or_an_lfo_changes_its_sound_and_one_without_them_does_not()
    {
        const string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60";
        short[] plain = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region));
        short[] same = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " fil_type=lpf_2p"));
        Assert.Equal(plain, same);   // a filter type without a cutoff is no filter
        short[] dull = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " fil_type=lpf_2p cutoff=300"));
        Assert.True(Energy(dull, 0, 4000) < Energy(plain, 0, 4000) / 2);
        short[] bent = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " pitcheg_depth=1200 pitcheg_attack=0 pitcheg_decay=0 pitcheg_sustain=100"));
        Assert.NotEqual(plain[..4000], bent[..4000]);
        short[] wobble = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " amplfo_freq=6 amplfo_depth=12"));
        Assert.NotEqual(plain[..4000], wobble[..4000]);
        short[] slow = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region + " ampeg_attack=0.5"));
        Assert.True(Energy(slow, 0, 1000) < Energy(plain, 0, 1000) / 10);
    }

    [Fact]
    public async Task An_sfz_amp_veltrack_and_velocity_curve_set_the_level_by_velocity()
    {
        const string region = "<region> sample=hit.wav lokey=60 hikey=60 pitch_keycenter=60";
        short[] plain = await Render(UseSfz, 1, 60, 64, string.Empty, null, Sfz(region));
        short[] flat = await Render(UseSfz, 1, 60, 64, string.Empty, null, Sfz(region + " amp_veltrack=0"));
        short[] loud = await Render(UseSfz, 1, 60, 127, string.Empty, null, Sfz(region));
        Assert.True(Energy(flat, 0, 4000) > Energy(plain, 0, 4000) * 2);
        for (int i = 0; i < 4000; i += 17) Assert.InRange(flat[i], loud[i] - 3, loud[i] + 3);
        short[] curve = await Render(UseSfz, 1, 60, 64, string.Empty, null, Sfz(region + " amp_velcurve_1=0 amp_velcurve_127=0.5"));
        Assert.True(Energy(curve, 0, 4000) < Energy(plain, 0, 4000));
    }
}
