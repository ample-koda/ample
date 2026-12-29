using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>A layer from the menu of the rack, and with which view the Playlist opens.</summary>
[Collection(WorkflowAlone.Name)]
public sealed class LayerAndStartViewTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 4 {\n  notes 1:0:1:60:90\n}\nsynth a at 1 for 4 {\n  from n.notes -> notes\n}\n"
        + "mixer mix {\n  inputs 4\n  from a.audio -> audio1\n}\nmaster out {\n  from mix.audio -> audio\n}\n";

    [Fact]
    public async Task A_layer_is_one_step_and_the_Playlist_opens_as_the_way_of_working_says()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-layer-" + Guid.NewGuid().ToString("N"));
        using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder))
        {
            WpfThread.Run(() =>
            {
                using InTheme metal = new(StudioTheme.Metal);
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
                StudioBehaviour.Attach(new StudioSettings());
                try
                {
                    SongDocument document = new(session, session.FirstSong, Song);
                    Assert.False(document.TracksShown);
                    Assert.Equal("a-bass", document.AddLayer("a", "bass"));
                    Assert.Contains("from n.notes -> notes", document.Text[document.Text.IndexOf("bass a-bass", StringComparison.Ordinal)..], StringComparison.Ordinal);
                    document.Undo();
                    Assert.Equal(Song, document.Text);
                    Assert.Null(document.AddLayer("n", "bass"));   // notes play no notes
                    document.Close();

                    StudioBehaviour.Set("playlist.view", "tracks");
                    document = new(session, session.FirstSong, Song);
                    Assert.True(document.TracksShown);
                    Room(document);
                    document.Close();
                }
                finally
                {
                    StudioBehaviour.Attach(null);
                }
            });
        }

        try { Directory.Delete(folder, recursive: true); } catch (IOException) { }
    }

    // in a narrow Playlist the list of patterns leaves its room to the clips, until a person asks for it; in a wide one it is back
    private static void Room(SongDocument document)
    {
        // the song has its own width: Windows makes no window wider than the screen, and the one of a build machine is 1024
        Canvas room = new() { Children = { document } };
        (document.Width, document.Height) = (1700, 650);
        Window window = new() { Width = 1000, Height = 700, Content = room, ShowActivated = false, ShowInTaskbar = false, Left = -6000, WindowStartupLocation = WindowStartupLocation.Manual };
        window.Show();
        try
        {
            document.ApplyLayout();
            document.ShowLanes();
            WpfThread.PumpUntil(() => document.PatternsSeen, 300, 20_000);
            document.Width = 900;
            WpfThread.PumpUntil(() => !document.PatternsSeen, 300, 20_000);
            ToggleButton list = Buttons(document).Single(b => AutomationProperties.GetName(b) == "List of patterns");
            Assert.False(list.IsChecked);
            list.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.True(document.PatternsSeen && list.IsChecked == true);
            list.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.False(document.PatternsSeen);
        }
        finally
        {
            room.Children.Clear();
            window.Close();
        }
    }

    private static IEnumerable<ToggleButton> Buttons(DependencyObject from)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(from, i);
            if (child is ToggleButton button) yield return button;
            foreach (ToggleButton inside in Buttons(child)) yield return inside;
        }
    }
}
