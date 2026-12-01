using System.Windows;

namespace Ample.Stairway;

/// <summary>
/// The song log's session switches and CLI output, and the sound check's fix buttons (Z10, Z22; plan O2, O3): the switches set the session layer of the open
/// project (never the song), check the active song again and ask for a build to see the events; a fix is one edit of the song that Undo takes back.
/// </summary>
public partial class MainWindow
{
    private void WireSongLog()
    {
        SongLogView.SessionChosen += SongLogSessionChosen;
        SongLogView.CliRequested += ShowCliOutput;
    }

    // a session switch of the song log: the values change in one step on the window's thread, then the newest check of the song wins (no overlap of two choices)
    private async void SongLogSessionChosen(string key, string value)
    {
        if (session is not { } current) return;
        (IReadOnlyDictionary<string, string>? values, string? error) = SongLogSession.With(current.ObservationSession, key, value);
        if (values is null)
        {
            Say(error ?? "That value cannot be used.", ToastKind.Error);
            SongLogView.ShowSession(current.ObservationSession);
            return;
        }

        current.ObservationSession = values;
        Status.Text = SongLogSession.Said(key, value);
        if (ActiveSong is { } song) await song.RecheckAsync();
    }

    private void ShowCliOutput()
    {
        if (ActiveSong is not { } song || session is not { } current)
        {
            Status.Text = "Open a song to see what ample check would print.";
            return;
        }

        TextDialog dialog = new("ample check", "This is what the command line tool prints for this text.", SongLogSession.CliText(current.RelativePath(song.Path), song.Diagnostics))
        {
            Owner = this,
        };
        dialog.ShowDialog();
    }

    // the fix button of a sound check finding: one edit of the song (Undo takes it back); null when it was put in, else why not
    private string? ApplySoundFix(SongDocument song, string block, string fix)
    {
        string? refused = song.ApplySoundFix(block, fix);
        if (refused is null) Say($"{SoundFixes.Label(fix)} after {block}. Build again to hear it.");
        else Say(refused, ToastKind.Error);
        return refused;
    }
}
