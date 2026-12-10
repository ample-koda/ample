using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The synth block 2.0 (plan instrument-depth ID06): a block with sections is the voice engine; a block without sections is the 1.x synth, byte for byte.</summary>
public sealed class SynthTwoBlockTests
{
    private const int Rate = 16000;

    private static string Song(string body, string head = "synth lead") =>
        "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\n"
        + head + " {\n  from m.notes -> notes\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private const string Two = "  osc 1 { wave saw  unison { voices 3  detune 12 } }\n  filter 1 { type lowpass  model ladder  cutoff 900 Hz  env-amount 40 % }\n"
        + "  env 1 { attack 5 ms  decay 200 ms  sustain 20 % }\n  lfo 1 { rate 4 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static string[] Errors(string text) =>
        [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];

    private static string[] Warnings(string text) =>
        [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Warning).Select(d => d.Code)];

    [Fact]
    public void A_synth_with_sections_has_no_error_and_its_mistakes_are_named()
    {
        Assert.Empty(Errors(Song(Two)));
        Assert.Contains("AMP1125", Errors(Song("  osc 1 { wavee saw }\n")));
        Assert.Contains("AMP1124", Errors(Song(Two, "synth lead pinned@1.0")));
    }

    [Fact]
    public void A_synth_without_sections_is_the_1x_block()
    {
        Assert.Empty(Errors(Song("  wave saw\n  attack 5 ms\n  cutoff 900 Hz\n")));
        Assert.Equal(["AMP2106"], Warnings(Song(Two + "  wave saw\n")));
        Assert.Equal(["AMP2106"], Warnings(Song(Two + "  cutoff 900 Hz\n")));
        Assert.DoesNotContain("AMP2106", Errors(Song(Two + "  gain -3 dB\n")));
    }

    [Fact]
    public async Task A_synth_with_sections_builds_a_stereo_take_that_sounds_and_is_the_same_twice()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parse(Song(Two));
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode block = doc.Blocks.Single(b => b.Name == "lead");
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100},{\"bar\":1,\"beat\":2,\"beats\":1,\"pitch\":67,\"velocity\":90}]}");
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, new Dictionary<string,
            byte[]>
        { ["notes"] = notes }, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> a = await new SynthRenderer().RenderAsync(request, CancellationToken.None), b = await new SynthRenderer().RenderAsync(request, CancellationToken.None);
        Assert.Equal(a.Single().Data, b.Single().Data);
        StereoBuffer take = StereoWav.Decode(a.Single().Data).Buffer;
        Assert.Equal(2 * Rate, take.Left.Length);
        Assert.Contains(take.Left, s => Math.Abs(s) > 1000);
    }

    private const string Follower = "  osc 1 { wave saw }\n  filter 1 { type lowpass  model clean  cutoff 300 Hz }\n  mod 1 { from follow  to filter1.cutoff  amount 90 % }\n";

    private static async Task<short[]> RenderWithKey(short[]? key)
    {
        BlockNode block = Parse(Song(Follower)).Blocks.Single(b => b.Name == "lead");
        byte[] notes = Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":4,\"pitch\":48,\"velocity\":100}]}");
        Dictionary<string, byte[]> inputs = new() { ["notes"] = notes };
        if (key is not null) inputs["key"] = Wav.Encode(key, Rate);
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 }, inputs, 1, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await new SynthRenderer().RenderAsync(request, CancellationToken.None);
        return StereoWav.Decode(outputs.Single().Data).Buffer.Left;
    }

    [Fact]
    public async Task The_follow_source_reads_the_key_input_and_needs_it()
    {
        short[] loud = [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)(i % 2 == 0 ? 20000 : -20000))];
        short[] quiet = new short[2 * Rate];
        short[] withLoud = await RenderWithKey(loud), withQuiet = await RenderWithKey(quiet);
        Assert.NotEqual(withQuiet, withLoud);
        Assert.True(withLoud.Max(x => Math.Abs((int)x)) > withQuiet.Max(x => Math.Abs((int)x)), "a loud key opens the filter");
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => RenderWithKey(null));
        Assert.Equal("AMP5351", e.DiagnosticCode);
        Assert.Contains("key", e.Message, StringComparison.Ordinal);
    }
}
