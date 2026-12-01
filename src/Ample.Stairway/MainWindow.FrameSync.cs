using System.Diagnostics;
using System.Windows;
using Ample.Stairway.Playback;

namespace Ample.Stairway;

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
            TimeText.Text = $"{at:m\\:ss} / {length:m\\:ss}";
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

    // the 24 Hz tick: the glow of the Fuse and Pulse buttons follows the music (a swell on each beat for Pulse, the smoothed level for Fuse); idle when nothing plays
    private void GlowTick()
    {
        bool fusePlays = FuseChainHost.Shared is { Playing: true };
        if (!audio.Playing && !fusePlays)
        {
            lastGlowBeat = -1;
            smoothLevel = 0;
            ModeGlow.Idle(FuseModeButton);
            ModeGlow.Idle(PulseModeButton);
            return;
        }

        double seconds = audio.Playing ? audio.Position.TotalSeconds : FuseChainHost.Shared!.PositionSeconds;
        double peak = audio.Playing ? audio.CurrentPeak : StudioAudioOutput.Shared.Peak;
        smoothLevel = GlowMusic.Smooth(smoothLevel, peak);
        ModeGlow.SetLevel(FuseModeButton, smoothLevel);
        GlowMusic.BeatPosition beat = GlowMusic.At(seconds, tempo, beatsPerBar);
        if (beat.BeatIndex != lastGlowBeat)
        {
            lastGlowBeat = beat.BeatIndex;
            ModeGlow.OnBeat(PulseModeButton, beat.OnBar, TimeSpan.FromSeconds(60.0 / Math.Max(1, tempo)));
        }
    }
}
