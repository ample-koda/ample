using System.Text;
using Ample.Audio.Engine;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>A plain synth and the synth with sections that the edit <c>synth.sections</c> makes of it, rendered side by side: how far the sound moves, in dB.</summary>
public sealed class SynthToSectionsTests(ITestOutputHelper output)
{
    private const int Rate = 44100, Bar = 2 * Rate;

    private static readonly byte[] Notes = Encoding.UTF8.GetBytes(
        "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":48,\"velocity\":100},"
        + "{\"bar\":1,\"beat\":1,\"beats\":1,\"pitch\":60,\"velocity\":80},{\"bar\":1,\"beat\":2,\"beats\":1,\"pitch\":72,\"velocity\":110}]}");

    private static string Song(string body) =>
        "composition \"x\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\nsynth lead {\n  from m.notes -> notes\n"
            + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static async Task<double[]> Heard(string text)
    {
        AmpleDocument doc = EngineRig.Parse(text);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, Bar, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = Notes }, 1, Path.GetTempPath());
        byte[] take = (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        // the plain synth writes one channel while no note has a pan, the one with sections two
        return BitConverter.ToInt16(take, 22) == 2 ? [.. StereoWav.Decode(take).Buffer.Left.Select(s => (double)s)] : [.. Wav.Decode(take).Samples.Select(s => (double)s)];
    }

    private static double Db(IEnumerable<double> samples) => 20 * Math.Log10(Math.Max(1e-9, Math.Sqrt(samples.Average(s => s * s)) / 32768));

    [Fact]
    public async Task The_level_stays_and_the_difference_is_printed_for_every_wave()
    {
        // the noise is printed only: it becomes another noise, which the question before the change says
        List<string> far = [];
        foreach (string wave in new[] { "saw", "square", "triangle", "sine", "noise" })
        {
            foreach (string more in new[] { "  cutoff 20000 Hz\n", "  cutoff 2000 Hz\n", "  cutoff 8000 Hz\n  detune 12\n" })
            {
                string plain = Song($"  wave {wave}\n{more}");
                SongEditResult made = SongEdits.Run(plain, System.Text.Json.JsonSerializer.SerializeToElement(new { type = "synth.sections", block = "lead" }),
                    new SongEditContext(EngineRig.Spec, EngineRig.Parse, () => new ParseOptions()));
                Assert.Null(made.Error);
                double[] before = await Heard(plain), after = await Heard(made.Text!);
                Assert.Equal(before.Length, after.Length);
                double level = Db(after) - Db(before), rest = Db(before.Zip(after, (a, b) => a - b)) - Db(before);
                output.WriteLine($"{wave,-8} {more.Trim().Replace("\n  ", ", ", StringComparison.Ordinal),-28} level {level:+0.00;-0.00} dB, what differs {rest:0.0} dB against the sound");
                if (wave != "noise" && Math.Abs(level) > 1) far.Add($"{wave} {more.Trim()}: {level:0.00} dB");
            }
        }

        Assert.True(far.Count == 0, string.Join("; ", far));
    }
}
