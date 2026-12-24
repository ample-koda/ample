using System.Globalization;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The options of synth and sampler for what a new note does to the one before it, the loop of a held key, a fade and a tuning, through the renderers. The rules
/// themselves are in the shared table of VoiceRulesTests.
/// </summary>
public sealed class VoiceOptionBlockTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;   // 4 beats at 120
    private const int Beat = Rate / 2;

    private static readonly string Nineteen = "! 19.scl\n!\nnineteen\n 19\n!\n"
        + string.Concat(Enumerable.Range(1, 19).Select(i => " " + (1200.0 * i / 19).ToString("F6", CultureInfo.InvariantCulture) + "\n"));

    // two bars of a level of 1000: the level of the take is a thousand times the number of notes that sound
    private static readonly short[] Level = [.. Enumerable.Repeat((short)1000, 2 * Bar)];

    private static object Note(double beat, double beats, int pitch = 60, int channel = 0) =>
        new { bar = 1 + (int)(beat / 4), beat = beat % 4, beats, pitch, velocity = 127, channel };

    private static BlockNode Block(string type, string body)
    {
        string text = "composition \"x\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\n"
            + $"{type} lead {{\n  from m.notes -> notes\n{(type == "sampler" ? "  file hit.wav\n" : string.Empty)}{body}}}\n\nmaster out {{\n  from lead.audio -> audio\n}}\n";
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "lead");
    }

    private static async Task<byte[]> Take(string type, string body, short[] sample, params object[] notes)
    {
        string root = Directory.CreateTempSubdirectory("ample-voice-options-").FullName;
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(sample, Rate));
            await File.WriteAllTextAsync(Path.Combine(root, "19.scl"), Nineteen);
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
            RenderRequest request = new(Block(type, body), EngineRig.Spec.Templates[type], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == type);
            return (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static async Task<short[]> Sampler(string body, short[] sample, params object[] notes) => ChannelAudio.Decode(await Take("sampler", body, sample, notes)).Buffer.Left;

    // a note on channel 0, the same key again there a beat later, and between them one on channel 1
    private static object[] Three => [Note(0, 1), Note(1, 1), Note(1.5, 1, channel: 1)];

    [Theory, Trait("Tracker", "FN-07")]
    [InlineData("", 1000, 2000, 3000, 3000)]
    [InlineData("  voice { new-note cut }\n", 1000, 1000, 2000, 2000)]
    [InlineData("  voice { duplicate note }\n", 1000, 1000, 2000, 2000)]
    [InlineData("  voice { duplicate sample  duplicate-action fade  fade-out 500 ms }\n", 1000, 1750, 2500, 2000)]
    [InlineData("  voice { new-note fade  fade-out 500 ms }\n", 1000, 1750, 2500, 2000)]
    [InlineData("  voice { new-note off }\n  amp { release 500 ms  release-curve linear }\n", 1000, 1750, 2500, 2000)]
    public async Task A_new_note_ends_the_one_before_it_on_its_own_channel(string body, int before, int soonAfter, int withTheOther, int late)
    {
        // a one-shot of two seconds; half a second is 4,000 frames, so a quarter of the fade is over after 1,000
        short[] take = await Sampler(body, Level[..(2 * Rate)], Three);
        Assert.Equal(before, take[Beat - 1]);
        Assert.InRange(take[Beat + 1000], soonAfter - 2, soonAfter + 2);
        Assert.InRange(take[Beat + 2000], withTheOther - 2, withTheOther + 2);
        Assert.Equal(late, take[(2 * Beat) + 100]);
    }

    [Fact, Trait("Tracker", "FN-07")]
    public async Task A_cut_falls_silent_in_three_milliseconds_and_notes_that_start_together_all_sound()
    {
        short[] take = await Sampler("  voice { new-note cut }\n", Level, Note(0, 4), Note(0, 4, 64), Note(1, 1));
        Assert.Equal(2000, take[Beat - 1]);
        Assert.InRange(take[Beat + 12], 1500, 2500);   // halfway the 24 frames of the cut: two notes at half their level and the new one
        Assert.Equal(1000, take[Beat + 24]);
    }

    [Fact, Trait("Tracker", "FN-06")]
    public async Task A_held_key_repeats_the_first_loop_and_the_second_one_after_it_is_let_go()
    {
        short[] ramp = [.. Enumerable.Range(0, Rate / 2).Select(i => (short)i)];   // half a second: the value is the place
        const string Loops = "  mode hold\n  amp { release 4000 ms  release-curve linear }\n  sustain-loop { mode forward  start 100 ms  end 200 ms }\n";
        short[] both = await Sampler(Loops + "  loop { mode forward  start 300 ms  end 400 ms }\n", ramp, Note(0, 2));
        for (int i = 0; i < 2 * Beat; i++) Assert.Equal(i < 1600 ? i : 800 + ((i - 1600) % 800), both[i]);

        // let go at place 800; 1,600 frames on it is at 2,400, where the second loop starts: 2,400 to 3,200 from there
        double Release(int frame) => 1 - ((frame - (2.0 * Beat)) / (4 * Rate));
        foreach (int at in new[] { 0, 800, 1599, 1600, 2300, 2399, 2400, 5000 })
        {
            int place = at < 1600 ? 800 + at : 2400 + ((at - 1600) % 800);
            Assert.InRange(both[(2 * Beat) + at], (place * Release((2 * Beat) + at)) - 2, (place * Release((2 * Beat) + at)) + 2);
        }

        // without a second loop the sample plays to its end: 3,200 frames are left
        short[] one = await Sampler(Loops, ramp, Note(0, 2));
        Assert.NotEqual(0, one[(2 * Beat) + 3190]);
        Assert.All(one[((2 * Beat) + 3200)..], s => Assert.Equal(0, s));
    }

    private static int Turns(ReadOnlySpan<short> take)
    {
        int turns = 0;
        for (int i = 1; i < take.Length; i++) if (take[i - 1] < 0 && take[i] >= 0) turns++;
        return turns;
    }

    [Theory, Trait("Tracker", "FN-08")]
    [InlineData("sampler", "  play { }\n", 400.0)]
    [InlineData("synth", "  osc 1 { wave sine }\n", 261.6255653)]
    public async Task A_scale_of_nineteen_steps_moves_the_keys(string type, string body, double middle)
    {
        short[] sine = [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)(12000 * Math.Sin(2 * Math.PI * 400 * i / Rate)))];
        const string Tuned = "  voice { tuning 19.scl }\n";
        foreach ((int key, double steps) in new[] { (60, 0.0), (61, 1.0), (79, 19.0), (41, -19.0) })
        {
            StereoBuffer take = ChannelAudio.Decode(await Take(type, body + Tuned, sine, Note(0, 2, key))).Buffer;
            // a second is not left of the sample when it plays an octave up, so half a second is looked at
            Assert.InRange(Turns(take.Left.AsSpan(0, Rate / 2)), (middle * Math.Pow(2, steps / 19) / 2) - 1.5, (middle * Math.Pow(2, steps / 19) / 2) + 1.5);
        }
    }

    [Theory, Trait("Tracker", "FN-08")]
    [InlineData("sampler", "  play { }\n")]
    [InlineData("synth", "  osc 1 { wave saw }\n")]
    public async Task A_bad_line_in_a_scale_and_a_missing_scale_stop_the_build(string type, string body)
    {
        AmpleException gone = await Assert.ThrowsAsync<AmpleException>(() => Take(type, body + "  voice { tuning none.scl }\n", Level, Note(0, 1)));
        Assert.Contains("none.scl", gone.Message, StringComparison.Ordinal);
        AmpleException bad = await Assert.ThrowsAsync<AmpleException>(() => Take(type, body + "  voice { tuning hit.wav }\n", Level, Note(0, 1)));
        Assert.Contains("hit.wav", bad.Message, StringComparison.Ordinal);
    }

    [Theory, Trait("Tracker", "FN-09")]
    [InlineData("sampler", "  play { }\n  amp { release 50 ms }\n")]
    [InlineData("sampler", "  mode hold\n  loop { mode forward  start 100 ms  end 200 ms }\n")]
    [InlineData("synth", "  osc 1 { wave saw }\n  amp { release 80 ms }\n")]
    public async Task The_defaults_written_out_change_no_byte(string type, string body)
    {
        string written = "  voice { new-note continue  duplicate off  duplicate-action cut  fade-out 0 ms  tuning \"\"  tuning-root 60 }\n"
            + (type == "sampler" ? "  sustain-loop { mode off  start 0 ms  end 0 ms }\n" : string.Empty);
        short[] sample = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 6))];
        object[] notes = [Note(0, 1.5), Note(1, 2, 64), Note(1, 1), Note(4.5, 0.5, 67, 1)];
        Assert.Equal(await Take(type, body, sample, notes), await Take(type, body + written, sample, notes));
    }

    [Fact, Trait("Tracker", "FN-07")]
    public async Task A_synth_note_that_is_cut_leaves_only_the_new_one()
    {
        // the same two notes, the first one cut by the second or ended by itself with a short release: from 100 ms after the second one they are the same sound
        const string Sine = "  osc 1 { wave sine }\n";
        short[] cut = ChannelAudio.Decode(await Take("synth", Sine + "  amp { release 900 ms }\n  voice { new-note cut }\n", Level, Note(0, 3, 57), Note(1, 1, 64))).Buffer.Left;
        short[] ended = ChannelAudio.Decode(await Take("synth", Sine + "  amp { release 5 ms }\n", Level, Note(0, 1, 57), Note(1, 1, 64))).Buffer.Left;
        short[] on = ChannelAudio.Decode(await Take("synth", Sine + "  amp { release 900 ms }\n", Level, Note(0, 3, 57), Note(1, 1, 64))).Buffer.Left;
        int from = Beat + (Rate / 10), to = 2 * Beat;
        for (int i = from; i < to; i++) Assert.InRange(cut[i] - ended[i], -1, 1);
        Assert.Contains(Enumerable.Range(from, to - from), i => Math.Abs(on[i] - ended[i]) > 1000);
    }

    [Theory, Trait("Tracker", "FN-07")]
    [InlineData("  voice { mode mono  new-note cut }\n")]
    [InlineData("  voice { mode legato  duplicate note }\n")]
    public void One_note_at_a_time_and_a_rule_for_more_is_refused(string voice)
    {
        string song = "composition \"x\" { ample 4  tempo 120 }\n\nsynth lead {\n  osc 1 { wave saw }\n" + voice + "}\n";
        Assert.Contains(Parser.Parse(song, EngineRig.Spec).Diagnostics, d => d.Code == "AMP7135" && d.Severity == Severity.Error);
    }
}
