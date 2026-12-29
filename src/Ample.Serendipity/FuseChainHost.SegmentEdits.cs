using System.Globalization;
using System.IO;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The order of the edits of a song that plays in a segment mode (exact, dynamic, quick; fix 4 of the live knobs): every edit asks for the session to be
/// opened again on the new text, one opening at a time; an opening whose text is no longer the newest is not heard, and a newer one starts after it.
/// </summary>
public sealed class SegmentEdits
{
    private int asked;
    private int opening = -1;

    /// <summary>Gets whether an opening is under way.</summary>
    public bool Busy => opening >= 0;

    /// <summary>An edit came: the newest text is now this ticket.</summary>
    /// <returns>The ticket of the edit.</returns>
    public int Edited() => ++asked;

    /// <summary>Starts an opening for the newest edit, unless one is under way (it is followed by another when it ends).</summary>
    /// <param name="ticket">The ticket the opening is for.</param>
    /// <returns>True when an opening starts now.</returns>
    public bool TryStart(out int ticket)
    {
        ticket = asked;
        if (Busy || asked == 0) return false;
        opening = asked;
        return true;
    }

    /// <summary>An opening ended (made or failed).</summary>
    /// <param name="ticket">Its ticket.</param>
    /// <returns>True when what it made may be heard: no newer edit came meanwhile.</returns>
    public bool Ended(int ticket)
    {
        if (opening == ticket) opening = -1;
        return ticket == asked;
    }

    /// <summary>Gets whether an edit came after the given ticket (another opening is due).</summary>
    /// <param name="ticket">The ticket.</param>
    /// <returns>True when a newer edit waits.</returns>
    public bool Newer(int ticket) => asked > ticket;

    /// <summary>Forgets everything (the song stops or another plays).</summary>
    public void Reset()
    {
        asked = 0;
        opening = -1;
    }

    /// <summary>A place in the song as the status line says it, minutes and seconds.</summary>
    /// <param name="frame">The frame.</param>
    /// <param name="rate">The rate.</param>
    /// <returns>The text, as 1:05.</returns>
    public static string Place(long frame, int rate)
    {
        long seconds = rate > 0 ? Math.Max(0, frame) / rate : 0;
        return string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}");
    }
}

/// <summary>The segment modes take an edit while they play: the session is opened again on the new text and goes on at the place that is heard.</summary>
public sealed partial class FuseChainHost
{
    private readonly SegmentEdits segmentEdits = new();
    private IAudioVoice? segmentOutput;   // what is in the output for the segment mode: the voice, or a hand-over that holds the old and the new one
    private SegmentHandOver? segmentHandOver;
    private System.Windows.Threading.DispatcherTimer? segmentEditWait;
    private PulseOptions? segmentOptions;
    private string segmentText = string.Empty;   // the text of the session that sounds
    private StudioSession? segmentStudio;

    /// <summary>Gets or sets how long the text must rest before a segment mode takes an edit.</summary>
    internal static TimeSpan SegmentEditDelay { get; set; } = TimeSpan.FromMilliseconds(600);

    // StartSegmentsAsync: the song that sounds now takes its edits while it plays
    private void FollowSegmentEdits(StudioSession studio, SongDocument song, PulseOptions options)
    {
        segmentEdits.Reset();
        segmentStudio = studio;
        segmentOptions = options;
        song.TextChanged -= SegmentTextChanged;
        song.TextChanged += SegmentTextChanged;
    }

    // StopSegments: nothing follows the edits any more
    private void ForgetSegmentEdits(SongDocument? song)
    {
        if (song is not null) song.TextChanged -= SegmentTextChanged;
        segmentEditWait?.Stop();
        segmentEdits.Reset();
        segmentStudio = null;
        segmentOptions = null;
    }

    /// <summary>How long the text rests before an edit is taken.</summary>
    /// <param name="whole">Whether the edit is finished: a plugin window waited for the hand before it wrote.</param>
    /// <returns>The wait.</returns>
    internal static TimeSpan EditWait(bool whole) => whole ? TimeSpan.FromMilliseconds(1) : SegmentEditDelay;

    private void SegmentTextChanged()
    {
        if (segmentVoice is null || segmentSession is null) return;
        segmentEdits.Edited();
        if (segmentEditWait is null)
        {
            segmentEditWait = new System.Windows.Threading.DispatcherTimer { Interval = SegmentEditDelay };
            segmentEditWait.Tick += (_, _) =>
            {
                segmentEditWait.Stop();
                _ = ReopenSegmentsAsync();
            };
        }

        segmentEditWait.Stop();
        segmentEditWait.Interval = EditWait(segmentSong?.EditIsWhole == true);
        segmentEditWait.Start();
    }

    // the frame that is heard: while an edit takes over, the new session has no place of its own yet
    private long SegmentPlace => segmentHandOver?.Place ?? segmentSession?.Input.Place ?? 0;

    // UI thread: opens the session again on the newest text and hands the sound over at the place that is heard; the old sound plays on meanwhile
    private async Task ReopenSegmentsAsync()
    {
        if (segmentStudio is not { } studio || segmentOptions is not { } options || segmentSong is not { } song || segmentVoice is null) return;
        if (!segmentEdits.TryStart(out int ticket)) return;
        long mine = version;
        string mode = options.Mode.ToString().ToLowerInvariant();
        string name = Path.GetFileName(song.Path);
        StatusChanged?.Invoke($"Pulse ({mode}): applying the edit at {SegmentEdits.Place(SegmentPlace, segmentRate)}…");
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        PulseSession? made = null;
        string? failed = null;
        string opened = song.Text, playing = segmentText;
        Func<long, long>? placeOf = null;   // at another tempo the same bar is another frame
        try
        {
            made = await studio.OpenPulseAsync(opened, options, line => ui.BeginInvoke(() => Log("info", line, null, "pulse", line)), racks: LiveRacksOf(song.Path));
            placeOf = await Task.Run(() => PlaceAfter(studio.Parse(playing), studio.Parse(opened), made.SampleRate));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            failed = e.Message;
        }

        bool newest = segmentEdits.Ended(ticket);
        bool same = mine == version && ReferenceEquals(segmentSong, song);
        if (made is null)
        {
            if (!same) return;
            Log("warning", $"Pulse ({mode}): the edit cannot play ({failed}); the sound before it plays on.", null);
            StatusChanged?.Invoke($"Pulse ({mode}): the edit cannot play; the sound before it plays on.");
            if (segmentEdits.Newer(ticket)) _ = ReopenSegmentsAsync();
            return;
        }

        // one hand-over at a time: a newer edit waits until the one before it plays alone (the session it replaces is let go then)
        for (int waits = 0; segmentHandOver is { Done: false } && waits < 750 && mine == version; waits++) await Task.Delay(20);

        SettleHandOver();

        // the check and the hand-over are one step on the UI thread, with no await between: the newest text, the same voice and song, no stop or other start
        // since; the place is read here, at the swap, and the new sound skips on to wherever the old one is when it is ready
        if (!newest || mine != version || !ReferenceEquals(segmentSong, song) || segmentVoice is not { } old || segmentSession is not { } was
            || (segmentOutput ?? old) is not { } heard)
        {
            _ = Task.Run(made.Dispose);
            if (same && segmentEdits.Newer(ticket)) _ = ReopenSegmentsAsync();
            return;
        }

        long at = placeOf?.Invoke(was.Input.Place) ?? was.Input.Place;
        (int deviceRate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        int rate = deviceRate > 0 ? deviceRate : made.SampleRate;
        SegmentVoice sound = new(made.Input, made.SampleRate, rate, channels > 0 ? channels : 2, options.BufferMilliseconds)
        {
            Paused = old.Paused,
        };
        sound.Seek(at);
        SegmentHandOver handOver = new(heard, was.Input, sound, channels > 0 ? channels : 2, fadeFrames: rate / 100, patienceFrames: 15L * rate, placeOf);
        if (!StudioAudioOutput.Shared.Replace(heard, handOver))
        {
            _ = Task.Run(made.Dispose);
            return;
        }

        segmentOutput = handOver;
        segmentHandOver = handOver;
        segmentVoice = sound;
        segmentSession = made;
        segmentText = opened;
        WatchStarts(made.SampleRate);
        _ = LetGoAfterAsync(handOver, was);
        StatusChanged?.Invoke($"Pulse ({mode}): the edit is heard from {SegmentEdits.Place(at, made.SampleRate)} in {name}.");
        if (segmentEdits.Newer(ticket)) _ = ReopenSegmentsAsync();
    }

    /// <summary>Where a frame of the song lies after an edit of its tempo or meter.</summary>
    /// <param name="was">The song before.</param>
    /// <param name="now">The song after.</param>
    /// <param name="rate">The rate of the frames.</param>
    /// <returns>The place, or null when the bar lines did not move.</returns>
    internal static Func<long, long>? PlaceAfter(AmpleDocument was, AmpleDocument now, int rate)
    {
        if (!TempoChanged(was, now)) return null;
        SongClock before = SongClock.Of(was.Project, rate), after = SongClock.Of(now.Project, rate);
        return frame => Math.Max(0, (long)Math.Round(after.FrameAt(before.BarsAt(frame))));
    }

    // UI thread: a hand-over that is done leaves the output for its new voice in one step, so an edit never wraps the one before it (review round 2)
    private void SettleHandOver()
    {
        if (segmentOutput is not { } now || SegmentHandOver.Settled(now) is not SegmentVoice alone || ReferenceEquals(alone, now)) return;
        if (!StudioAudioOutput.Shared.Replace(now, alone)) return;
        segmentOutput = alone;
        segmentHandOver = null;
    }

    // UI thread: the old session is let go once the new sound plays alone, or the hand-over left the output (a stop); a moment later, so no buffer reads it
    private async Task LetGoAfterAsync(SegmentHandOver handOver, PulseSession old)
    {
        while (!handOver.Done && ReferenceEquals(segmentOutput, handOver)) await Task.Delay(50);
        if (ReferenceEquals(segmentOutput, handOver)) SettleHandOver();
        await Task.Delay(200);
        await Task.Run(old.Dispose);
    }
}
