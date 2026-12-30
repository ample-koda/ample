using System.IO;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// Pulse through the segment engine: a song (or its project) that says <c>pulse.mode exact</c>, <c>dynamic</c> or <c>quick</c> plays its master from there
/// instead of the live tree (<c>jam</c>, the default). It starts at once and seeks; the knobs and the jam of the live tree do not work in it: an edit opens the session again on
/// the new text and goes on at the place that is heard (FuseChainHost.SegmentEdits.cs). It has no block meters (the segments are rendered by the engine, no live stage is metered).
/// </summary>
public sealed partial class FuseChainHost
{
    private PulseSession? segmentSession;
    private SegmentVoice? segmentVoice;
    private CancellationTokenSource? segmentOpening;
    private System.Windows.Threading.DispatcherTimer? startWatch;
    private int startsLogged;

    /// <summary>Gets or sets what is asked before the segment engine opens a song (the sample check): false stops the Play.</summary>
    internal Func<bool>? SampleGate { get; set; }

    /// <summary>Gets or sets what gives the most plugins that are started a second time for edits (Settings, Plugins); null: none.</summary>
    internal Func<int>? SparePlugins { get; set; }

    /// <summary>Gets whether a segment mode has its sound in the output and is not paused.</summary>
    public bool SegmentRunning => segmentVoice is { Paused: false } && segmentSession is not null;

    /// <summary>Gets whether a segment mode is being opened and nothing sounds yet.</summary>
    public bool SegmentOpening => segmentOpening is not null && segmentVoice is null;

    /// <summary>Gets the song a Play is on its way for, before anything sounds.</summary>
    public SongDocument? OpeningSong => pendingSong;

    /// <summary>Gets whether the song plays, or is opening, through the segment engine.</summary>
    public bool SegmentMode => segmentVoice is not null || segmentOpening is not null;

    // the song a Play is on its way for (its settings are read, or the engine opens it): nothing sounds yet, so the window's general stop does not see it
    private SongDocument? pendingSong;
    private int playCancels;   // counted by CancelPendingPlay, looked at by the live tree after it prepared its notes

    /// <summary>The person stops, or closes a song: a Play that has not sounded yet is given up. Not part of the stop the host asks for itself when it starts.</summary>
    /// <param name="song">The song that closes, or null for any.</param>
    public void CancelPendingPlay(SongDocument? song = null)
    {
        if (pendingSong is null || (song is not null && !ReferenceEquals(song, pendingSong))) return;
        if (segmentVoice is not null || voice is not null) return;   // it sounds: the ordinary stop ends it
        pendingSong = null;
        playCancels++;
        CancelBuilds();
        version++;
        segmentOpening?.Cancel();
        segmentOpening = null;
        EndPulse();
        StatusChanged?.Invoke("Stopped.");
    }

    /// <summary>Whether jam plays a long convolution live (<c>pulse.reverb</c>); null (the settings are missing or cannot be read) gives the setting's default.</summary>
    /// <param name="options">The song's resolved options, or null.</param>
    /// <returns>The value for <see cref="FusePlan.LongConvolution"/>.</returns>
    internal static bool LongConvolutionFor(PulseOptions? options) => (options ?? PulseOptions.Default).ReverbDirect;

    // the Pulse start: by the settings, the segment engine or the live tree
    private async Task StartPulseAsync(SongDocument song, string master)
    {
        long mine = ++version;
        pendingSong = song;
        FusePlan.LongConvolution = LongConvolutionFor(null);   // per song: settings that cannot be read give the default, not the last song's value
        if (session() is StudioSession studio)
        {
            // the text is read here, on the UI thread: the editor belongs to it, and a read from the pool threw, so no segment mode ever started (fixed 2026-12-13)
            string text = song.Text;
            try
            {
                // one parse for play of this text, shared with the notes made on open and the tree (Pulse's own; the song was read twice more here)
                IFuseProject parser = Project() ?? studio;
                // a sequence changed a moment ago is on the disk before the song is read; when it cannot be written the person is told what plays
                if (await studio.Sequences.SettleAsync() is { } unwritten)
                {
                    Log("warning", "Pulse plays the file as it is on the disk: " + unwritten, null);
                }

                AmpleDocument parsed = await Task.Run(() => parser.ParseForPlay(text));
                Trace?.Invoke("start: parsed");
                PulseOptions options = await studio.PulseOptionsAsync(parsed);
                Trace?.Invoke("start: options");
                if (mine != version || !pulse) return;
                FusePlan.LongConvolution = LongConvolutionFor(options);
                bool mapped = PulseSession.IsMapped(parsed);
                if (options.Mode != Ample.Language.PulseMode.Jam)
                {
                    // takes float: the planner plays the take of a float block and the master reads its float input, so the segment modes play a float song too
                    if (mine != version || !pulse) return;
                    if (PulseSession.MeasuredRefusal(parsed) is { } measured)
                    {
                        // normalize and denoise need their whole input: the live tree plays them from their take, as Build does
                        Log("warning", $"Pulse {options.Mode.ToString().ToLowerInvariant()}: {measured}; the live tree plays.", null);
                    }
                    else
                    {
                        long asked = version;
                        if (SampleGate?.Invoke() == false || asked != version) return;
                        // the planner works in bars of one length: a song whose tempo or meter changes later plays its takes in these modes (Jam plays it live)
                        if (mapped) Log("info", PulseSession.MappedLine, null);
                        await StartSegmentsAsync(studio, song, master, options);
                        return;
                    }
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
            {
                Log("warning", "Pulse: the project settings could not be read, so the live tree plays: " + e.Message, null);
            }
        }

        await ListenAsync(song, master, null, 0);
    }

    private async Task StartSegmentsAsync(StudioSession studio, SongDocument song, string master, PulseOptions options)
    {
        StopChain(keepGrid: false);
        stopOthers();
        CancellationTokenSource opening = segmentOpening = new CancellationTokenSource();
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        StatusChanged?.Invoke("Pulse: opening " + Path.GetFileName(song.Path) + "…");
        if (options.Mode == Ample.Language.PulseMode.Exact) BeginExactWait(song, master, jump: false, from: null);
        string opened = song.Text;
        PulseSession made;
        try
        {
            made = await studio.OpenPulseAsync(
                opened, options, line => ui.BeginInvoke(() => Log("info", line, null, "pulse", line)), opening.Token, LiveRacksOf(song.Path));
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (Exception e)
        {
            if (!ReferenceEquals(segmentOpening, opening)) return;
            segmentOpening = null;
            string why = "Pulse cannot play this song: " + e.Message;
            Log("error", why, null);
            StatusChanged?.Invoke(why);
            return;
        }

        if (!ReferenceEquals(segmentOpening, opening))
        {
            _ = Task.Run(made.Dispose);   // stopped while it opened
            return;
        }

        segmentOpening = null;
        (int deviceRate, int channels) = StudioAudioOutput.Shared.ProbeFormat();
        SegmentVoice sound = new(made.Input, made.SampleRate, deviceRate > 0 ? deviceRate : made.SampleRate, channels > 0 ? channels : 2, options.BufferMilliseconds);
        sound.Seek(0);
        long mine = version;   // a Stop or another start while the device opens moves it on
        bool added = await StudioAudioOutput.Shared.AddAsync(sound);   // a closed device opens off the UI thread
        if (added && mine != version)
        {
            StudioAudioOutput.Shared.Remove(sound);   // stopped while the device opened
            _ = Task.Run(made.Dispose);
            return;
        }

        if (!added)
        {
            _ = Task.Run(made.Dispose);
            StatusChanged?.Invoke("The audio device cannot be opened.");
            return;
        }

        segmentSession = made;
        segmentVoice = sound;
        segmentOutput = sound;
        segmentHandOver = null;
        segmentSong = song;
        segmentText = opened;
        int spares = SparePlugins?.Invoke() ?? 0;
        // fire-and-forget-ok: it says itself what did not start, and the song plays without it
        _ = Task.Run(() => made.StartSparesAsync(spares, line => ui.BeginInvoke(() => Log("info", line, null, "pulse", line))));
        FollowSegmentEdits(studio, song, options);   // fix 4 of the live knobs: an edit is heard while it plays, from the place that is heard
        if (song.Text != opened) SegmentTextChanged();   // an edit that came while it opened
        WatchStarts(made.SampleRate);
        if (TakePendingStart() is { } start) sound.Seek((long)(start * made.SampleRate));   // the start place of the song
        StatusChanged?.Invoke($"Pulse ({options.Mode.ToString().ToLowerInvariant()}): playing {Path.GetFileName(song.Path)}.");
    }

    private SongDocument? segmentSong;

    // the log says once per start, jump or gap why the sound went on (the audio thread only counts; the line is made here)
    private void WatchStarts(int rate)
    {
        startsLogged = 0;
        if (startWatch is null)
        {
            startWatch = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            startWatch.Tick += (_, _) =>
            {
                if (segmentVoice is not { } now || now.Starts == startsLogged) return;
                startsLogged = now.Starts;
                string line = string.Create(
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Pulse: sound after {now.LastWaitMs} ms, {now.LastStartFrames / (double)segmentRate:0.0} s ready ({StartWhy(now.LastStartReason)})");
                Log("info", line, null, "pulse", line);
            };
        }

        segmentRate = rate;
        startWatch.Start();
    }

    private int segmentRate = 44100;

    private static string StartWhy(PulseStartReason reason) => reason switch
    {
        PulseStartReason.Reserve => "the reserve of pulse.buffer is ready",
        PulseStartReason.Ceiling => "the ring or the lead is full",
        PulseStartReason.End => "the rest of the song is ready",
        PulseStartReason.Patience => "the supply is slow; waited as long as allowed",
        _ => "no reserve",
    };

    // Stop, or another playback takes over
    private void StopSegments(bool keepExact = true)
    {
        exactWait = null;
        segmentOpening?.Cancel();
        segmentOpening = null;
        if ((segmentOutput ?? segmentVoice) is { } sound) StudioAudioOutput.Shared.Remove(sound);
        segmentVoice = null;
        segmentOutput = null;
        segmentHandOver = null;
        startWatch?.Stop();
        ForgetSegmentEdits(segmentSong);
        segmentSong = null;
        pendingSong = null;
        if (segmentSession is not { } open) return;
        segmentSession = null;
        bool keep = keepExact && open.Options.Keep;
        _ = Task.Run(() =>
        {
            try
            {
                if (keep) open.KeepExact(CancellationToken.None);
            }
            catch (Exception e) when (e is InvalidOperationException or NotSupportedException or IOException)
            {
                RenderTrace.Line("pulse keep: " + e.Message);
            }
            finally
            {
                open.Dispose();   // off the UI thread: it waits for the work under way
            }
        });
    }
}
