using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>#2443: from ample 3 on a held bent note costs only what its hit can hear, so a part of many notes on a long sample fits; ample 2 keeps its budget.</summary>
public sealed class SamplerHeardBudgetTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;
    private const int Frames = 1 << 22;   // 524 s: 8 times that is 33.5 million frames a note, 9 notes pass the budget of 268 million

    private static async Task<short[]> Render(int ample, int notes, int frames)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-heard-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            short[] sound = new short[frames];
            for (int i = 0; i < sound.Length; i++) sound[i] = (short)(((i * 37 % 4000) - 2000) * 4);
            await File.WriteAllBytesAsync(Path.Combine(root, "long.wav"), Wav.Encode(sound, Rate));
            // two octaves up the whole note: the matrix bends, so every note is shaped (and reads its sample four times faster)
            string song = $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 7 }}\n\nsampler lead {{\n  file long.wav\n  mode hold\n"
                + "  amp { release 50 ms }\n  mod 1 { from constant  to amp.pitch  amount 100 % }\n}\n";
            BlockNode block;
            using (SyntaxGate.Use(SyntaxGate.Implemented)) block = Parser.Parse(song, EngineRig.Spec).Blocks.Single(b => b.Name == "lead");
            object[] played = [.. Enumerable.Range(0, notes).Select(k => new { bar = 1, beat = k * 4.0 / notes, beats = 4.0 / notes, pitch = 60, velocity = 100 })];
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = played }) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root) { AmpleVersion = ample };
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task Many_held_bent_notes_on_a_long_sample_fit_from_ample_3_on_and_ample_2_keeps_its_budget()
    {
        short[] three = await Render(3, 9, Frames);
        Assert.Contains(three, x => x != 0);
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => Render(2, 9, Frames));
        Assert.Equal("AMP5531", refused.DiagnosticCode);
    }

    [Fact]
    public async Task Where_both_fit_ample_2_and_ample_3_give_the_same_samples()
    {
        Assert.Equal(await Render(2, 6, 40_000), await Render(3, 6, 40_000));
    }
}
