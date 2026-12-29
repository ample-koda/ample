using System.Windows;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>What is chosen in the arrangement while the song is read again.</summary>
public sealed class TimelineViewTests
{
    private static AmpleDocument Song(string more) => Parser.Parse(
        "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\nmidi-clip a at 1 for 4 {\n  notes 1:0:1:50:90\n}\n" + more,
        SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData());

    // "Sequence contains no matching element": the lane of a control was looked for between the lanes with clips
    [Fact]
    public void A_chosen_control_stays_chosen_when_the_song_changes_and_goes_with_its_block() => WpfThread.Run(() =>
    {
        TimelineView view = new();
        view.Measure(new Size(800, 400));
        view.Arrange(new Rect(0, 0, 800, 400));
        view.Show(Song(string.Empty), ["wob"]);
        for (double y = 0; y < 400 && view.SelectedBlock != "wob"; y += 4) view.PressHeader(y);
        Assert.Equal("wob", view.SelectedBlock);
        view.Show(Song("\nsynth lead {\n}\n"), ["wob"]);
        Assert.Equal("wob", view.SelectedBlock);
        view.Show(Song(string.Empty), []);
        Assert.Null(view.SelectedBlock);
    });
}
