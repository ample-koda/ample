using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class SamplerMarkersTests
{
    private const string Head = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\n";

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    private static BlockNode Sampler(string sections) => Parse(Head + "sampler p {\n  file samples/a.wav\n" + sections + "}\n").Blocks.Single(b => b.Name == "p");

    [Fact]
    public void Without_start_or_end_the_part_is_the_whole_file_and_there_is_no_loop_marker()
    {
        IReadOnlyList<SamplerMarker> m = SamplerMarkers.Of(Sampler("  amp { attack 3 ms }\n"), 3000);
        Assert.Equal([("play.start", 0.0), ("play.end", 3000.0)], m.Select(x => (x.Path, x.Ms)));
    }

    [Fact]
    public void The_loop_is_counted_from_the_start_of_the_played_part()
    {
        IReadOnlyList<SamplerMarker> m = SamplerMarkers.Of(Sampler("  play { start 100 ms  end 2000 ms }\n  loop { mode forward  start 150 ms  end 500 ms }\n"), 3000);
        Assert.Equal([100.0, 2000.0, 250.0, 600.0], m.Select(x => x.Ms));
    }

    [Fact]
    public void A_loop_end_of_zero_is_the_end_of_the_part_and_a_loop_never_leaves_the_part()
    {
        IReadOnlyList<SamplerMarker> m = SamplerMarkers.Of(Sampler("  play { start 100 ms  end 1000 ms }\n  loop { mode ping-pong  start 5000 ms }\n"), 3000);
        Assert.Equal(1000, m.Single(x => x.Path == "loop.end").Ms);
        Assert.Equal(1000, m.Single(x => x.Path == "loop.start").Ms);
    }

    [Fact]
    public void An_end_past_the_file_is_the_end_of_the_file()
    {
        Assert.Equal(3000, SamplerMarkers.Of(Sampler("  play { end 99999 ms }\n"), 3000).Single(x => x.Path == "play.end").Ms);
    }

    [Theory]
    [InlineData(0, 0.0)]
    [InlineData(1500, 200.0)]
    [InlineData(3000, 400.0)]
    [InlineData(9000, 400.0)]
    [InlineData(-5, 0.0)]
    public void Time_and_x_are_the_same_scale(double ms, double x) => Assert.Equal(x, SamplerMarkers.X(ms, 3000, 400));

    [Fact]
    public void An_x_is_rounded_to_whole_milliseconds_and_kept_in_the_file()
    {
        Assert.Equal(1500, SamplerMarkers.Ms(200, 3000, 400));
        Assert.Equal(3000, SamplerMarkers.Ms(900, 3000, 400));
        Assert.Equal(0, SamplerMarkers.Ms(-20, 3000, 400));
        Assert.Equal(0, SamplerMarkers.Ms(10, 3000, 0));
    }

    [Fact]
    public void A_moved_marker_writes_its_option_and_keeps_the_order()
    {
        IReadOnlyList<SamplerMarker> m = SamplerMarkers.Of(Sampler("  play { start 100 ms  end 2000 ms }\n  loop { mode forward  start 0 ms  end 500 ms }\n"), 3000);
        Assert.Equal(("play.start", "1999 ms"), SamplerMarkers.Write("play.start", 2500, m));
        Assert.Equal(("play.end", "101 ms"), SamplerMarkers.Write("play.end", 50, m));
        Assert.Equal(("loop.start", "400 ms"), SamplerMarkers.Write("loop.start", 500, m));
        Assert.Equal(("loop.end", "1900 ms"), SamplerMarkers.Write("loop.end", 9999, m));
        Assert.Equal(("loop.start", "0 ms"), SamplerMarkers.Write("loop.start", 10, m));
    }

    [Fact]
    public void A_section_that_holds_nested_ones_can_add_one_inside_itself()
    {
        string song = Head + "sampler p {\n  zone 1 {\n    file samples/a.wav\n  }\n  zone 2 { file samples/b.wav }\n}\n";
        (string? added, string? error) = SynthEditing.AddNested(Parse(song), song, "p", "zone1", "loop");
        Assert.Null(error);
        Assert.Contains("loop { }", added, StringComparison.Ordinal);
        Assert.Contains("zone1.loop", string.Join(" ", Parse(added!).Blocks.Single(b => b.Name == "p").Sections.SelectMany(z => z.Sections).Select(n => n.Path)), StringComparison.Ordinal);
        (string? one, _) = SynthEditing.AddNested(Parse(song), song, "p", "zone2", "loop");
        Assert.Contains("zone 2 { file samples/b.wav  loop { } }", one, StringComparison.Ordinal);
        Assert.Null(SynthEditing.AddNested(Parse(added!), added!, "p", "zone1", "loop").Text);   // one loop in a zone
        Assert.Null(SynthEditing.AddNested(Parse(song), song, "p", "zone9", "loop").Text);
    }

    [Fact]
    public void Samplers_get_their_own_sections_and_a_section_can_be_added_with_its_text()
    {
        string song = Head + "sampler p {\n  file samples/a.wav\n  amp { attack 3 ms }\n}\n";
        (string? added, string? error) = SynthEditing.Add(Parse(song), song, "p", "loop");
        Assert.Null(error);
        Assert.Contains("  loop { mode forward  start 0 ms  end 0 ms }\n", added, StringComparison.Ordinal);
        (string? again, string? refused) = SynthEditing.Add(Parse(added!), added!, "p", "loop");
        Assert.Null(again);
        Assert.Contains("already", refused, StringComparison.Ordinal);
        (string? withText, _) = SynthEditing.Add(Parse(song), song, "p", "play", "play { start 120 ms }");
        Assert.Contains("  play { start 120 ms }\n", withText, StringComparison.Ordinal);
        Assert.DoesNotContain(Parse(withText!).Diagnostics, d => d.Severity == Severity.Error && d.Code != "AMP5251");
        (string? filter, _) = SynthEditing.Add(Parse(song), song, "p", "filter");
        Assert.Contains("  filter 1 { type lowpass  cutoff 3000 Hz }\n", filter, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../x.wav")]
    [InlineData("samples/../../x.wav")]
    [InlineData("C:/Windows/win.ini")]
    [InlineData("/etc/passwd")]
    [InlineData("..\\x.wav")]
    public void A_file_outside_the_project_is_not_read(string file)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-markers-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(root);
        try { Assert.Null(ProjectFileAccess.Resolve(root, file)); }
        finally { Directory.Delete(root, true); }
    }
}
