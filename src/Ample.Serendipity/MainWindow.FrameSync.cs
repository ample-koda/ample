using System.Diagnostics;
using Ample.Language;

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
            double bar = SongPlaces.BarsAt(soundingProject, at.TotalSeconds);
            playingSong?.SetPlayBar(bar);
            if (ReferenceEquals(playingSong, ActiveSong)) Tempo.ShowPlaying(SongPlaces.TempoAt(soundingProject, bar));
            RenderTrace.PlayBarMoved();
            return;
        }

        if (FuseChainHost.Shared is { Playing: true, Song: { } fuseSong } fuse)
        {
            double seconds = playhead.Now(fuse.PositionSeconds, now);
            double bar = SongPlaces.BarsAt(soundingProject, seconds);
            fuseSong.SetPlayBar(bar);
            if (ReferenceEquals(fuseSong, ActiveSong)) Tempo.ShowPlaying(SongPlaces.TempoAt(soundingProject, bar));
            RenderTrace.PlayBarMoved();
            return;
        }

        playhead.Reset();
    }
}
