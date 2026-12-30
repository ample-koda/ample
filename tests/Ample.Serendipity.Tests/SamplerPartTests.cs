using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>A click in the waveform of the sampler editor plays the part under it, on the key of that part (2026-12-30).</summary>
public sealed class SamplerPartTests
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static BlockNode Sampler(string inside)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string text = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\n\nsampler p {\n  file samples/a.wav\n" + inside + "}\n";
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == "p");
    }

    [Theory]
    [InlineData(0, 60, 0, 1000)]
    [InlineData(999, 60, 0, 1000)]
    [InlineData(1000, 61, 1000, 2000)]
    [InlineData(3999, 63, 3000, 4000)]
    public void Every_slice_has_its_own_key(double ms, int pitch, double from, double to) =>
        Assert.Equal((pitch, from, to), SamplerMarkers.PartAt(Sampler("  slices { count 4  first-key 60 }\n"), 4000, ms));

    [Fact]
    public void The_first_key_that_is_not_written_is_the_default_of_the_template()
    {
        string written = Spec.Templates["sampler"].Sections.Single(s => s.Kind == "slices").Options!.Single(p => p.Name == "first-key").Default!;
        Assert.Equal(int.Parse(written, System.Globalization.CultureInfo.InvariantCulture), SamplerMarkers.PartAt(Sampler("  slices { count 4 }\n"), 4000, 10)?.Pitch);
    }

    [Fact]
    public void Written_points_count_from_the_start_of_the_played_part()
    {
        BlockNode block = Sampler("  play { start 500 ms  end 3000 ms }\n  slices { points \"700 1500\"  first-key 40 }\n");
        Assert.Null(SamplerMarkers.PartAt(block, 4000, 400));    // before and after the played part nothing sounds
        Assert.Null(SamplerMarkers.PartAt(block, 4000, 3000));
        Assert.Equal((40, 500, 1200), SamplerMarkers.PartAt(block, 4000, 600));
        Assert.Equal((41, 1200, 2000), SamplerMarkers.PartAt(block, 4000, 1300));
        Assert.Equal((42, 2000, 3000), SamplerMarkers.PartAt(block, 4000, 2900));
    }

    [Fact]
    public void Without_slices_the_whole_part_plays_on_the_root_key()
    {
        Assert.Equal((48, 0, 4000), SamplerMarkers.PartAt(Sampler("  root 48\n  amp { attack 3 ms }\n"), 4000, 2000));
        Assert.Equal((60, 0, 4000), SamplerMarkers.PartAt(Sampler("  amp { attack 3 ms }\n"), 4000, 2000));
    }

    [Fact]
    public void Slices_that_only_the_build_finds_are_not_guessed() =>
        Assert.Null(SamplerMarkers.PartAt(Sampler("  slices { mode transients }\n"), 4000, 2000));

    [Fact]
    public void A_part_ends_once_when_the_button_comes_up_or_the_mouse_goes_away() => WpfThread.Run(() =>
    {
        List<string> said = [];
        SamplerWaveView wave = new()
        {
            PartAt = ms => ms < 500 ? (60, 0, 500) : null,
            Strike = p => said.Add("on " + p),
            LetGo = p => said.Add("off " + p),
        };
        wave.Measure(new Size(400, 150));
        wave.Arrange(new Rect(0, 0, 400, 150));
        Assert.False(wave.Press(10));   // the file is not read yet
        wave.SetPeaks(new WavePeaks([0f, 0f], [0f, 0f], 1), string.Empty);
        Assert.True(wave.Press(10));
        wave.RaiseEvent(new System.Windows.Input.MouseEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0) { RoutedEvent = UIElement.LostMouseCaptureEvent });
        wave.Release();
        Assert.False(wave.Press(390));
        Assert.Equal(["on 60", "off 60"], said);
    });
}
