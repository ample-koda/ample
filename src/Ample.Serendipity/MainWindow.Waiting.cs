using System.Globalization;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// While a segment mode has no sound for the place it is at: the play lights go out and the place is named on the board and in the status bar; once the sound goes on,
/// how long it took is said for a moment.
/// </summary>
public partial class MainWindow
{
    private enum Wait
    {
        None,
        Start,
        Seek,
        Buffer,
    }

    private const int StallMs = 300;   // shorter than this is not said while it lasts

    private DispatcherTimer? waitTimer;
    private Wait waiting;
    private long waitSince, waitMovedAt;
    private double waitPosition = -1;
    private SongDocument? waitShownOn;

    private void StartWaitingNotes()
    {
        if (waitTimer is not null) return;
        waitTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        waitTimer.Tick += (_, _) => WaitTick();
        waitTimer.Start();
    }

    private void WaitTick()
    {
        RefreshTransport();   // the mode light shows a start that waits for its sound (cheap: only a change touches the bar)
        if (FuseChainHost.Shared is not { SegmentMode: true } fuse)
        {
            if (waiting != Wait.None) ShowWaiting(null, null);   // given up before it sounded
            waiting = Wait.None;
            waitPosition = -1;
            return;
        }

        long now = Environment.TickCount64;
        if (fuse.SegmentOpening)
        {
            if (waiting != Wait.Start)
            {
                waiting = Wait.Start;
                waitSince = now;
            }

            // nothing sounds yet, so there is no playing song: the one Play was pressed for
            SongDocument? opening = fuse.OpeningSong ?? fuse.PlayingSong;
            if (SeekNote.Text != "Starting playback" || !ReferenceEquals(waitShownOn, opening)) ShowWaiting(opening, "Starting playback");

            waitPosition = -1;
            return;
        }

        if (!fuse.SegmentRunning)
        {
            // paused: nothing is waited for
            if (waiting != Wait.None) ShowWaiting(null, null);
            waiting = Wait.None;
            return;
        }

        double at = fuse.PositionSeconds;
        if (waitPosition < 0)
        {
            if (waiting != Wait.Start) (waiting, waitSince) = (Wait.Start, now);
            (waitPosition, waitMovedAt) = (at, now);
        }
        else if (at != waitPosition)
        {
            double step = at - waitPosition;
            waitPosition = at;
            waitMovedAt = now;
            if (step < 0 || step > 1) (waiting, waitSince) = (Wait.Seek, now);   // a jump, not playing on
            else if (waiting != Wait.None)
            {
                string what = waiting switch { Wait.Start => "Playback started", Wait.Seek => "Seek done", _ => "Buffered" };
                waiting = Wait.None;
                string took = ((now - waitSince) / 1000.0).ToString("0.00", CultureInfo.InvariantCulture);
                ShowWaiting(fuse.PlayingSong, what + " after " + took + " s", fades: true);
            }

            return;
        }

        if (at >= fuse.LengthSeconds - 0.05 || now - waitMovedAt < StallMs) return;
        if (waiting == Wait.None) (waiting, waitSince) = (Wait.Buffer, waitMovedAt);
        string place = TimeSpan.FromSeconds(at).ToString(@"m\:ss", CultureInfo.InvariantCulture);
        string text = waiting switch { Wait.Start => "Starting playback", Wait.Seek => "Seeking to " + place, _ => "Buffering " + place };
        if (SeekNote.Text != text || !ReferenceEquals(waitShownOn, fuse.PlayingSong)) ShowWaiting(fuse.PlayingSong, text);
    }

    private void ShowWaiting(SongDocument? song, string? text, bool fades = false)
    {
        if (!ReferenceEquals(waitShownOn, song)) waitShownOn?.SetWaiting(null);
        waitShownOn = song;
        song?.SetWaiting(text, fades);
        SeekNote.Text = text ?? string.Empty;
        SeekNote.Visibility = text is null ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;
        SongDocument.Fade(SeekNote, 1, fades);
    }
}
