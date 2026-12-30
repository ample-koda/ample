using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Serendipity.Playback;
using Ample.Storage.History;
using static Ample.Serendipity.Tests.DialogParts;
using static Ample.Serendipity.Tests.MainWindowRig;

namespace Ample.Serendipity.Tests;

/// <summary>The merge window lets the person hear each side, the result and the branch as it is now, at the same bar, before anything is written.</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MergePlayTests
{
    private const string Lead = "lead (song.amplet)", Bass = "bass (song.amplet)";

    [AudioDeviceFact]
    public void Each_side_and_the_result_can_be_heard_before_the_merge() => Silent(rig =>
    {
        Branches(rig, Song("square", "square"), Song("triangle", "triangle"));
        string before = File.ReadAllText(rig.File("song.amplet"));
        rig.Expect("Merge idea into garage", window =>
        {
            Button garage = Named<Button>(window, $"Play {Lead}: garage"), idea = Named<Button>(window, $"Play {Lead}: idea");
            Button result = Named<Button>(window, "Play the result"), now = Named<Button>(window, "Play garage as it is now");
            Slider place = Named<Slider>(window, "Place in the song");
            Assert.False(place.IsEnabled);
            Invoke(idea);
            Assert.Equal("making", AutomationProperties.GetItemStatus(idea));
            Until(idea);
            Assert.Equal("You hear the song with lead of idea.", Named<TextBlock>(window, "What you hear").Text);
            Assert.All(All<RadioButton>(window), side => Assert.False(side.IsChecked));   // hearing it is no choice
            Assert.Equal(9, place.Maximum, 0.3);   // 8 bars
            place.Value = 4;
            Invoke(garage);
            Until(garage);
            Assert.InRange(place.Value, 4, 8);   // it went on at the same bar
            Assert.Equal(string.Empty, AutomationProperties.GetItemStatus(idea));
            Picture(window, "merge-listen");

            Invoke(garage);   // the one that sounds: a pause
            Assert.Equal(string.Empty, AutomationProperties.GetItemStatus(garage));
            double at = place.Value;
            Invoke(result);
            Until(result);
            Assert.InRange(place.Value, at - 0.01, at + 3);
            Named<RadioButton>(window, $"{Lead}: idea").IsChecked = true;   // the result follows the choice
            Assert.Equal("making", AutomationProperties.GetItemStatus(result));
            Until(result);
            Invoke(idea);   // the same sound as the result now: nothing is made again
            Assert.Equal("playing", AutomationProperties.GetItemStatus(idea));
            Invoke(now);
            Until(now);
            Named<RadioButton>(window, $"{Bass}: garage").IsChecked = true;   // garage as it is now has no choices
            Assert.Equal("playing", AutomationProperties.GetItemStatus(now));
            Assert.Equal(before, File.ReadAllText(rig.File("song.amplet")));
            Invoke(Named<Button>(window, "Merge"));
        });
        Do(rig.Window.HistoryActs.MergeAsync("idea"));
        Assert.Contains("idea is merged into garage.", rig.Window.Status.Text);
        Assert.Equal(Song("triangle", "square"), rig.Song.Text);
    });

    [AudioDeviceFact]
    public void A_version_that_cannot_be_built_says_why_and_the_window_closes_while_one_is_made() => Silent(rig =>
    {
        Branches(rig, Song("square", "square"), Song("triangle", "triangle").Replace("from lead.lane1", "from gone.lane1", StringComparison.Ordinal));
        rig.Expect("Merge idea into garage", window =>
        {
            Invoke(Named<Button>(window, "Play the result"));
            TextBlock said = Named<TextBlock>(window, "What you hear");
            WpfThread.PumpUntil(() => !said.Text.StartsWith("Making", StringComparison.Ordinal), 0);
            Assert.Contains("built", said.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(string.Empty, AutomationProperties.GetItemStatus(Named<Button>(window, "Play the result")));
            Invoke(Named<Button>(window, "Play garage as it is now"));
            Invoke(Named<Button>(window, "Cancel"));
        });
        Do(rig.Window.HistoryActs.MergeAsync("idea"));
        Assert.Equal(Song("square", "square"), rig.Song.Text);
    });

    [Fact]
    public void The_open_song_is_heard_and_else_the_first_one_that_changes()
    {
        Dictionary<string, string> start = new() { ["a.amplet"] = Song("saw", "saw"), ["b.amplet"] = Song("saw", "saw"), ["n.txt"] = "x" };
        Dictionary<string, string> theirs = new(start) { ["b.amplet"] = Song("square", "saw") };
        ProjectMerge merge = Of(start, theirs);
        Assert.Equal("a.amplet", MergeListening.SongOf(merge, "a.amplet"));
        Assert.Equal("b.amplet", MergeListening.SongOf(merge, "gone.amplet"));
        Assert.Equal("b.amplet", MergeListening.SongOf(merge, null));
        Assert.Null(MergeListening.SongOf(Of(new() { ["n.txt"] = "x" }, new() { ["n.txt"] = "y" }), null));

        static ProjectMerge Of(Dictionary<string, string> start, Dictionary<string, string> theirs) =>
            ProjectMerge.Of(
                new MergeSides("idea", "i", "garage", "g", start, start, theirs, false),
                (text, _) => Ample.Language.Parser.Parse(text, SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData()));
    }

    private static void Until(Button button)
    {
        TextBlock said = Named<TextBlock>(Window.GetWindow(button)!, "What you hear");
        WpfThread.PumpUntil(() => AutomationProperties.GetItemStatus(button) == "playing" && said.Text.StartsWith("You hear", StringComparison.Ordinal), 0);
    }

    private static void Silent(Action<MainWindowRig> body) => Check(rig =>
    {
        StudioAudioOutput.Shared.SilentDevice = true;
        try { body(rig); }
        finally { StudioAudioOutput.Shared.SilentDevice = false; }
    });

    // both branches changed lead and bass, each in its own way; garage is open
    private static void Branches(MainWindowRig rig, string garage, string idea)
    {
        Type(rig, Song("saw", "saw"));
        Do(rig.Session.CheckpointAsync("start"));
        Do(rig.Session.ForkAsync("idea", null));
        Type(rig, garage);
        Do(rig.Session.CheckpointAsync("of garage"));
        Do(rig.Window.HistoryActs.GoToLineAsync("idea"));
        Type(rig, idea);
        Do(rig.Session.CheckpointAsync("of idea"));
        Do(rig.Window.HistoryActs.GoToLineAsync("garage"));
    }

    private static void Type(MainWindowRig rig, string text)
    {
        rig.Song.RestoreText(text, "typed");
        Do(rig.Song.SaveAsync());
    }

    private static string Song(string lead, string bass) =>
        "composition \"m\" { ample 4  tempo 120  master-seed 1 }\n\n" + Part("lead", lead, 72) + Part("bass", bass, 48)
        + "mixer mix {\n  from lead.lane1 -> audio1\n  from bass.lane1 -> audio2\n}\n";

    private static string Part(string name, string wave, int note) =>
        $"sequencer {name} at 1 for 8 {{\n  lanes lane1=lead\n  sequence {{\n    sequencer 1\n    channel lead notes wave={wave} vol=-8\n"
        + $"    pattern a bars=2\n      lead 1:0:1:{note}:96 1:2:2:{note}:96 2:0:2:{note}:96\n    playlist\n      clip a track=1 at=1 for=8\n  }}\n}}\n\n";
}
