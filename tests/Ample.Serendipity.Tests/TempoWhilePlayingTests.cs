using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Another tempo or meter while a song plays: what plays is made again, and it goes on at the bar that is heard.</summary>
public sealed class TempoWhilePlayingTests
{
    private const int Rate = 44100;
    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private static AmpleDocument Song(string line) => Parser.Parse(
        $"composition \"t\" {{ ample 4 {line} master-seed 1 }}\n\nsynth one {{\n  gain -6 dB\n}}\n\nmaster final {{\n  from one.audio -> audio\n}}\n", Spec);

    [Theory]
    [InlineData("tempo 120", "tempo 120", 100_000, 100_000)]
    [InlineData("tempo 120", "tempo 60", 88_200, 176_400)]   // bar 2
    [InlineData("tempo 120", "tempo 240", 132_300, 66_150)]   // halfway bar 2
    [InlineData("tempo 120", "tempo 120 meter 3/4", 88_200, 66_150)]
    [InlineData("tempo 120", "tempo 120 tempo 60 at 2", 132_300, 176_400)]   // halfway bar 2, which is twice as long now
    [InlineData("tempo 120 tempo 60 at 2", "tempo 120", 176_400, 132_300)]
    public void The_same_bar_is_another_frame(string before, string after, long frame, long expected)
    {
        AmpleDocument was = Song(before), now = Song(after);
        Assert.DoesNotContain(was.Diagnostics.Concat(now.Diagnostics), d => d.Severity == Severity.Error);
        Assert.Equal(expected != frame, FuseChainHost.TempoChanged(was, now));
        Assert.Equal(expected, FuseChainHost.SamePlace(frame, was, now, "final", Spec, Rate));
        Assert.Equal(expected, FuseChainHost.PlaceAfter(was, now, Rate)?.Invoke(frame) ?? frame);
    }

    [Fact]
    public void Another_name_or_seed_moves_no_bar_line()
    {
        AmpleDocument renamed = Parser.Parse(Song("tempo 120").Text.Replace("\"t\"", "\"u\"", StringComparison.Ordinal), Spec);
        Assert.False(FuseChainHost.TempoChanged(Song("tempo 120"), renamed));
    }

    // a source check (the window plays a block only with a sound device): the line of a pattern moved on a timer behind all drawing, and jerked
    [Fact]
    public void The_line_of_a_pattern_on_its_own_moves_on_every_frame_of_the_screen()
    {
        string window = File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity", "MainWindow.xaml.cs"));
        Assert.Matches(@"soloFrames\.OnFrame\(\s*SoloFrame\s*\)", window);
        Assert.Matches(@"void SoloFrame\(\)[\s\S]{0,400}?ShowSoloHeard\(", window);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(window, @"\.ShowSoloHeard\("));
    }
}
