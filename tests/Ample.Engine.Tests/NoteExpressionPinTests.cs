using System.Security.Cryptography;
using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The synth 2.0 plays every existing note mark (pan, fine, rel, cut, slide, port, tie) with the very bytes it gave before the marks x, y, pressure,
/// timbre and gain existed (ID07): a note that does not write them sounds as it always did.
/// </summary>
public sealed class NoteExpressionPinTests
{
    private const int Rate = 16000;

    private static readonly object[] Notes =
    [
        new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, pan = -40 },
        new { bar = 1, beat = 1, beats = 1, pitch = 64, velocity = 80, fine = 30, cut = 40, rel = 200 },
        new { bar = 1, beat = 2, beats = 1, pitch = 67, velocity = 90 },
        new { bar = 1, beat = 2.5, beats = 0.5, pitch = 72, velocity = 90, slide = true },
        new { bar = 1, beat = 3, beats = 1, pitch = 55, velocity = 70, port = 60, pan = 60 },
        new { bar = 2, beat = 0, beats = 1, pitch = 55, velocity = 70, tie = true },
    ];

    private static async Task<string> Digest(string synth, object[] notes) =>
        Convert.ToHexStringLower(SHA256.HashData(await RenderSynth(synth, notes)))[..16];

    internal static async Task<byte[]> RenderSynth(string synth, object[] notes)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am\n}\n\nsynth lead {\n  from m.notes -> notes\n"
            + synth + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        byte[] json = JsonSerializer.SerializeToUtf8Bytes(new { notes });
        RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["notes"] = json }, 1, Path.GetTempPath());
        return (await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data;
    }

    // a patch that reads the older mod sources (age, random, a controller, velocity, key) and the ones a note can write
    private static async Task<string> SamplerDigest(string body) =>
        Convert.ToHexStringLower(SHA256.HashData(await RenderSampler(body, Notes)))[..16];

    internal static async Task<byte[]> RenderSampler(string body, object[] notes, int rate = Rate)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-pin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            short[] sample = [.. Enumerable.Range(0, rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(sample, rate));
            string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am\n}\n\nsampler lead {\n"
                + "  from m.notes -> notes\n  file hit.wav\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
            using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
            AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
            Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
            RenderRequest request = new(doc.Blocks.Single(b => b.Name == "lead"), EngineRig.Spec.Templates["sampler"], rate, 2 * rate, 1, 2, new HashSet<int> { 1, 2 },
                new Dictionary<string, byte[]> { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) }, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return (await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    private const string Sources = Plain
        + "  lfo 1 { rate 3 Hz }\n  mod 1 { from age  to filter1.cutoff  amount 30 % }\n  mod 2 { from random  to osc1.pitch  amount 10 % }\n"
        + "  mod 3 { from cc1  to filter1.resonance  amount 40 % }\n  mod 4 { from key  to osc1.level  amount 20 % }\n  mod 5 { from lfo1  to filter1.cutoff  amount 20 % }\n"
        + "  mod 6 { from y  to osc1.pan  amount 50 % }\n  mod 7 { from pressure  to osc1.level  amount 50 % }\n";

    internal const string Plain = "  osc 1 { wave saw  unison { voices 2  detune 10 } }\n  filter 1 { type lowpass  cutoff 2000 Hz  resonance 20 % }\n";

    [Fact]
    public async Task Synth_two_plays_every_old_mark_with_the_bytes_it_always_gave() =>
        Assert.Equal("f786718dea8de97f", await Digest(Plain, Notes));

    [Fact]
    public async Task Synth_two_reads_age_random_and_controller_sources_with_the_bytes_it_always_gave() =>
        Assert.Equal("8dcde2836120794b", await Digest(Sources, Notes));

    [Fact]
    public async Task Sampler_two_plays_every_old_mark_and_the_mod_sources_with_the_bytes_it_always_gave() =>
        Assert.Equal("fd6462aa5183e6e2", await SamplerDigest(
            "  filter 1 { type lowpass  cutoff 1500 Hz  resonance 20 % }\n  lfo 1 { rate 3 Hz }\n  mod 1 { from age  to filter1.cutoff  amount 30 % }\n"
            + "  mod 2 { from random  to filter1.cutoff  amount 10 % }\n  mod 3 { from lfo1  to filter1.cutoff  amount 20 % }\n"
            + "  mod 4 { from x  to filter1.cutoff  amount 40 % }\n  mod 5 { from velocity  to filter1.cutoff  amount 20 % }\n"));

    [Fact]
    public async Task Synth_two_with_a_route_from_x_still_sounds_as_before_when_no_note_writes_x() =>
        Assert.Equal("f786718dea8de97f", await Digest(Plain + "  mod 1 { from x  to filter1.cutoff  amount 40 % }\n", Notes));
}
