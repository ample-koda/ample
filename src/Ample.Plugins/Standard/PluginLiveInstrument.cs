using System.Collections.Concurrent;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>
/// The live twin of a plugin instrument (Pulse and Fuse): a producer thread runs the glue a little ahead of the audio clock and fills a ring; the audio thread only
/// copies from the ring (and plays silence, counted, when the ring has run dry). It is an audition of the plugin: the take of the block stays the truth.
/// </summary>
public sealed class PluginLiveInstrument : IFloatInstrument, IDisposable
{
    private const int Block = 512;
    private const int LeadFrames = 8192;
    private const int RingFrames = 1 << 16;

    private readonly InstalledPlugin plugin;
    private readonly PluginSetup setup;
    private readonly List<(int At, bool On, int Note, int Velocity)> events;
    private readonly long length;
    private readonly float[] ring = new float[RingFrames * 2];
    private readonly ConcurrentQueue<(bool On, int Note, int Velocity)> live = new();
    private readonly CancellationTokenSource stop = new();
    private readonly HashSet<int> sounding = [];
    private long produced;
    private long position;
    private int generation;
    private int underruns;
    private volatile bool failed;
    private bool floats;

    private PluginLiveInstrument(InstalledPlugin plugin, PluginSetup setup, List<(int At, bool On, int Note, int Velocity)> events, long length)
    {
        this.plugin = plugin;
        this.setup = setup;
        this.events = events;
        this.length = length;
        PluginAside.StartLong(() => Produce(stop.Token), "live plugin " + plugin.Id, stop.Token);
    }

    /// <inheritdoc/>
    public string BlockType => "plugin-instrument";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => length;

    /// <inheritdoc/>
    public long Position => Volatile.Read(ref position);

    /// <summary>Gets a value indicating whether the take of the block is a float take (ample 3): the ring floats are given as they are.</summary>
    public bool GivesFloat => floats;

    /// <summary>Gets how many times the audio thread found the ring empty.</summary>
    public int Underruns => Volatile.Read(ref underruns);

    /// <summary>Gets a value indicating whether the plugin stopped (it crashed or did not answer): the block is silent live and its take plays.</summary>
    public bool Failed => failed;

    /// <summary>Makes the twin of a block, or null when the plugin is not here or has no notes to play.</summary>
    /// <param name="plugin">The installed plugin.</param>
    /// <param name="request">What Build would be asked: the notes input, the timing, the seed and the project.</param>
    /// <returns>The twin.</returns>
    public static PluginLiveInstrument? Create(InstalledPlugin plugin, RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(request);
        if (plugin.Kind != "instrument" || !request.Inputs.ContainsKey("notes")) return null;
        int length = checked(request.BarCount * request.SamplesPerBar);
        HashSet<string> written = [];
        Dictionary<string, double> values = PluginValues.Resolve(plugin, name => StandardHost.Value(request.Block, name), null, written);
        byte[]? state = PluginState.Read(request.ProjectRoot, request.Block);
        double tempo = 60.0 * request.SampleRate * request.BeatsPerBar / request.SamplesPerBar;
        PluginSetup setup = new(request.SampleRate, Block, tempo, request.Seed & long.MaxValue, PluginValues.Sent(plugin, values, written, state is not null), state);
        return new PluginLiveInstrument(plugin, setup, NoteEvents.Of(request, length), length);
    }

    /// <summary>Installs this twin as the live instrument of plugin blocks in this program.</summary>
    public static void Install()
    {
        StreamingInstruments.Extend(new Dictionary<string, string>
        {
            ["plugin-instrument"] = "plays through the plugin a little ahead of the clock; an audition, the take of the block is the truth",
        });
        StreamingInstruments.ExtendedTwin = MakeTwin;
    }

    private static PluginLiveInstrument? MakeTwin(BlockNode block, TemplateSpec template, byte[]? notes, StreamTiming timing, int bars, ulong seed, string root)
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PLUGIN_LIVE") == "0" || notes is null) return null;
        InstalledPlugin? plugin = PluginCatalog.Find(StandardHost.Value(block, "plugin"), StandardHost.Value(block, "version"));
        if (plugin is null) return null;
        int rate = timing.DeviceRate;
        int perBar = rate == timing.SongRate ? timing.SamplesPerBar : (int)((long)timing.SamplesPerBar * rate / timing.SongRate);
        int count = Math.Max(1, bars);
        RenderRequest request = new(
            block, template, rate, perBar, timing.FirstBar, count, new HashSet<int>(Enumerable.Range(timing.FirstBar, count)),
            new Dictionary<string, byte[]> { ["notes"] = notes }, seed, root)
        {
            BeatsPerBar = timing.BeatsPerBar,
            AmpleVersion = timing.AmpleVersion,
        };
        try
        {
            PluginLiveInstrument? made = Create(plugin, request);
            if (made is not null) made.floats = TakePrecision.Makes("plugin-instrument", false, timing.FloatMode);
            return made;
        }
        catch (AmpleException)
        {
            return null;
        }
    }

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        long have = Volatile.Read(ref produced);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = frame < have && frame >= have - RingFrames + Block;
            float left = 0, right = 0;
            if (there)
            {
                int at = (int)(frame % RingFrames) * 2;
                left = ring[at];
                right = ring[at + 1];
            }

            // a float take read as 16 bits is the step FloatTake.Round gives; the 16-bit take has its own x32767 rounding
            int l = floats ? FloatTake.Round(left) : (int)Math.Clamp(Math.Round(left * 32767), -32768, 32767);
            int r = floats ? FloatTake.Round(right) : (int)Math.Clamp(Math.Round(right * 32767), -32768, 32767);
            if (channels == 1)
            {
                interleaved[i] = (l + r) / 2;
            }
            else
            {
                interleaved[i * channels] = l;
                interleaved[(i * channels) + 1] = r;
                for (int c = 2; c < channels; c++) interleaved[(i * channels) + c] = 0;
            }
        }

        if (from + frames > have && from < length) Interlocked.Increment(ref underruns);
        Volatile.Write(ref position, Math.Min(length, from + frames));
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        long from = Volatile.Read(ref position);
        long have = Volatile.Read(ref produced);
        for (int i = 0; i < frames; i++)
        {
            long frame = from + i;
            bool there = frame < have && frame >= have - RingFrames + Block;
            float left = 0, right = 0;
            if (there)
            {
                int at = (int)(frame % RingFrames) * 2;
                left = ring[at];
                right = ring[at + 1];
            }

            if (channels == 1)
            {
                interleaved[i] = (left + right) * 0.5f;
            }
            else
            {
                interleaved[i * channels] = left;
                interleaved[(i * channels) + 1] = right;
                for (int c = 2; c < channels; c++) interleaved[(i * channels) + c] = 0;
            }
        }

        if (from + frames > have && from < length) Interlocked.Increment(ref underruns);
        Volatile.Write(ref position, Math.Min(length, from + frames));
    }

    /// <inheritdoc/>
    public void Restart()
    {
        Interlocked.Increment(ref generation);
        Volatile.Write(ref position, 0);
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity)
    {
        live.Enqueue((true, pitch, velocity));
        return true;
    }

    /// <inheritdoc/>
    public void NoteOff(int pitch) => live.Enqueue((false, pitch, 0));

    /// <summary>Ends the producer and the plugin.</summary>
    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private void Produce(CancellationToken token)
    {
        try
        {
            using PluginProcess running = PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(20), token).GetAwaiter().GetResult();
            int latency = running.Latency, seen = Volatile.Read(ref generation), next = 0;
            long plugFrame = 0;
            while (!token.IsCancellationRequested)
            {
                bool restart = seen != Volatile.Read(ref generation);
                JsonArray list = [];
                if (restart)
                {
                    seen = Volatile.Read(ref generation);
                    foreach (int note in sounding) list.Add(new JsonObject { ["at"] = 0, ["type"] = "off", ["note"] = note });
                    sounding.Clear();
                    plugFrame = 0;
                    next = 0;
                    Volatile.Write(ref produced, 0);
                }

                // keep a lead ahead of the audio clock, and wait when there is enough
                if (Volatile.Read(ref produced) >= Volatile.Read(ref position) + LeadFrames || plugFrame >= length + latency)
                {
                    Thread.Sleep(2);
                    if (list.Count == 0 && live.IsEmpty) continue;
                }

                while (live.TryDequeue(out (bool On, int Note, int Velocity) played))
                {
                    list.Add(played.On ? new JsonObject { ["at"] = 0, ["type"] = "on", ["note"] = played.Note, ["velocity"] = played.Velocity }
                        : new JsonObject { ["at"] = 0, ["type"] = "off", ["note"] = played.Note });
                    if (played.On) sounding.Add(played.Note);
                    else sounding.Remove(played.Note);
                }

                for (; next < events.Count && events[next].At < plugFrame + Block; next++)
                {
                    (int when, bool on, int note, int velocity) = events[next];
                    JsonObject e = new() { ["at"] = Math.Max(0, (int)(when - plugFrame)), ["type"] = on ? "on" : "off", ["note"] = note };
                    if (on)
                    {
                        e["velocity"] = velocity;
                        sounding.Add(note);
                    }
                    else
                    {
                        sounding.Remove(note);
                    }

                    list.Add(e);
                }

                float[] audio = running.ProcessAsync(Block, list, null, null, token).GetAwaiter().GetResult();
                for (int i = 0; i < Block; i++)
                {
                    long take = plugFrame + i - latency;
                    if (take < 0) continue;
                    int at = (int)(take % RingFrames) * 2;
                    ring[at] = audio[i * 2];
                    ring[at + 1] = audio[(i * 2) + 1];
                }

                plugFrame += Block;
                if (seen == Volatile.Read(ref generation)) Volatile.Write(ref produced, Math.Max(0, plugFrame - latency));
            }
        }
        catch (Exception ex) when (ex is AmpleException or OperationCanceledException or IOException or InvalidOperationException or ObjectDisposedException)
        {
            failed = true;
        }
    }
}
