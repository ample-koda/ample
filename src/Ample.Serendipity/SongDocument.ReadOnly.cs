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

    // the one question every change asks first; a control that moved goes back with the check that follows
    private bool Refused(string what)
    {
        if (!session.ReadOnly) return false;
        StatusChanged?.Invoke($"Not done ({what.TrimEnd('.', ' ')}): {StudioSession.LookOnlyRefusal}");
        CheckAgain();
        EditRefused?.Invoke();
        return true;
    }

    private void ShowReadOnly()
    {
        if (!session.ReadOnly) return;
        editor.IsReadOnly = true;
        board.AllowDrop = false;
    }
}
