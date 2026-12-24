using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;

namespace Ample.Serendipity.Tracker;

/// <summary>The tracker of one block of a song in a window of its own. The text of the song stays the truth: every change is one step of its Undo.</summary>
public sealed class TrackerBlockWindow : Window
{
    private readonly SongDocument song;

    /// <summary>Initializes a new instance of the <see cref="TrackerBlockWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="play">Plays the song.</param>
    /// <param name="sound">Where it sounds; null for the output of the Studio.</param>
    public TrackerBlockWindow(SongDocument song, string block, Action play, ITrackerOutput? sound = null)
    {
        ArgumentNullException.ThrowIfNull(song);
        this.song = song;
        View = new TrackerView(TrackerHosts.OfBlock(song, block, play), sound);
        Title = $"{block} - tracker";
        Width = 1180;
        Height = 760;
        MinWidth = 620;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Back");
        AutomationProperties.SetName(this, "Tracker of " + block);
        Content = View;
        song.TextChanged += Changed;
        song.Closed += Close;
        PreviewKeyDown += Keys;
        Closed += (_, _) =>
        {
            song.TextChanged -= Changed;
            song.Closed -= Close;
            View.Close();
        };
        Loaded += (_, _) => View.Grid.Focus();
    }

    /// <summary>Gets the tracker.</summary>
    public TrackerView View { get; }

    private void Changed() => View.Controller.Refresh();

    // the keys of the main window work here too, but never those that the pattern has itself
    private void Keys(object sender, KeyEventArgs e)
    {
        if (View.Grid.IsKeyboardFocused && View.Grid.Owns(e)) return;
        if (Owner is MainWindow main && Keyboard.FocusedElement is not System.Windows.Controls.Primitives.TextBoxBase && main.ShortcutFrom(e)) e.Handled = true;
    }
}
