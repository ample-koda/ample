using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The sampler 2.0 basis (plan instrument-depth M11): start and end point, reverse and an amplitude envelope per note, with exact values.</summary>
public sealed class SamplerTwoTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;      // 4 beats
    private const int Beat = Rate / 2;

    private static readonly short[] Sample = [.. Enumerable.Range(0, Rate).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];

    private static string Song(string body, string head = "sampler lead") =>
        "composition \"x\" { ample 2  tempo 120  master-seed 7 }\n\nmidi-clip m at 1 for 1 {\n  chords Am\n}\n\n"
        + head + " {\n  from m.notes -> notes\n  file hit.wav\n" + body + "}\n\nmaster out {\n  from lead.audio -> audio\n}\n";

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, EngineRig.Spec);
    }

    private static string[] Errors(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code)];

    private static string[] Warnings(string text) => [.. Parse(text).Diagnostics.Where(d => d.Severity == Severity.Warning).Select(d => d.Code)];

    private static async Task<short[]> Render(string body, object[]? notes = null, object[]? choke = null)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-two-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(Sample, Rate));
            BlockNode block = Parse(Song(body)).Blocks.Single(b => b.Name == "lead");
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = notes ?? [Note(1)] }) };
            if (choke is not null) inputs["choke"] = JsonSerializer.SerializeToUtf8Bytes(new { notes = choke });
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 1, new HashSet<int> { 1 }, inputs, 5, root);
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // velocity 127 and gain 0 dB leave a sample as it is, so every value below is exact
    private static object Note(double beats, int velocity = 127) => new { bar = 1, beat = 0, beats, pitch = 60, velocity };

    private static short[] Take(IEnumerable<short> sound)
    {
        short[] take = new short[Bar];
        short[] s = [.. sound];
        s.CopyTo(take, 0);
        return take;
    }

    private static IEnumerable<short> Shaped(IEnumerable<short> sound, Func<int, double> level) => sound.Select((s, i) => (short)Math.Round(s * level(i)));

    [Fact]
    public async Task Without_sections_it_is_the_sample_as_it_is_and_an_empty_section_changes_nothing()
    {
        short[] one = await Render(string.Empty);
        Assert.Equal(Take(Sample), one);
        Assert.Equal(one, await Render("  play { }\n"));
    }

    [Fact]
    public async Task Start_end_and_reverse_choose_the_part_of_the_file()
    {
        Assert.Equal(Take(Sample[800..]), await Render("  play { start 100 ms }\n"));
        Assert.Equal(Take(Sample[..1600]), await Render("  play { end 200 ms }\n"));
        Assert.Equal(Take(Sample.Reverse()), await Render("  play { reverse on }\n"));
        Assert.Equal(Take(Sample[800..1600].Reverse()), await Render("  play { start 100 ms  end 0.2 s  reverse on }\n"));
    }

    [Fact]
    public async Task Fit_gives_the_part_a_length_by_resampling_or_by_a_time_stretch()
    {
        short[] half = [.. Enumerable.Range(0, Rate / 2).Select(i => Sample[2 * i])];
        Assert.Equal(Take(half), await Render("  play { fit 500 ms }\n"));
        Assert.Equal(Take(half), await Render("  play { fit 1/4 }\n"));   // a quarter at 120 BPM
        short[] bar = await Render("  play { fit 1 bar }\n");
        Assert.Equal(Sample[100], bar[200]);
        Assert.Equal((short)((Sample[100] + Sample[101]) / 2), bar[201]);
        short[] kept = await Render("  play { fit 500 ms  stretch keep-pitch }\n");
        Assert.NotEqual(Take(half), kept);
        Assert.All(kept[(Rate / 2)..], v => Assert.Equal(0, v));
        Assert.Contains(kept[..(Rate / 2)], v => v != 0);
        Assert.Equal(kept, await Render("  play { fit 500 ms  stretch keep-pitch }\n"));
        await Assert.ThrowsAsync<AmpleException>(() => Render("  play { stretch keep-pitch }\n"));
    }

    [Fact]
    public async Task A_choke_cuts_what_still_sounds_where_the_cutting_note_starts()
    {
        // the second note and the choke note start at half a beat: frame 2000; 5 ms are 40 frames
        object[] two = [Note(0.5), new { bar = 1, beat = 0.5, beats = 0.5, pitch = 60, velocity = 127 }];
        static short Fall(short v, int k) => (short)(v * (40 - k) / 40);
        short[] own = await Render("  choke { self on }\n", two);
        Assert.Equal(Sample[1999], own[1999]);
        Assert.Equal((short)(Fall(Sample[2010], 10) + Sample[10]), own[2010]);
        Assert.Equal(Sample[100], own[2100]);
        short[] other = await Render("  choke { }\n", [Note(0.5)], [new { bar = 1, beat = 0.5, beats = 0.5, pitch = 42, velocity = 100 }]);
        Assert.Equal(Take(Sample[..2000].Concat(Enumerable.Range(0, 40).Select(k => Fall(Sample[2000 + k], k)))), other);
        short[] together = await Render("  choke { self on }\n", [Note(1), Note(1)]);
        Assert.Equal(await Render("  play { }\n", [Note(1), Note(1)]), together);
        Assert.Contains("AMP2106", Warnings(Song("  from m.notes -> choke\n")));
    }

    [Fact]
    public async Task The_envelope_shapes_every_note()
    {
        Assert.Equal(Take(Shaped(Sample, i => i < 800 ? i / 800.0 : 1)), await Render("  amp { attack 100 ms }\n"));
        Assert.Equal(Take(Shaped(Sample, i => i < 800 ? 0 : 1)), await Render("  amp { delay 100 ms  attack 0 ms }\n"));
        Assert.Equal(
            Take(Shaped(Sample, i => i < 400 ? 1 : i < 1200 ? 1 - (0.5 * (i - 400) / 800.0) : 0.5)),
            await Render("  amp { hold 50 ms  decay 100 ms  decay-curve linear  sustain 50 % }\n"));
        short[] soft = await Render("  amp { velocity 100 % }\n", [Note(1, 64)]);
        short[] plain = await Render("  play { }\n", [Note(1, 64)]);
        Assert.Equal(Take(Shaped(plain.Take(Rate), _ => 64 / 127.0)), soft);
    }

    [Fact]
    public async Task A_oneshot_ignores_the_note_length_and_a_held_note_releases_after_it()
    {
        const string Release = "  amp { release 100 ms  release-curve linear }\n";
        Assert.Equal(Take(Sample), await Render(Release, [Note(0.5)]));
        const int Gate = Beat / 2;
        short[] held = await Render("  mode hold\n" + Release, [Note(0.5)]);
        Assert.Equal(Take(Shaped(Sample.Take(Gate + 800), i => i < Gate ? 1 : 1 - ((i - Gate) / 800.0))), held);
    }

    [Fact]
    public async Task Tied_pieces_are_one_note_and_the_same_input_gives_the_same_bytes()
    {
        const string Body = "  mode hold\n  play { reverse on }\n  amp { attack 20 ms  release 100 ms }\n";
        object[] tied = [new { bar = 1, beat = 0, beats = 0.5, pitch = 60, velocity = 100 }, new { bar = 1, beat = 0.5, beats = 0.5, pitch = 60, velocity = 100, tie = true }];
        object[] whole = [new { bar = 1, beat = 0, beats = 1, pitch = 60, velocity = 100 }];
        short[] a = await Render(Body, whole);
        Assert.Equal(a, await Render(Body, tied));
        Assert.Equal(a, await Render(Body, whole));
    }

    [Theory]
    [InlineData("  play { start 500 ms  end 100 ms }\n", "end must come after start")]
    [InlineData("  play { start 2000 ms }\n", "no sound between start and end")]
    [InlineData("  amp { sustain 200 % }\n", "outside")]
    public async Task A_value_that_cannot_be_used_is_a_build_error(string body, string message)
    {
        AmpleException e = await Assert.ThrowsAsync<AmpleException>(() => Render(body));
        Assert.Contains(message, e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_language_names_the_mistakes()
    {
        Assert.Empty(Errors(Song("  play { start 10 ms  reverse on }\n  amp { release 5 ms }\n")));
        Assert.Contains("AMP1125", Errors(Song("  play { begin 10 ms }\n")));
        Assert.Contains("AMP1125", Errors(Song("  amp { retrigger zero }\n")));
        Assert.Contains("AMP1124", Errors(Song("  play { }\n", "sampler lead pinned@1.0")));
        Assert.Equal(["AMP2106"], Warnings(Song("  release 30 ms\n  play { }\n")));
        Assert.Empty(Errors(Song("  release 30 ms\n")));
        using IDisposable shipped = SyntaxGate.Use(SyntaxGate.Shipped & ~SyntaxFeatures.Sections);   // a gate without sections
        Assert.Contains(Parser.Parse(Song("  play { }\n"), EngineRig.Spec).Diagnostics, d => d.Code == "AMP6020");
    }

    [Fact]
    public void Completion_and_hover_know_the_sections()
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string text = Song("  play { start 10 ms  }\n");
        AmpleDocument doc = Parser.Parse(text, EngineRig.Spec);
        int line = Array.FindIndex(text.Split('\n'), l => l.Contains("play {", StringComparison.Ordinal)) + 1;
        string raw = text.Split('\n')[line - 1];
        Assert.Contains(Queries.CompletionAt(doc, EngineRig.Spec, line, raw.IndexOf('}', StringComparison.Ordinal) + 1), c => c.Label == "reverse");
        Assert.Contains("play.start", Queries.HoverAt(doc, EngineRig.Spec, line, raw.IndexOf("start", StringComparison.Ordinal) + 2) ?? string.Empty, StringComparison.Ordinal);
    }
}
