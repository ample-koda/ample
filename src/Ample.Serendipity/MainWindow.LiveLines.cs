using System.IO;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity;

/// <summary>
/// Live mute and solo of the Playlist (L1.6, W60): when the song was built from the text in view, the take of every line plays at once through
/// <see cref="LineMixVoice"/> and a change of mute or solo only changes its gains, without a build. What comes after the mixer (bus effects, the master
/// chain) is not applied, and the status line says so. Without a fitting build the Playlist falls back to building the preview (exact, slower).
/// </summary>
public partial class MainWindow
{
    private LineMixVoice? liveLines;
    private SongDocument? liveLinesDoc;
    private string liveLinesKey = string.Empty;
    private string liveLinesText = string.Empty;   // the text the loaded takes belong to (Z48)
    private System.Windows.Threading.DispatcherTimer? liveLinesClock;   // moves the playhead of the Playlist while the lines play

    /// <summary>Plays the lines live with these mute and solo, or changes the gains when they already play; false when it cannot (no fitting build).</summary>
    private bool TryLiveLines(SongDocument doc, IReadOnlyList<(string Line, string Block)> lines, IReadOnlySet<string> muted, IReadOnlySet<string> solo)
    {
        string key = string.Join("|", muted.Order(StringComparer.Ordinal)) + "/" + string.Join("|", solo.Order(StringComparer.Ordinal));
        if (liveLines is not null && ReferenceEquals(liveLinesDoc, doc) && doc.Text != liveLinesText)
        {
            StopLiveLines();   // Z48: the takes belong to another text: a new build, never the old takes under a new routing
        }

        if (liveLines is { } playing && ReferenceEquals(liveLinesDoc, doc))
        {
            if (key == liveLinesKey)
            {
                StopLiveLines();   // the same choice again: Hear works as a switch
                Status.Text = "Stopped the preview.";
                return true;
            }

            playing.SetLineGains(LineMixVoice.GainsOf(lines.Select(l => l.Line), muted, solo));
            liveLinesKey = key;
            Status.Text = "Preview, not the song: mute and solo changed at once (the lines without what comes after the mixer).";
            return true;
        }

        if (!ReferenceEquals(doc, playingSong) || doc.Text != wavesText || playingWaves is not { } waves || session is not { } current || lines.Count == 0) return false;
        List<WaveSource> sources = [];
        foreach ((string _, string block) in lines)
        {
            if (waves.FirstOrDefault(w => w.Block == block) is not { } w) return false;   // a line without a take: build the preview instead
            sources.Add(w);
        }

        StopAudio();
        (int rate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        List<(string, TakeStream)> streams = [];
        try
        {
            for (int i = 0; i < lines.Count; i++)
            {
                Stream wav = current.OpenBlockSound(sources[i], CancellationToken.None);
                streams.Add((lines[i].Line, new TakeStream(new WaveFileReader(wav), rate, channels, lines[i].Line)));
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or FormatException or UnauthorizedAccessException)
        {
            foreach ((_, TakeStream s) in streams) s.Dispose();
            return false;
        }

        LineMixVoice voice = new(streams, "playlist lines");
        voice.SetLineGains(LineMixVoice.GainsOf(lines.Select(l => l.Line), muted, solo));
        if (!StudioAudioOutput.Shared.Add(voice))
        {
            voice.Dispose();
            return false;
        }

        liveLines = voice;
        liveLinesDoc = doc;
        liveLinesKey = key;
        liveLinesText = doc.Text;
        doc.TextChanged += LiveLinesTextChanged;
        doc.ShowSoloPlay(doc.PlaylistMixBlock, 0);   // the Hear button shows its stop sign
        liveLinesClock = new() { Interval = TimeSpan.FromMilliseconds(40) };
        liveLinesClock.Tick += (_, _) => doc.ShowPreviewPosition((double)voice.Frame / rate);
        liveLinesClock.Start();
        Status.Text = "Preview, not the song: the lines play live, mute and solo change at once (without what comes after the mixer).";
        return true;
    }

    // M or S of a line in the Playlist: heard at once in what plays now
    private void HearLineMarks(SongDocument doc, bool byHand)
    {
        if (liveLines is not null && ReferenceEquals(liveLinesDoc, doc))
        {
            if (byHand) doc.PreviewLinesAgain();
            return;
        }

        LineMarksHeard heard = FuseChainHost.Shared?.HearLines(doc) ?? LineMarksHeard.NotPlaying;
        if (!byHand) return;
        bool plays = heard == LineMarksHeard.FromTake || (ReferenceEquals(doc, playingSong) && audio.Playing);
        Status.Text = doc.LineMarksText + (doc.SilentInputs().Count == 0 ? "."
            : heard == LineMarksHeard.Heard ? " (the song is not changed)."
            : plays ? ", but not in what plays now. Hear plays the lines."
            : ". Hear plays the lines.");
    }

    // Z48: an edit of the song stops the preview at once (the takes no longer match the text); Hear again builds it
    private void LiveLinesTextChanged()
    {
        if (liveLines is null || liveLinesDoc is not { } doc || doc.Text == liveLinesText) return;
        StopLiveLines();
        Status.Text = "The song changed: the preview stopped. Hear again plays the new text.";
    }

    private void StopLiveLines()
    {
        if (liveLines is not { } voice) return;
        if (liveLinesDoc is { } shown) shown.TextChanged -= LiveLinesTextChanged;
        StudioAudioOutput.Shared.Remove(voice);
        voice.Dispose();
        liveLinesClock?.Stop();
        liveLinesClock = null;
        liveLinesDoc?.ShowPreviewPosition(null);
        liveLinesDoc?.ShowSoloPlay(null, 0);
        liveLines = null;
        liveLinesDoc = null;
        liveLinesKey = string.Empty;
    }
}
