namespace Ample.Serendipity;

/// <summary>
/// A song of an older state (a session of a revision): every view shows it as always, and every change is refused in one place, with the reason, whatever control asked for it.
/// </summary>
public sealed partial class SongDocument
{
    /// <summary>Raised when a change was refused because the song is only looked at: a control that already shows its new value has to show the song's again.</summary>
    internal event Action? EditRefused;

    /// <summary>Gets a value indicating whether this song is only looked at (an older state).</summary>
    public bool IsReadOnly => session.ReadOnly;

    /// <summary>Gets or sets the song of now, for a song of an older checkpoint: the rack marks the steps that are different.</summary>
    internal SongDocument? SongOfNow { get; set; }

    // the one question every change asks first; a control that moved goes back with the check that follows
    private bool Refused(string what)
    {
        if (!session.ReadOnly) return false;
        StatusChanged?.Invoke($"Not done ({what.TrimEnd('.', ' ')}): {StudioSession.LookOnlyRefusal}");
        CheckAgain();
        EditRefused?.Invoke();
        return true;
    }

    /// <summary>Puts the channel rack where another song has it, once its rows are there: an older checkpoint beside the song of now.</summary>
    /// <param name="other">The other song.</param>
    internal void StandWhere(SongDocument other)
    {
        if ((other.RackHost.Content as SongRackPanel)?.View.Parent is not System.Windows.Controls.ScrollViewer from) return;
        double x = from.HorizontalOffset, y = from.VerticalOffset;
        void Follow(IReadOnlyList<Ample.Language.Diagnostic> found)
        {
            Checked -= Follow;
            Dispatcher.BeginInvoke(
                () =>
                {
                    if ((RackHost.Content as SongRackPanel)?.View.Parent is not System.Windows.Controls.ScrollViewer to) return;
                    to.ScrollToHorizontalOffset(x);
                    to.ScrollToVerticalOffset(y);
                },
                System.Windows.Threading.DispatcherPriority.Background);
        }

        Checked += Follow;
    }

    private void ShowReadOnly()
    {
        if (!session.ReadOnly) return;
        editor.IsReadOnly = true;
        board.AllowDrop = false;
    }
}
