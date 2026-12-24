using System.Text.Json;

namespace Ample.Tracker.Tests;

/// <summary>The sound itself against numbers that tools/tracker-oracle/sounds.py worked out apart: how a wave is read, where a loop goes, what a
/// pan, a glide, a filter and a built-in effect make of it, and how long a song rings on.</summary>
public class SoundTests
{
    private static readonly JsonElement[] Sounds = [.. Corpus.Json("sounds.json").List("sounds")];

    public static TheoryData<string> Names => [.. Sounds.Select(s => s.Str("name"))];

    [Theory]
    [MemberData(nameof(Names))]
    [Trait("Matrix", "KP-06 KP-07 KP-08 KP-09 KP-16 KP-19")]
    public void A_song_sounds_as_it_was_worked_out(string name)
    {
        JsonElement one = Sounds.First(s => s.Str("name") == name);
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(one, name), CaseFiles.Options(one));
        if (one.TryGetProperty("length", out JsonElement length)) Assert.Equal(length.GetInt64(), plan.LengthFrames);
        // test-pattern-ok: the case gives only a length, asserted above
        if (!one.TryGetProperty("sound", out JsonElement parts)) return;
        float[] sound = Songs.Whole(plan);
        foreach (JsonElement part in parts.EnumerateArray())
        {
            int from = part.Int("from");
            double near = part.GetProperty("near").GetDouble();
            Compare("left", 0);
            Compare("right", 1);

            void Compare(string side, int offset)
            {
                int i = from;
                foreach (JsonElement value in part.List(side))
                {
                    double wanted = value.GetDouble(), found = sound[(i * 2) + offset];
                    Assert.True(Math.Abs(found - wanted) <= near, $"{name}: {side} of frame {i} is {found:R}, not {wanted:R}");
                    i++;
                }
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KP-14")]
    public void An_FM_patch_of_one_sine_sounds_at_its_pitch_and_falls_silent()
    {
        // the first operator is as good as silent, the second is a sine that stays; A-5 is 440 Hz when C-5 is 261.625
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(
            "tracker 1\nformat mptm\nchannel 1 pan 128\nsample 1 opl 21 21 3F 00 F0 F0 0F 0F 00 00 01 00 rate 8363 volume 64\n"
            + "instrument 1 \"\" {\n  map C-0..B-9 = 1\n}\npattern 0 rows 2 {\n  0 1 A-5 01\n}\nsequence 1 { 0 } speed 50\n", "fm"), new TrackerPlayOptions { TailSeconds = 5 });
        float[] sound = Songs.Whole(plan);
        List<double> crossings = [];
        for (int i = 4410; i < 4410 + 44100; i++)
        {
            float before = sound[i * 2], now = sound[(i + 1) * 2];
            if (before < 0 && now >= 0) crossings.Add(i + (before / (double)(before - now)));
        }

        double hertz = 44100 * (crossings.Count - 1) / (crossings[^1] - crossings[0]);
        Assert.InRange(hertz, 439.8, 440.2);
        Assert.Equal(88200, plan.SongFrames);
        Assert.True(plan.Capabilities.UsesOpl);
        Assert.True(plan.LengthFrames > plan.SongFrames);
        // the fastest release is 64 samples of the chip, 57 of the 83 frames after the song: the last 30 are silent
        Assert.All(sound[^60..], x => Assert.InRange(x, -1e-4f, 1e-4f));
        for (int i = 0; i < sound.Length; i += 2) Assert.Equal(sound[i], sound[i + 1]);
    }

    private const string Fm = "opl 21 31 4F 00 F2 D2 52 73 00 00 0C 00 rate 22050 volume 64";

    [Fact]
    [Trait("Matrix", "KP-14")]
    public void An_FM_note_that_a_slide_takes_its_pitch_away_rings_on()
    {
        // the tick without a pitch does not reach the chip; the numbers are what libopenmpt 0.8.10 gives
        float[] sound = Heard($"tracker 1\nformat mptm\npitch-law it-amiga\nchannel 1 pan 128\nsample 1 {Fm}\nsample 2 file \"s/loop.wav\" rate 22050 volume 64 loop 0..64\n"
            + "pattern 0 rows 4 {\n  0 1 B-6 02\n  1 1 ... 01 ... F25\n}\nsequence 1 { 0 } speed 6\n");
        foreach ((int at, double wanted) in new[] { (6720, 0.100662), (7680, 0.087255), (9600, 0.065262), (11520, 0.048941) })
        {
            Assert.InRange(Loudness(sound, at), wanted - 1e-4, wanted + 1e-4);
        }
    }

    [Fact]
    [Trait("Matrix", "KP-14")]
    public void A_number_after_a_cut_FM_note_takes_the_sides_of_the_chip_away()
    {
        float[] sound = Heard($"tracker 1\nformat it\nchannel 1 pan 128\nsample 1 {Fm}\nsample 2 {Fm}\npattern 0 rows 8 {{\n  0 1 C-5 01\n  1 1 ^^^\n  2 1 ... 02\n}}\n"
            + "sequence 1 { 0 } speed 2\n");
        Assert.InRange(Loudness(sound, 2880), 0.067077 - 1e-4, 0.067077 + 1e-4);
        Assert.All(sound.Skip(4800 * 2), x => Assert.InRange(x, -1e-6f, 1e-6f));
    }

    private static float[] Heard(string text) => Songs.Whole(Songs.Plan(CaseFiles.Module(text, "an FM song"), new TrackerPlayOptions
    {
        SampleRate = 48000,
        Tail = TrackerTail.Cut,
        Interpolation = TrackerInterpolation.None,
    }));

    // How loud 960 frames of the left and the right side are together.
    private static double Loudness(float[] sound, int at) => Math.Sqrt(sound.Skip(at * 2).Take(960).Sum(x => (double)x * x) / 960);

    [Fact]
    [Trait("Matrix", "KP-14")]
    public void A_pitch_becomes_the_number_and_the_block_of_the_chip()
    {
        Assert.Equal(580 | (4 << 10), Foundations.OplVoice.NumberFor(440));
        Assert.Equal(0, Foundations.OplVoice.NumberFor(0));
        Assert.Equal(7, Foundations.OplVoice.NumberFor(6000) >> 10);
        Assert.Equal(1023 | (7 << 10), Foundations.OplVoice.NumberFor(100000));
    }

    [Fact]
    [Trait("Matrix", "KP-15")]
    public void A_step_of_the_Paula_chip_is_its_table()
    {
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(
            "tracker 1\nformat it\nchannel 1 pan 128\nsample 1 file \"s/step.wav\" rate 44100 volume 64\npattern 0 rows 1 {\n  0 1 C-5 01\n}\nsequence 1 { 0 } speed 1\n", "paula"),
            new TrackerPlayOptions { Tail = TrackerTail.Cut, Interpolation = TrackerInterpolation.Amiga1200, Ramping = TrackerRamping.Off });
        float[] sound = Songs.Whole(plan);
        Assert.True(plan.Capabilities.UsesPaula);

        // the chip is asked every 4 of its clocks, 20 times a frame, and 18,895 clocks of 44,100 frames are left over
        double level = 16384 / 32768.0 * 48 / 128 / 2;
        int age = 0;
        for (int frame = 0; frame < 200; frame++)
        {
            if (frame >= 8)
            {
                age += 80 + (int)((frame + 1) * 18895L / 44100 - frame * 18895L / 44100);
                double wanted = age >= Playing.PaulaTables.Length ? level : level * (1 - Playing.PaulaTables.A1200[age] / 131072.0);
                Assert.InRange(sound[frame * 2], wanted - 1e-6, wanted + 1e-6);
            }
            else Assert.Equal(0, sound[frame * 2]);
        }
    }

    public static TheoryData<string, string> Effects => new()
    {
        { "chorus", "44584D4F EFE6629C" }, { "compressor", "44584D4F EF011F79" }, { "distortion", "44584D4F EF114C90" },
        { "echo", "44584D4F EF3E932C" }, { "flanger", "44584D4F EFCA3D92" }, { "gargle", "44584D4F DAFD8210" },
        { "reverb", "44584D4F EF985E71" }, { "waves reverb", "44584D4F 87FC0268" }, { "digibooster", "304D4244 6F686345" },
    };

    [Theory]
    [MemberData(nameof(Effects))]
    [Trait("Matrix", "KP-16")]
    public void Every_built_in_effect_changes_the_sound_and_stays_finite(string name, string id)
    {
        string head = "tracker 1\nformat it\nchannel 1 pan 60 plugin 1\nsample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\n";
        string tail = "pattern 0 rows 16 {\n  0 1 C-5 01\n  8 1 ^^^\n}\nsequence 1 { 0 } speed 6\n";
        TrackerPlayOptions cut = new() { Tail = TrackerTail.Cut };
        float[] plain = Songs.Whole(Songs.Plan(CaseFiles.Module(head + tail, name), cut));
        TrackerPlan plan = Songs.Plan(CaseFiles.Module(head + $"plugin 1 \"{name}\" {{\n  id {id}\n}}\n" + tail, name), cut);
        float[] sound = Songs.Whole(plan), other = Songs.Whole(Songs.Plan(CaseFiles.Module(
            head + $"plugin 1 \"{name}\" {{\n  id {id}\n  values 0.4 0.6 0.3 0.7 0.35\n}}\n" + tail, name), cut));
        Assert.True(plan.Capabilities.UsesBuiltInPlugins);
        Assert.All(sound, x => Assert.InRange(x, -8f, 8f));
        Assert.All(other, x => Assert.InRange(x, -8f, 8f));
        Assert.False(plain.AsSpan().SequenceEqual(sound), $"{name} does nothing");
        Assert.False(other.AsSpan().SequenceEqual(sound), $"the parameters of {name} do nothing");
        Songs.Same(sound, Songs.Whole(plan, 77), name);
    }

    [Fact]
    [Trait("Matrix", "KP-20")]
    public void A_song_that_starts_later_sounds_as_the_whole_song_does_from_there()
    {
        // at order 2 every channel strikes a new note, and the tempo and the volume of the song come from order 0
        TrackerModule module = CaseFiles.Module(
            "tracker 1\nformat it\nchannel 1 pan 40\nchannel 2 pan 200\nsample 1 file \"s/loop.wav\" rate 8363 volume 64 loop 0..64\npattern 0 rows 8 {\n"
            + "  0 1 C-5 01 ... T90 | 2 E-5 01 ... V50\n}\npattern 1 rows 8 {\n  0 1 ^^^ | 2 ^^^\n}\npattern 2 rows 8 {\n  0 1 G-5 01 | 2 D-4 01 v40 H48\n}\nsequence 1 { 0 1 2 } speed 4\n", "later");
        // at 57,600 frames a second a tick of 144 BPM is 1,000 frames, so no part of a frame is left over at order 2
        TrackerPlayOptions all = new() { Tail = TrackerTail.Cut, SampleRate = 57600 };
        TrackerPlan whole = Songs.Plan(module, all), later = Songs.Plan(module, all with { StartOrder = 2 });
        long from = TrackerTimeline.Rows(whole, CancellationToken.None).First(r => r.Order == 2).Frame;
        Assert.Equal(64000, from);
        Assert.Equal(whole.LengthFrames - from, later.LengthFrames);
        Songs.Same(Songs.Whole(whole).AsSpan((int)from * 2), Songs.Whole(later), "from order 2");
    }
}
