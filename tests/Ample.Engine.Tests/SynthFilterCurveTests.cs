using System.Text;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Curves on the cutoff and resonance of a synth 2.0 filter: a curve that holds one value gives the bytes of that value.</summary>
public sealed class SynthFilterCurveTests
{
    private const int Rate = 16000;

    private static async Task<byte[]> Build(string filter)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\nsynth lead {\n  from m.notes -> notes\n"
            + "  osc 1 { wave saw }\n  filter 1 { type lowpass  " + filter + " }\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":3,\"pitch\":48,\"velocity\":100}]}");
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 1, Path.GetTempPath());
        return (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
    }

    [Fact]
    public async Task A_curve_that_holds_one_value_is_that_value_and_a_moving_one_is_not()
    {
        byte[] fixedValue = await Build("cutoff 800 Hz  resonance 30 %");
        Assert.Equal(fixedValue, await Build("cutoff auto(1:800, 2:800)  resonance auto(1:30, 2:30)"));
        Assert.NotEqual(fixedValue, await Build("cutoff auto(1:200, 2:4000)  resonance 30 %"));
        Assert.NotEqual(fixedValue, await Build("cutoff 800 Hz  resonance auto(1:0, 2:90)"));
    }
}
