using System.Globalization;
using System.Text;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>A test that runs only when AMPLE_SYNTH2_AB names a folder (it writes the A/B there).</summary>
public sealed class SynthTwoAbFactAttribute : FactAttribute
{
    /// <summary>Initializes a new instance of the <see cref="SynthTwoAbFactAttribute"/> class.</summary>
    public SynthTwoAbFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPLE_SYNTH2_AB"))) Skip = "A/B for the PR: set AMPLE_SYNTH2_AB to a folder";
    }
}

/// <summary>
/// The A/B of the float twin of a synth 2.0 (ample 2 with takes float), written only when AMPLE_SYNTH2_AB names a folder: A is the float take that played until
/// now (a turned cutoff is not heard until the next build), B the twin while the cutoff turns, a new twin taking over every quarter second.
/// </summary>
public sealed class SynthTwoFloatKnobDemo
{
    private const int Rate = 44100;
    private const int Bar = 2 * Rate;   // 4 beats at 120
    private const int Bars = 8;

    private static BlockNode Block(int cutoff)
    {
        string song = "composition \"ab\" { ample 2  takes float  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 8 {\n  chords Am\n}\n\n"
            + "synth lead {\n  from m.notes -> notes\n  osc 1 { wave saw  unison { voices 3  detune 14  spread 70 } }\n  osc 2 { wave square  octave -1  level -10 dB }\n"
            + "  filter 1 { type lowpass  model ladder  cutoff " + cutoff.ToString(CultureInfo.InvariantCulture) + " Hz  resonance 35 % }\n"
            + "  amp { attack 3 ms  release 120 ms }\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return doc.Blocks.Single(b => b.Name == "lead");
    }

    // an arpeggio of eighths over A minor, two octaves
    private static readonly int[] Arpeggio = [45, 52, 57, 60, 64, 69, 64, 60];

    private static readonly byte[] Notes = Encoding.UTF8.GetBytes("{\"notes\":[" + string.Join(',', Enumerable.Range(0, Bars * 8).Select(i =>
        FormattableString.Invariant(
            $"{{\"bar\":{1 + (i / 8)},\"beat\":{(i % 8) * 0.5},\"beats\":0.4,\"pitch\":{Arpeggio[i % 8]},\"velocity\":{90 + (i % 3 * 12)}}}"))) + "]}");

    private static IRetunableInstrument Twin(int cutoff) =>
        (IRetunableInstrument)(StreamingInstruments.Create(Block(cutoff), EngineRig.Spec.Templates["synth"], Notes,
            new StreamTiming(1, Bar, Rate, Rate, AmpleVersion: 2, FloatTakes: true), Bars, 9, Path.GetTempPath()) ?? throw new InvalidOperationException("no twin"));

    [SynthTwoAbFact]
    public async Task Write_the_A_B_of_a_cutoff_turned_while_it_plays()
    {
        string folder = Environment.GetEnvironmentVariable("AMPLE_SYNTH2_AB")!;   // set: SynthTwoAbFact skips the test otherwise
        RenderRequest request = new(Block(500), EngineRig.Spec.Templates["synth"], Rate, Bar, 1, Bars, Enumerable.Range(1, Bars).ToHashSet(),
            new Dictionary<string, byte[]> { ["notes"] = Notes }, 9, Path.GetTempPath())
        {
            BeatsPerBar = 4,
            AmpleVersion = 2,
            FloatTakes = true,
        };
        (float[] left, float[] right, _, _) = FloatTake.Decode((await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data);
        Write(Path.Combine(folder, "a-take.wav"), left, right);

        // B: the cutoff goes from 500 Hz up to 6 kHz and back, a new twin every quarter second takes over (the notes that sound go on)
        int step = Rate / 4, steps = left.Length / step;
        float[] l = new float[left.Length], r = new float[left.Length], buffer = new float[2 * step];
        IRetunableInstrument playing = Twin(500);
        for (int k = 0; k * step < left.Length; k++)
        {
            if (k > 0)
            {
                double phase = Math.Sin(Math.PI * k / steps);
                IRetunableInstrument next = Twin((int)(500 * Math.Pow(12, phase)));
                Assert.True(next.TakeOver(playing));
                playing = next;
            }

            int n = Math.Min(step, left.Length - (k * step));
            ((IFloatInstrument)playing).RenderFloat(buffer, n, 2);
            for (int i = 0; i < n; i++)
            {
                l[(k * step) + i] = buffer[2 * i];
                r[(k * step) + i] = buffer[(2 * i) + 1];
            }
        }

        Write(Path.Combine(folder, "b-live-knob.wav"), l, r);
    }

    private static void Write(string path, float[] left, float[] right) =>
        File.WriteAllBytes(path, StereoWav.Encode(new StereoBuffer([.. left.Select(FloatTake.Round)], [.. right.Select(FloatTake.Round)]), Rate));
}
