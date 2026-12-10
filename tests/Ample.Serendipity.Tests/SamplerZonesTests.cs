using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

public sealed class SamplerZonesTests
{
    private const string Head = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\n";

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static BlockNode Sampler(string body)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(Head + "sampler p {\n" + body + "}\n", Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == "p");
    }

    [Fact]
    public void Zones_are_read_with_ranges_roots_and_groups()
    {
        BlockNode block = Sampler("  zone 1 { file samples/a.wav  keys 36-48  velocity 1-90  root 40  group 2  cuts 3 }\n  zone 2 { file samples/b.wav  keys 50 }\n");
        IReadOnlyList<SamplerZone> zones = SamplerZones.Of(block);
        Assert.Equal(new SamplerZone("zone1", "samples/a.wav", 36, 48, 1, 90, 40, "2", "3"), zones[0]);
        Assert.Equal(new SamplerZone("zone2", "samples/b.wav", 50, 50, 1, 127, 60, "", ""), zones[1]);
        Assert.Equal("zone1  a.wav  keys 36-48  vel 1-90  root 40  group 2  cuts 3", zones[0].Line);
    }

    [Theory]
    [InlineData("36-48", 36, 48)]
    [InlineData("48-36", 36, 48)]
    [InlineData("60", 60, 60)]
    [InlineData("0-500", 0, 127)]
    [InlineData("c3", 0, 127)]
    [InlineData("", 0, 127)]
    public void A_range_is_read_or_is_the_whole_range(string text, int low, int high) => Assert.Equal((low, high), SamplerZones.Range(text, 0, 127));

    [Fact]
    public void A_zone_has_a_rectangle_on_the_map()
    {
        SamplerZone z = new("zone1", "a.wav", 64, 127, 1, 127, 60, "", "");
        (double x, double y, double w, double h) = SamplerZones.Rect(z, 256, 127);
        Assert.Equal(128.0, x);
        Assert.Equal(128.0, w);
        Assert.Equal(0.0, y, 6);
        Assert.Equal(127.0, h, 6);
    }

    [Fact]
    public void The_sfz_file_is_read_and_a_sampler_without_one_has_none()
    {
        Assert.Equal("samples/keys.sfz", SamplerZones.SfzFile(Sampler("  sfz { file samples/keys.sfz }\n")));
        Assert.Null(SamplerZones.SfzFile(Sampler("  amp { attack 3 ms }\n")));
    }

    [Fact]
    public void Equal_slices_are_shown_but_not_dragged_and_points_are_dragged()
    {
        IReadOnlyList<SamplerMarker> equal = SamplerMarkers.Of(Sampler("  play { start 0 ms  end 1000 ms }\n  slices { count 4  first-key 36 }\n"), 2000);
        SamplerMarker[] marks = [.. equal.Where(m => m.Path.StartsWith("slice", StringComparison.Ordinal))];
        Assert.Equal([250.0, 500.0, 750.0], marks.Select(m => m.Ms));
        Assert.All(marks, m => Assert.True(m.Fixed));
        Assert.Equal(["k37", "k38", "k39"], marks.Select(m => m.Label));

        IReadOnlyList<SamplerMarker> pointed = SamplerMarkers.Of(Sampler("  play { start 100 ms  end 2000 ms }\n  slices { points 250 600 1100 }\n"), 3000);
        SamplerMarker[] dragged = [.. pointed.Where(m => m.Path.StartsWith("slice", StringComparison.Ordinal))];
        Assert.Equal([350.0, 700.0, 1200.0], dragged.Select(m => m.Ms));
        Assert.All(dragged, m => Assert.False(m.Fixed));
    }

    [Fact]
    public void A_moved_slice_point_writes_the_list_between_its_neighbours()
    {
        IReadOnlyList<SamplerMarker> m = SamplerMarkers.Of(Sampler("  play { start 100 ms  end 2000 ms }\n  slices { points 250 600 1100 }\n"), 3000);
        Assert.Equal(("slices.points", "250 700 1100"), SamplerMarkers.Write("slice2", 800, m));
        Assert.Equal(("slices.points", "250 1099 1100"), SamplerMarkers.Write("slice2", 5000, m));
        Assert.Equal("1 600 1100", SamplerMarkers.Write("slice1", 0, m).Text);
    }
}
