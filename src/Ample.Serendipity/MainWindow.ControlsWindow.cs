using System.Windows;

namespace Ample.Serendipity;

/// <summary>
/// "Show all the controls in a window" (plan/native-studio-gaps.md B12): the Properties of one block in a window of its own, next to the board, so its controls stay in view
/// while another block is chosen. One window per block; it follows the song after every check, applies its edits like the Properties panel, and closes when the block is gone or
/// its song closes. (Started by agent B-1, finished by D-2.)
/// </summary>
public partial class MainWindow
{
    private readonly List<(Window Window, PropertiesPanel Panel, SongDocument Doc, string Block)> controlsWindows = [];

    // View > Windows > Controls of the chosen block: the board's Shift+F4 from the menu (reachable without the board's focus, and for UI Automation, Z29)
    private void ViewControlsWindowClick(object sender, RoutedEventArgs e)
    {
        if (ActiveSong is { } song) song.RunBoardCommand("board-controls-window");
        else Status.Text = "Open a song and choose a block first: its controls open in a window of their own.";
    }

    private void OpenControlsWindow(SongDocument doc, string block)
    {
        if (session is null) return;
        if (controlsWindows.FirstOrDefault(w => ReferenceEquals(w.Doc, doc) && w.Block == block) is { Window: not null } open)
        {
            open.Window.Activate();   // one window per block: a second request brings it forward
            return;
        }

        PropertiesPanel panel = new();
        panel.ParameterChanged += ApplyPropertyEdit;
        Window window = new()
        {
            Title = block + " - controls",
            Content = panel,
            Owner = this,
            Width = 380,
            Height = 560,
            ShowInTaskbar = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
        };
        window.SetResourceReference(BackgroundProperty, "Panel");
        System.Windows.Automation.AutomationProperties.SetName(window, "Controls of " + block);
        window.Closed += (_, _) => controlsWindows.RemoveAll(w => ReferenceEquals(w.Window, window));
        controlsWindows.Add((window, panel, doc, block));
        WindowKeys.Follow(window);   // Space and the F keys work here too (issue 38)
        if (!RefreshControlsWindow(window, panel, doc, block)) return;
        window.Show();
    }

    // after a check of a song: every controls window of that song shows its block again (a block that is gone closes its window)
    private void RefreshControlsWindows(SongDocument doc)
    {
        foreach ((Window window, PropertiesPanel panel, SongDocument owner, string block) in controlsWindows.Where(w => ReferenceEquals(w.Doc, doc)).ToList())
        {
            RefreshControlsWindow(window, panel, owner, block);
        }
    }

    private bool RefreshControlsWindow(Window window, PropertiesPanel panel, SongDocument doc, string block)
    {
        if (session is not { } current || doc.Parsed?.Blocks.FirstOrDefault(b => b.Name == block) is not { } node)
        {
            window.Close();
            return false;
        }

        panel.Show(node, doc.Parsed.Spec ?? current.Spec, doc);
        return true;
    }

    private void CloseControlsWindows(SongDocument doc)
    {
        foreach ((Window window, _, _, _) in controlsWindows.Where(w => ReferenceEquals(w.Doc, doc)).ToList()) window.Close();
    }

    // an edit of the Properties panel or of a controls window: applied only while its song is open and has the text the edit was made for
    private void ApplyPropertyEdit(OwnedPropertyEdit<SongDocument> edit)
    {
        bool applied = edit.TryApply(
            song => OpenDocuments().Contains(song),
            song => song.Revision,
            (song, block, name, value) => song.SetParameter(block, name, value));
        if (!applied) Status.Text = "The song changed or closed before the property edit could be applied.";
    }
}
