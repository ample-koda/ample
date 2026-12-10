using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Sampler 2.0 stretched to a length in resample mode (`play { fit 1/2  reverse on }`), with the measured case of a 1143.8 ms sample stretched to
/// two beats at 136 BPM (882.35 ms): ratio 1.296, +4.49 semitones. A reversed part starts at its first (reversed) sample at the note start, and a held
/// note ends the sound at the note end.
/// </summary>
public sealed class SamplerStretchToLengthTests
{
    private const int Rate = 44100;
    private const int Bar = 77824;                     // 4 beats at 136 BPM: 44100 * 240 / 136 = 77823.5
    private const int Beat = Bar / 4;                  // 19456
    private const int Length = 50442;                  // 1143.8 ms at 44.1 kHz
    private const int Stretched = 38912;               // 2 beats: 882.35 ms

    // a 441 Hz sine (a period of 100 samples) that grows from a tenth to full level, so the reversed part is told from the part;
    // the phase offset keeps the first and the last sample away from 0
    private static readonly short[] Sample = [.. Enumerable.Range(0, Length).Select(i => (short)Math.Round((2000 + (18000.0 * i / Length)) * Math.Sin((2 * Math.PI * i / 100.0) + 0.5)))];

    private static string Song(string body) =>
        "composition \"x\" { ample 2  tempo 136  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\n"
        + "sampler lead {\n  from m.notes -> notes\n  file hit.wav\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static async Task<short[]> Render(string body, double beats)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-stretch-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(Sample, Rate));
            AmpleDocument doc;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(Song(body), EngineRig.Spec);
            BlockNode block = doc.Blocks.Single(b => b.Name == "lead");
            object[] notes = [new { bar = 1, beat = 0, beats, pitch = 60, velocity = 127 }];
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private static int LastSound(short[] take) => Array.FindLastIndex(take, v => v != 0);

    private static double Rms(short[] take, int from, int to) =>
        Math.Sqrt(take[from..to].Average(v => (double)v * v));

    // the frequency from the rising zero crossings of a stretch of the sound
    private static double Hz(short[] take, int from, int to)
    {
        int first = -1, last = -1, count = 0;
        for (int i = from + 1; i < to; i++)
        {
            if (take[i - 1] < 0 && take[i] >= 0)
            {
                if (first < 0) first = i;
                last = i;
                count++;
            }
        }

        return (count - 1) * (double)Rate / (last - first);
    }

    // play next to zones or an SFZ file: the zones play their own files whole, so play does nothing there; refused in ample 2, ample 1 reads it as before
    [Theory]
    [InlineData(2, "  play { reverse on }\n  zone 1 { file hit.wav }\n", true)]
    [InlineData(2, "  play { fit 1 bar }\n  sfz { file kit.sfz }\n", true)]
    [InlineData(1, "  play { reverse on }\n  zone 1 { file hit.wav }\n", false)]
    [InlineData(2, "  zone 1 { file hit.wav }\n", false)]
    [InlineData(2, "  play { reverse on }\n  slices { count 4 }\n", false)]
    public void Play_next_to_zones_is_refused_in_ample_2(int version, string body, bool refused)
    {
        string text = Song(body).Replace("ample 2", $"ample {version}", StringComparison.Ordinal);
        AmpleDocument doc;
        using (SyntaxGate.Use(SyntaxGate.Implemented)) doc = Parser.Parse(text, EngineRig.Spec);
        bool found = doc.Diagnostics.Any(d => d.Code == "AMP2106" && d.Message == SamplerVersions.PlayBesideZonesMessage);
        Assert.Equal(refused, found);
    }

    [Fact]
    public async Task A_sample_fitted_to_two_beats_lasts_two_beats_and_moves_up_by_the_ratio_of_the_lengths()
    {
        short[] take = await Render("  play { fit 1/2 }\n", 4);
        Assert.Equal(Stretched - 1, LastSound(take));
        double semitones = 12 * Math.Log2(Hz(take, 1000, Stretched - 1000) / 441);
        Assert.Equal(12 * Math.Log2(1143.8 / 882.35), semitones, 0.05);   // +4.49
        Assert.Equal(4.49, semitones, 0.05);
        Assert.Equal(take, await Render("  play { fit 882.358 ms }\n", 4));   // the same length in ms
    }

    [Fact]
    public async Task A_reversed_stretched_sample_starts_at_its_last_recorded_sample_at_the_note_start()
    {
        short[] take = await Render("  play { fit 1/2  reverse on }\n", 4);
        Assert.Equal(Sample[^1], take[0]);
        Assert.Equal(Stretched - 1, LastSound(take));
        // the loud end of the recording comes first
        Assert.True(Rms(take, 0, 1000) > 4 * Rms(take, Stretched - 1000, Stretched));
    }

    [Fact]
    public async Task A_held_note_shorter_than_the_stretch_ends_the_sound_at_the_note_end_and_a_oneshot_plays_to_the_stretch_length()
    {
        short[] held = await Render("  mode hold\n  play { fit 1/2  reverse on }\n  amp { release 0 ms }\n", 1);
        Assert.InRange(LastSound(held), Beat - 2, Beat + 2);
        Assert.Contains(held[(Beat - 200)..Beat], v => v != 0);
        short[] oneshot = await Render("  play { fit 1/2  reverse on }\n  amp { release 0 ms }\n", 1);
        Assert.Equal(Stretched - 1, LastSound(oneshot));
        // a held note longer than the stretch ends where the stretched part ends
        short[] longer = await Render("  mode hold\n  play { fit 1/2  reverse on }\n  amp { release 0 ms }\n", 4);
        Assert.Equal(Stretched - 1, LastSound(longer));
    }
}
