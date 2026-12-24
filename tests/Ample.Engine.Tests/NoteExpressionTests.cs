using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The marks x, y, pressure, timbre and gain of a note (ID07): what they do in the synth 2.0 and the sampler 2.0.</summary>
public sealed class NoteExpressionTests
{
    private static object Note(object? extra = null) => extra ?? new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100 };

    private static long Energy(byte[] wav) => Wav.Decode(wav).Samples.Sum(x => Math.Abs((long)x));

    [Theory]
    [InlineData("from x  to filter1.cutoff  amount 80 %")]
    [InlineData("from y  to filter1.cutoff  amount 80 %")]
    [InlineData("from pressure  to filter1.cutoff  amount 80 %")]
    [InlineData("from timbre  to filter1.cutoff  amount 80 %")]
    public async Task Synth_two_routes_a_written_mark_to_a_destination(string route)
    {
        string patch = NoteExpressionPinTests.Plain + "  mod 1 { " + route + " }\n";
        byte[] plain = await NoteExpressionPinTests.RenderSynth(patch, [Note()]);
        object[] written = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, x = 100, y = 100, pressure = 100, timbre = 100 }];
        Assert.NotEqual(plain, await NoteExpressionPinTests.RenderSynth(patch, written));
        object[] middle = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, timbre = 50 }];
        Assert.Equal(plain, await NoteExpressionPinTests.RenderSynth(patch, middle));
    }

    [Fact]
    public async Task Synth_two_note_gain_scales_the_note_and_zero_changes_nothing()
    {
        byte[] plain = await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, [Note()]);
        object[] quieter = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, gain = -60 }];
        byte[] six = await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, quieter);
        double ratio = Energy(six) / (double)Energy(plain);
        Assert.InRange(ratio, 0.49, 0.51);
        object[] zero = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, gain = 0 }];
        Assert.Equal(plain, await NoteExpressionPinTests.RenderSynth(NoteExpressionPinTests.Plain, zero));
    }

    [Fact]
    public async Task Sampler_two_routes_the_marks_and_scales_the_note_by_its_gain()
    {
        const string body = "  filter 1 { type lowpass  cutoff 1500 Hz }\n  mod 1 { from x  to filter1.cutoff  amount 80 % }\n  mod 2 { from timbre  to filter1.cutoff  amount 40 % }\n";
        byte[] plain = await NoteExpressionPinTests.RenderSampler(body, [Note()]);
        Assert.NotEqual(plain, await NoteExpressionPinTests.RenderSampler(body, [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, x = 100 }]));
        Assert.NotEqual(plain, await NoteExpressionPinTests.RenderSampler(body, [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, timbre = 0 }]));
        Assert.Equal(plain, await NoteExpressionPinTests.RenderSampler(body, [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, x = 0, timbre = 50, gain = 0 }]));
        byte[] quieter = await NoteExpressionPinTests.RenderSampler(body, [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100, gain = -60 }]);
        Assert.InRange(Energy(quieter) / (double)Energy(plain), 0.49, 0.51);
    }

    [Fact]
    public async Task Sampler_two_gives_the_samples_of_the_corpus_the_browser_twin_made()
    {
        using JsonDocument doc = Corpus();
        int rate = doc.RootElement.GetProperty("rate").GetInt32();
        foreach (JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            object[] notes = [.. c.GetProperty("notes").EnumerateArray().Select(n => (object)n.Clone())];
            byte[] audio = await NoteExpressionPinTests.RenderSampler(c.GetProperty("body").GetString()!, notes, rate);
            (StereoBuffer stereo, _) = ChannelAudio.Decode(audio);
            int[] at = [.. c.GetProperty("at").EnumerateArray().Select(a => a.GetInt32())];
            double[] left = [.. c.GetProperty("left").EnumerateArray().Select(a => a.GetDouble())], right = [.. c.GetProperty("right").EnumerateArray().Select(a => a.GetDouble())];
            string id = c.GetProperty("id").GetString()!;
            for (int k = 0; k < at.Length; k++)
            {
                Assert.True(Math.Abs((stereo.Left[at[k]] / 32768.0) - left[k]) <= 2.0 / 32768, $"{id}: left at {at[k]}: {stereo.Left[at[k]] / 32768.0} against {left[k]}");
                Assert.True(Math.Abs((stereo.Right[at[k]] / 32768.0) - right[k]) <= 2.0 / 32768, $"{id}: right at {at[k]}");
            }
        }
    }

    private static JsonDocument Corpus()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "voice-sampler", "cases.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file));
        }

        throw new DirectoryNotFoundException("spec-tests/voice-sampler/cases.json not found");
    }

    private static async Task<string> BuiltMaster(string marks)
    {
        string song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  notes \"1:0:2:60:100" + marks + " 1:2:2:64:100\"\n}\n\n"
            + "synth lead {\n  from m.notes -> notes\n  osc 1 { wave saw }\n  filter 1 { type lowpass  cutoff 800 Hz  resonance 20 % }\n"
            + "  mod 1 { from x  to filter1.cutoff  amount 80 % }\n  mod 2 { from timbre  to filter1.resonance  amount 40 % }\n}\n\nmaster out {\n  from lead.audio -> audio\n}\n";
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec);
        Assert.True(!doc.Diagnostics.Any(d => d.Severity == Severity.Error), string.Join(" | ", doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message)));
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.All(report.Blocks, b => Assert.Equal("rendered", b.Status));
        return rig.MasterSha(report);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_song_with_the_marks_and_curves_in_its_notes_builds_with_them_and_defaults_change_nothing()
    {
        string plain = await BuiltMaster(string.Empty);
        Assert.Equal(plain, await BuiltMaster(";x=0;y=0;pressure=0;timbre=50;gain=0"));
        Assert.NotEqual(plain, await BuiltMaster(";x=100"));
        Assert.NotEqual(plain, await BuiltMaster(";timbre=0"));
        Assert.NotEqual(plain, await BuiltMaster(";gain=-60"));
        string curve = await BuiltMaster(";xcurve=auto(0:0,2:100)");
        Assert.NotEqual(plain, curve);
        Assert.NotEqual(await BuiltMaster(";x=100"), curve);
        Assert.NotEqual(plain, await BuiltMaster(";pitchcurve=auto(0:0,1:200)"));
    }
}
