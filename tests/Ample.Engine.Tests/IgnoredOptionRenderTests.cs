using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// An option that exists in its block but does nothing in the chosen configuration (owner decision, 2026-12-10) is a warning, not an error: the song builds and
/// renders exactly as it does without that line. The hash of the render with the line equals the hash of the render without it.
/// </summary>
public sealed class IgnoredOptionRenderTests
{
    private const int Rate = 44100;

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data));

    private static async Task<string> ReverbHash(string body)
    {
        short[] impulse = new short[Rate];
        impulse[0] = 10000;
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nreverb v {\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";
        BlockNode block = Parse(text).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["reverb"], Rate, Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(impulse, Rate) }, 1, Path.GetTempPath());
        return Hash((await BuiltInRenderers.All.First(r => r.BlockType == "reverb").RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "out").Data);
    }

    private static async Task<string> SpeechHash(string body)
    {
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nspeech v {\n  text \"hello there\"\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";
        BlockNode block = Parse(text).Blocks.Single(b => b.Name == "v");
        RenderRequest request = new(block, EngineRig.Spec.Templates["speech"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]>(), 1, Path.GetTempPath());
        return Hash((await BuiltInRenderers.All.First(r => r.BlockType == "speech").RenderAsync(request, CancellationToken.None)).Single().Data);
    }

    private static IReadOnlyList<Ample.Language.Diagnostic> Diagnostics(string text) => Parse(text).Diagnostics;

    private static string Speech(string body) =>
        "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nspeech v {\n  text \"hello there\"\n" + body + "}\n\nmaster out {\n  from v.audio -> audio\n}\n";

    private const string SynthTwo = "  osc 1 { wave saw  unison { voices 3  detune 12 } }\n  filter 1 { type lowpass  model ladder  cutoff 900 Hz  env-amount 40 % }\n"
        + "  env 1 { attack 5 ms  decay 200 ms  sustain 20 % }\n  lfo 1 { rate 4 Hz }\n  mod 1 { from lfo1  to filter1.cutoff  amount 20 % }\n";

    private static async Task<string> SynthHash(string body)
    {
        string text = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 2 {\n  chords Am F\n}\n\nsynth lead {\n  from m.notes -> notes\n"
            + SynthTwo + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        BlockNode block = Parse(text).Blocks.Single(b => b.Name == "lead");
        // two notes in bar 1: C4 on beat 0 and G4 on beat 2
        string json = "{\"notes\":[{\"bar\":1,\"beat\":0,\"beats\":1,\"pitch\":60,\"velocity\":100},"
            + "{\"bar\":1,\"beat\":2,\"beats\":1,\"pitch\":67,\"velocity\":90}]}";
        byte[] notes = System.Text.Encoding.UTF8.GetBytes(json);
        RenderRequest request = new(block, EngineRig.Spec.Templates["synth"], Rate, 2 * Rate, 1, 1, new HashSet<int> { 1 },
            new Dictionary<string, byte[]> { ["notes"] = notes }, 1, Path.GetTempPath());
        return Hash((await new SynthRenderer().RenderAsync(request, CancellationToken.None)).Single().Data);
    }

    [Fact]
    public async Task A_flat_1_x_synth_option_next_to_sections_renders_as_if_it_were_not_written()
    {
        Assert.Equal(await SynthHash(""), await SynthHash("  wave saw\n"));
    }

    [Theory]
    [InlineData("  engine humanico\n  brightness 3\n", "  engine humanico\n")]
    [InlineData("  engine retro\n  pause_scale 2\n", "  engine retro\n")]
    [InlineData("  engine humanico\n  voice slt\n", "  engine humanico\n")]
    public async Task A_flite_setting_next_to_another_engine_renders_as_if_it_were_not_written(string written, string without)
    {
        Assert.Equal(await SpeechHash(without), await SpeechHash(written));
    }

    [Theory]
    [InlineData("  engine retro\n  brightness 3\n", "brightness")]
    [InlineData("  engine humanico\n  pause_scale 2\n", "pause_scale")]
    public void A_flite_setting_next_to_another_engine_is_a_warning_and_not_an_error(string body, string option)
    {
        Ample.Language.Diagnostic d = Assert.Single(Diagnostics(Speech(body)), d => d.Code == "AMP2103");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains(option, d.Message, StringComparison.Ordinal);
        Assert.Contains("ignored", d.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("  engine humanico\n  brightness 3\n")]
    [InlineData("  engine retro\n  lexicon \"hello = HH AH0 L OW1\"\n")]
    public void A_flite_setting_next_to_another_engine_is_an_error_under_strict(string body)
    {
        IReadOnlyList<Ample.Language.Diagnostic> strict = Parser.Parse(Speech(body), EngineRig.Spec, new ParseOptions { ProjectStrict = true }).Diagnostics;
        Assert.Contains(strict, d => d.Code == "AMP2103" && d.Severity == Severity.Error);
    }

    [Fact]
    public void An_unknown_speech_option_is_still_an_error_and_not_an_ignored_warning()
    {
        IReadOnlyList<Ample.Language.Diagnostic> found = Diagnostics(Speech("  engine humanico\n  brightnes 3\n"));
        Assert.Contains(found, d => d.Severity == Severity.Error);
        Assert.DoesNotContain(found, d => d.Code == "AMP2103");
    }

    [Fact]
    public async Task A_flat_decay_next_to_a_room_section_renders_as_if_it_were_not_written()
    {
        string room = "  room { time 1 s }\n";
        Assert.Equal(await ReverbHash(room), await ReverbHash("  decay 60 %\n" + room));
    }

    [Fact]
    public void A_flat_decay_next_to_a_room_section_is_a_warning_and_under_strict_an_error()
    {
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nreverb v {\n  decay 60 %\n  room { time 1 s }\n}\n\nmaster out {\n  from v.audio -> audio\n}\n";
        Ample.Language.Diagnostic d = Assert.Single(Parse(song).Diagnostics, d => d.Code == "AMP2106");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.Contains(Parser.Parse(song, EngineRig.Spec, new ParseOptions { ProjectStrict = true }).Diagnostics, d => d.Code == "AMP2106" && d.Severity == Severity.Error);
    }

    [Fact]
    public void An_unknown_reverb_option_is_still_an_error()
    {
        string song = "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nreverb v {\n  decai 60 %\n  room { time 1 s }\n}\n\nmaster out {\n  from v.audio -> audio\n}\n";
        Assert.Contains(Parse(song).Diagnostics, d => d.Severity == Severity.Error);
    }
}
