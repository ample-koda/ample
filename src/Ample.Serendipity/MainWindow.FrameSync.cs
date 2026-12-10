using System.Diagnostics;
using System.Windows;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>UI-LAG: what runs on every frame (the play bar) and at the 24 Hz data tick (the glow of the play mode buttons), driven by <see cref="UiFrameLoop"/>.</summary>
public partial class MainWindow
{
    // every frame: the play bar, the slider and the time, from the audio clock carried on between its reports so the bar moves smoothly
    private void ShowPlayBar()
    {
        double now = Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        if (audio.Playing)
        {
            TimeSpan length = audio.Length;
            double seconds = playhead.Now(audio.Position.TotalSeconds, now);
            TimeSpan at = TimeSpan.FromSeconds(Math.Min(seconds, Math.Max(length.TotalSeconds, 0.001)));
            if (!seeking) Position.Value = Math.Min(Position.Maximum, at.TotalSeconds);
            Lcd.ShowPosition(at.TotalSeconds);
            playingSong?.SetPlayBar(1 + (at.TotalSeconds * tempo / 60 / beatsPerBar));
            RenderTrace.PlayBarMoved();
            return;
        }

        if (FuseChainHost.Shared is { Playing: true, Song: { } fuseSong } fuse)
        {
            double seconds = playhead.Now(fuse.PositionSeconds, now);
            fuseSong.SetPlayBar(1 + (seconds * tempo / 60 / beatsPerBar));
            RenderTrace.PlayBarMoved();
            return;
        }

        playhead.Reset();
    }
}
