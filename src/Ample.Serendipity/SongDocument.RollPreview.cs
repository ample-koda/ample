using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The roll's own Play, as the transport of the web roll: the clip the roll shows plays in a loop through the live voice of the instrument that reads it
/// (through the note steps on the way), with the play position in the roll, while the song stays where it is. An edit of the notes, the clip's length
/// or the song (tempo, the instrument's values) is heard from the next lap. The tab and the window share it; Space in the roll window and the Play
/// button of both start and stop it. Closing the song or going to another tab stops it.
/// </summary>
public sealed partial class SongDocument
{
    private const double PreviewMaxSeconds = 30;
    private string? rollClip;   // the clip the roll shows (plain notes, a pipeline or a melody), for Play
    private DispatcherTimer? previewLap;
    private DispatcherTimer? previewHead;
    private DateTime previewStarted;
    private RollPreviewSound? previewSound;
    private readonly RollPreviewLaps previewLaps = new();
    private long previewTicket;
    private bool previewListening;

    /// <summary>Raised when the roll's Play starts or stops (true while it plays), so both Play buttons show it.</summary>
    public event Action<bool>? RollPreviewChanged;

    /// <summary>Gets whether the roll's Play plays now.</summary>
    public bool RollPreviewPlaying => previewLap is not null;

    /// <summary>Starts or stops the roll's Play.</summary>
    public void ToggleRollPreview()
    {
        if (RollPreviewPlaying) StopRollPreview();
        else _ = StartRollPreviewAsync();
    }

    private PianoRollView ShownRoll => floatRoll ?? roll;

    // what one lap is made from: the notes, the bars and the seconds, read from the roll and the song as they are now
    private sealed record PreviewShape(AmpleDocument Doc, IReadOnlyList<ToolNote> Notes, double BeatsPerBar, int Bars, double Seconds, double BarSeconds, string Key,
        ProjectInfo? Map = null, AmpleDocument? Written = null, int WrittenBars = 0);

    private PreviewShape? ShapeNow()
    {
        if (AsPlayed is not { } doc) return null;
        PianoRollView view = ShownRoll;
        IReadOnlyList<ToolNote> notes = view.AllNotes;
        double tempo = doc.Project?.Tempo is > 0 and { } t ? t : 120;
        double beatsPerBar = view.BeatsPerBar > 0 ? view.BeatsPerBar : 4;
        double beats = notes.Count == 0 ? view.LengthBeats : Math.Max(view.LengthBeats, notes.Max(n => n.Start + n.Length));
        int bars = Math.Max(1, (int)Math.Ceiling(beats / beatsPerBar - 1e-9));
        double seconds = Math.Min(PreviewMaxSeconds, bars * beatsPerBar * 60 / tempo);
        string key = RollPreviewLaps.KeyOf(notes, doc.Text, beatsPerBar, view.LengthBeats);
        if (SongPlaces.Changes(doc.Project)) return MappedShape(doc, view.Grid, notes, beats, key);
        return new PreviewShape(doc, notes, beatsPerBar, bars, seconds, beatsPerBar * 60 / tempo, key);
    }

    // a song whose tempo or meter changes: the lap follows the song from the bar where the clip starts. The live voice counts in one tempo, the one of the start,
    // so every note is put where its seconds lie in that tempo, after the note steps ran on the bars as the song has them;
    // only what the instrument itself times by the tempo keeps the tempo of the start.
    private PreviewShape MappedShape(AmpleDocument doc, RollBars grid, IReadOnlyList<ToolNote> notes, double beats, string key)
    {
        BlockNode? clip = doc.Blocks.FirstOrDefault(b => b.Name == rollClip);
        ProjectInfo here = SongPlaces.From(doc.Project, clip is null ? 1 : SongPlaces.Origin(clip))!;
        double tempo = here.Tempo > 0 ? here.Tempo : 120;
        double seconds = Math.Min(PreviewMaxSeconds, SongPlaces.SecondsAt(here, Math.Max(1, grid.Count(beats)) + 1));
        int bars = Math.Max(1, (int)Math.Ceiling((seconds * tempo / 60 / here.BeatsPerBar) - 1e-9));
        AmpleDocument steady = doc.WithProject(here with { Timeline = null });
        return new PreviewShape(steady, notes, here.BeatsPerBar, bars, seconds, here.BeatsPerBar * 60 / tempo, key, here, doc, Math.Max(1, grid.Count(beats)));
    }

    private async Task StartRollPreviewAsync()
    {
        StopRollPreview();
        long mine = ++previewTicket;
        if (rollClip is not { } clip || ShapeNow() is not { } shape)
        {
            StatusChanged?.Invoke("No clip in the piano roll.");
            return;
        }

        if (shape.Notes.Count == 0)
        {
            StatusChanged?.Invoke($"{clip} has no notes to play.");
            return;
        }

        (byte[]? wav, string? why) = await RenderPreviewAsync(clip, shape);
        if (mine != previewTicket || closed) return;
        if (wav is null)
        {
            StatusChanged?.Invoke($"Cannot play {clip}: {why}.");
            return;
        }

        previewSound = new RollPreviewSound(wav, shape.Seconds, shape.BarSeconds, shape.Map);
        previewLaps.Started(shape.Key);
        WatchSongForPreview(true);
        previewLap = new DispatcherTimer(DispatcherPriority.Send) { Interval = TimeSpan.FromSeconds(shape.Seconds) };
        previewLap.Tick += (_, _) => PreviewLap(clip);
        previewHead = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(30) };
        previewHead.Tick += (_, _) => ShowPreviewHead();
        PlayPreviewWav();
        previewLap.Start();
        previewHead.Start();
        RollPreviewChanged?.Invoke(true);
        StatusChanged?.Invoke(shape.Seconds >= PreviewMaxSeconds ? $"Playing the first {PreviewMaxSeconds:0} seconds of {clip}." : $"Playing {clip}.");
    }

    private void PlayPreviewWav()
    {
        if (previewSound is null) return;
        previewStarted = DateTime.UtcNow;
        NotePreview.Shared.PlaySound(previewSound.Wav, 60, 127);
    }

    // a lap ends: a sound that landed takes over with its own length; without notes Play stops; a change is rendered for a later lap
    private void PreviewLap(string clip)
    {
        if (ShapeNow() is not { } shape || shape.Notes.Count == 0)
        {
            StopRollPreview();
            StatusChanged?.Invoke($"{clip} has no notes to play.");
            return;
        }

        if (previewLaps.TakeNext() is { } next)
        {
            previewSound = next;
            if (previewLap is { } lap && lap.Interval != TimeSpan.FromSeconds(next.Seconds)) lap.Interval = TimeSpan.FromSeconds(next.Seconds);
        }

        PlayPreviewWav();
        if (previewLaps.Changed(shape.Key) is not { } number) return;
        long mine = previewTicket;
        // fire-and-forget-ok: the render hands every failure it knows back as a reason, and RenderLapAsync stops Play with it
        _ = RenderLapAsync(mine, number, clip, shape);
    }

    private async Task RenderLapAsync(long mine, long number, string clip, PreviewShape shape)
    {
        (byte[]? wav, string? why) = await RenderPreviewAsync(clip, shape);
        if (mine != previewTicket || closed) return;
        if (wav is not null)
        {
            previewLaps.Landed(number, new RollPreviewSound(wav, shape.Seconds, shape.BarSeconds, shape.Map));
            return;
        }

        if (!previewLaps.IsNewest(number)) return;
        StopRollPreview();
        StatusChanged?.Invoke($"Cannot play {clip}: {why}.");
    }

    private void ShowPreviewHead()
    {
        if (previewSound is not { BarSeconds: > 0 } sound) return;
        double elapsed = Math.Min((DateTime.UtcNow - previewStarted).TotalSeconds, sound.Seconds);
        double bar = sound.Map is { } map ? SongPlaces.BarsAt(map, elapsed) : 1 + (elapsed / sound.BarSeconds);
        roll.SetPlayBar(bar);
        floatRoll?.SetPlayBar(bar);
    }

    /// <summary>Stops the roll's Play.</summary>
    public void StopRollPreview()
    {
        previewTicket++;
        previewLaps.Stopped();
        bool was = previewLap is not null;
        previewLap?.Stop();
        previewLap = null;
        previewHead?.Stop();
        previewHead = null;
        previewSound = null;
        WatchSongForPreview(false);
        if (!was) return;
        NotePreview.Shared.StopAll();
        roll.SetPlayBar(null);
        floatRoll?.SetPlayBar(null);
        RollPreviewChanged?.Invoke(false);
    }

    private Task<(byte[]? Wav, string? Why)> RenderPreviewAsync(string clip, PreviewShape shape)
    {
        AmpleDocument doc = shape.Doc;
        SpecData spec = Spec;
        string root = ProjectRoot;
        int rate = Ample.Engine.Engine.BuildEngine.Clock(doc).Rate;
        return Task.Run<(byte[]?, string?)>(() =>
        {
            if (RollAudition.RouteOf(doc, clip, spec) is not { } route) return (null, "no instrument reads these notes");
            BlockNode instrument = route.Instrument;
            if (StreamingInstruments.TakeReason(instrument, root, Ample.Audio.Engine.DrumKitSources.VoiceBlocks(doc.Blocks)) is { } reason) return (null, reason);
            try
            {
                byte[] json;
                if (shape is { Map: { } map, Written: { } written })
                {
                    // the steps count in the bars of the song as the build does; the live voice then gets every note at its seconds
                    ClipBars clipBars = ClipBars.Of(written.Project, written.Blocks.FirstOrDefault(b => b.Name == clip) is { } block ? SongPlaces.Origin(block) : 1);
                    json = RollClipNotes.Through(spec, root, written, route.Steps, RollClipNotes.Json(shape.Notes, clipBars), rate, shape.WrittenBars);
                    double tempo = map.Tempo > 0 ? map.Tempo : 120;
                    json = RollClipNotes.Placed(json, clipBars, q => SongPlaces.SecondsAt(map, SongPlaces.BarsOfQuarters(map, q)) * tempo / 60, shape.BeatsPerBar);
                }
                else
                {
                    json = RollClipNotes.Through(spec, root, doc, route.Steps, RollClipNotes.Json(shape.Notes, shape.BeatsPerBar), rate, shape.Bars);
                }

                IStreamingInstrument? twin = FuseInstruments.Create(spec, root, doc, instrument, json, rate);
                return twin is null ? (null, $"{instrument.Name} has no live voice") : (RollAudition.Wav(twin, rate, shape.Seconds), null);
            }
            catch (Exception ex) when (ex is Ample.Core.Abstractions.AmpleException or System.IO.IOException or System.IO.InvalidDataException or ArgumentException)
            {
                return (null, ex.Message);
            }
        });
    }

    // the song starts to play: the roll's Play stops (one sound at a time)
    private void WatchSongForPreview(bool on)
    {
        if (on == previewListening) return;
        previewListening = on;
        if (on) StudioAudioOutput.Shared.VoiceAdded += OnPreviewSongVoice;
        else StudioAudioOutput.Shared.VoiceAdded -= OnPreviewSongVoice;
    }

    private void OnPreviewSongVoice(IAudioVoice voice)
    {
        if (voice.Name == NotePreview.VoiceName) return;
        Dispatcher.BeginInvoke(StopRollPreview);
    }

    // a Play button of the roll (tab or window): it starts and stops the roll's Play and shows which; it listens only while it is on screen,
    // so a closed roll window leaves no handler behind
    private Button PreviewButton()
    {
        Button button = new() { Content = "▶ Play", Margin = new Thickness(0, 0, 4, 0), Padding = new Thickness(10, 1, 10, 1), Height = 22, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
        button.ToolTip = "Play the clip in a loop with its instrument (Space in the roll window)";
        System.Windows.Automation.AutomationProperties.SetName(button, "Play the clip");
        button.Click += (_, _) => ToggleRollPreview();
        void Show(bool playing) => button.Content = playing ? "■ Stop" : "▶ Play";
        button.Loaded += (_, _) =>
        {
            RollPreviewChanged -= Show;
            RollPreviewChanged += Show;
            Show(RollPreviewPlaying);
        };
        button.Unloaded += (_, _) => RollPreviewChanged -= Show;
        return button;
    }

    /// <summary>Gets how many Play buttons listen to the roll's Play (for the tests of closing the roll window).</summary>
    internal int PreviewListeners => RollPreviewChanged?.GetInvocationList().Length ?? 0;
}
