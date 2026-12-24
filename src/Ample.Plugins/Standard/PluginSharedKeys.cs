using System.Collections.Concurrent;
using Ample.Audio.Live;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// The keys on the one running plugin of a block (plan M25, "Shared with the song"). The session of the block is the instance: the song plays it, its window edits it and
/// the keys play it. While the song asks it for blocks, the keys go into those blocks and are heard in the song; else a thread of its own asks for blocks, and only while
/// a key sounds, so a song that is paused stays where it is. It never starts a second instance: it finds the session or makes the one the song will use.
/// </summary>
public sealed class PluginSharedKeys : ISharedKeys
{
    private const int RingFrames = 1 << 15;
    private const double BendRange = 2;   // the semitones of a full wheel in a plugin that is not told otherwise

    private static readonly ConcurrentDictionary<PluginSharedKeys, byte> Open = new();

    private readonly Func<CancellationToken, PluginLiveSession> open;
    private readonly string root;
    private readonly string block;
    private readonly int rate;
    private readonly PluginLead lead;
    private readonly int fixedLead;
    private readonly float[] ring = new float[RingFrames * 2];
    private readonly AutoResetEvent wake = new(false);
    private readonly CancellationTokenSource stop = new();
    private readonly PluginFeed? text;
    private PluginNotes? notes;
    private long produced;
    private long position;
    private int latency;
    private int underruns;
    private int disposed;

    /// <summary>Initializes a new instance of the <see cref="PluginSharedKeys"/> class.</summary>
    /// <param name="root">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="open">Finds or starts the session, on the thread of the keys.</param>
    /// <param name="rate">The rate it runs at.</param>
    /// <param name="deviceBufferFrames">The frames of a buffer of the device; 0 for the long, fixed buffer of Safe mode.</param>
    /// <param name="text">What the text of the song says of the block, or null.</param>
    internal PluginSharedKeys(string root, string block, Func<CancellationToken, PluginLiveSession> open, int rate, int deviceBufferFrames, PluginFeed? text = null)
    {
        (this.root, this.block, this.open, this.rate, this.text) = (root, block, open, rate, text);
        lead = new PluginLead(PluginLead.BlockFor(Math.Max(1, deviceBufferFrames)), TimeProvider.System);
        fixedLead = deviceBufferFrames <= 0 ? 8192 : 0;
        Open[this] = 0;
        PluginAside.StartLong(Run, "keys of " + block, stop.Token);
    }

    /// <summary>Raised with the project and the block when a key sounds in the song. On any thread.</summary>
    public static event Action<string, string>? Joined;

    /// <inheritdoc/>
    public long DelayFrames => Lead + Volatile.Read(ref latency) + (Volatile.Read(ref notes)?.Late ?? 0);

    /// <inheritdoc/>
    public bool InSong => Volatile.Read(ref notes)?.InSong == true;

    /// <inheritdoc/>
    public bool Sounds => Volatile.Read(ref notes)?.KeysNeed == true;

    private int Lead => fixedLead > 0 ? fixedLead : lead.LeadFrames;

    /// <summary>The keys on the plugin of a block.</summary>
    /// <param name="block">The block, with the name it has in the song.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="rate">The rate of the song.</param>
    /// <param name="tempo">The tempo.</param>
    /// <param name="seed">The seed the build gives the block.</param>
    /// <param name="songVersion">The version of the song: a VST3 plugin in an older one keeps the old host.</param>
    /// <returns>The keys, or null when the plugin is not here or is no instrument.</returns>
    public static PluginSharedKeys? Create(BlockNode block, string projectRoot, int rate, double tempo, ulong seed, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (Environment.GetEnvironmentVariable("AMPLE_PLUGIN_LIVE") == "0") return null;
        if (PluginCatalog.Find(block, songVersion) is not { Kind: "instrument" } plugin) return null;
        PluginFeed text = new(PluginFollow.ValuesOf(plugin, block, []), StandardHost.Value(block, "state"), TimeSpan.Zero, _ => { });
        return new PluginSharedKeys(
            projectRoot, block.Name, token => PluginLiveInstrument.SessionOf(plugin, block, projectRoot, rate, tempo, seed, token), rate,
            PluginLiveInstrument.LeadFramesFor(projectRoot), text);
    }

    /// <summary>The text of the song changed: the running plugin takes the parameters and the state that differ (the twin of the song does so too when it plays).</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block now.</param>
    /// <param name="songVersion">The version of the song: a VST3 plugin in an older one keeps the old host.</param>
    public static void Written(string projectRoot, BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (PluginCatalog.Find(block, songVersion) is { } plugin) Written(projectRoot, block, plugin);
    }

    /// <inheritdoc/>
    public void NoteOn(int pitch, int velocity, long ticks) => Play(new KeyStep(KeyAct.On, pitch, velocity, 0, ticks));

    /// <inheritdoc/>
    public void NoteOff(int pitch, long ticks) => Play(new KeyStep(KeyAct.Off, pitch, 0, 0, ticks));

    /// <inheritdoc/>
    public void Control(int controller, int value, long ticks) => Play(new KeyStep(KeyAct.Control, Math.Clamp(controller, 0, 127), value, 0, ticks));

    /// <inheritdoc/>
    public void Bend(double semitones, long ticks) => Play(new KeyStep(KeyAct.Bend, 0, 0, Math.Clamp(semitones / BendRange, -1, 1), ticks));

    /// <inheritdoc/>
    public void Press(int pitch, int value, long ticks) =>
        Play(new KeyStep(pitch < 0 ? KeyAct.Pressure : KeyAct.Poly, Math.Max(0, pitch), 0, value / 127.0, ticks));

    /// <inheritdoc/>
    public void Rest(long ticks) => Play(new KeyStep(KeyAct.Rest, 0, 0, 0, ticks));

    /// <inheritdoc/>
    public void Render(Span<float> stereo, int frames)
    {
        long from = position, have = Volatile.Read(ref produced);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = frame < have;
            int at = (int)(frame % RingFrames) * 2;
            stereo[i * 2] = there ? ring[at] : 0;
            stereo[(i * 2) + 1] = there ? ring[at + 1] : 0;
        }

        if (from + frames > have && Sounds && !InSong) Interlocked.Increment(ref underruns);
        Volatile.Write(ref position, from + frames);
        wake.Set();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        Open.TryRemove(this, out _);
        if (Volatile.Read(ref notes) is { } mine)
        {
            mine.Play(new KeyStep(KeyAct.Rest, 0, 0, 0, mine.Clock()));   // the session goes on: whoever asks for its next block lets the keys go
            mine.Joined -= OnJoined;
        }

        stop.Cancel();
        wake.Set();
    }

    /// <summary>As <see cref="Written(string, BlockNode, int)"/>, for a plugin that is known.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="block">The block.</param>
    /// <param name="plugin">Its plugin.</param>
    internal static void Written(string projectRoot, BlockNode block, InstalledPlugin plugin)
    {
        foreach (PluginSharedKeys keys in Open.Keys)
        {
            if (keys.text is not { } feed || keys.block != block.Name || !string.Equals(keys.root, projectRoot, StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                HashSet<string> written = [];
                Dictionary<string, double> values = PluginFollow.ValuesOf(plugin, block, written);
                byte[]? state = feed.HasState(StandardHost.Value(block, "state")) ? null : PluginState.Read(projectRoot, block);
                feed.Written(values, state, [.. plugin.Params.Where(p => written.Contains(p.Id)).Select(p => p.WireKey)]);
                keys.wake.Set();
            }
            catch (Exception ex) when (ex is AmpleException or IOException or UnauthorizedAccessException)
            {
                // the build says what is wrong with the value; the plugin plays on with what it has
            }
        }
    }

    private void Play(in KeyStep step)
    {
        Volatile.Read(ref notes)?.Play(step);   // before the plugin is there a key has nothing to play
        wake.Set();
    }

    private void OnJoined() => Joined?.Invoke(root, block);

    private void Run()
    {
        long taken = 0;
        int heard = 0;
        bool closed = false;
        CancellationToken token = stop.Token;
        while (!token.IsCancellationRequested)
        {
            if (closed && PluginLiveSessions.FindFor(root, block) is null)
            {
                token.WaitHandle.WaitOne(1000);   // the project was closed: the keys do not start its plugin again
                continue;
            }

            try
            {
                PluginLiveSession session = open(token);
                session.Notes.Rate = rate;
                session.Notes.Wanted = true;
                Volatile.Write(ref latency, session.Latency);
                session.Notes.Joined += OnJoined;
                Volatile.Write(ref notes, session.Notes);
                while (!token.IsCancellationRequested && session.State is not (PluginSessionState.Failed or PluginSessionState.Disposed)) Step(session, ref taken, ref heard, token);
                session.Notes.Joined -= OnJoined;
                closed = session.State == PluginSessionState.Disposed;
            }
            catch (Exception ex) when (ex is AmpleException or IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
            {
                // the plugin stopped or did not start; the session says so in the Build Log
            }

            Volatile.Write(ref notes, null);
            token.WaitHandle.WaitOne(1000);   // it is asked for again after a pause, together with the song
        }

        if (Volatile.Read(ref disposed) != 0) return;
        Dispose();
    }

    private void Step(PluginLiveSession session, ref long taken, ref int heard, CancellationToken token)
    {
        if (text is not null) TakeText(session, ref taken, token);
        int late = Volatile.Read(ref underruns);
        if (late != heard)
        {
            heard = late;
            lead.Underrun();
        }

        lead.Tick();
        long at = Volatile.Read(ref position), made = Volatile.Read(ref produced);
        if (made < at) made = at;   // the output ran past it: silence was heard, and it goes on from now
        if (made >= at + Lead)
        {
            wake.WaitOne(50);
            return;
        }

        int frames = lead.BlockFrames;
        float[]? audio = session.KeysBlockAsync(frames, token).GetAwaiter().GetResult();
        for (int i = 0; i < frames; i++)
        {
            int to = (int)((made + i) % RingFrames) * 2;
            ring[to] = audio is null ? 0 : audio[i * 2];
            ring[to + 1] = audio is null ? 0 : audio[(i * 2) + 1];
        }

        Volatile.Write(ref produced, made + frames);
    }

    private void TakeText(PluginLiveSession session, ref long taken, CancellationToken token)
    {
        IReadOnlyList<(string Key, double Value)> turned = text!.Take(ref taken, out byte[]? state);
        if (state is not null && !session.HasState(state)) session.LoadStateAsync(state, token).GetAwaiter().GetResult();
        foreach ((string key, double value) in turned)
        {
            if (!session.TurnedLately(key)) session.SetParam(key, value);   // the text is written after the window: it must not turn a knob back that still moves
        }
    }
}
