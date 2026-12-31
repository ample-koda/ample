using System.Globalization;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;

namespace Ample.Plugins.Standard;

/// <summary>
/// The reader of one extra output (out2 to out5) of a live plugin instrument. It never runs the plugin and never sends notes: it reads the aux ring of the driver at its own
/// take frame (the same index as the main ring, so it is aligned with the main sound) and tells the driver how far it has played, so a driver that no main twin renders still
/// gets its lead.
/// </summary>
internal sealed class PluginLiveInstrumentAux : IFloatInstrument, IPlacedInstrument, IDisposable
{
    private const int Piece = 256;

    private readonly PluginLiveInstrumentHub.Entry entry;
    private readonly int bus;
    private long position;
    private int released;

    /// <summary>Initializes a new instance of the <see cref="PluginLiveInstrumentAux"/> class.</summary>
    /// <param name="entry">The shared driver (this reader holds one share of it).</param>
    /// <param name="bus">0 for out2 to 3 for out5.</param>
    public PluginLiveInstrumentAux(PluginLiveInstrumentHub.Entry entry, int bus)
    {
        this.entry = entry;
        this.bus = bus;
    }

    /// <inheritdoc/>
    public string BlockType => "plugin-instrument";

    /// <inheritdoc/>
    public int Channels => 2;

    /// <inheritdoc/>
    public long LengthFrames => entry.Driver.Length;

    /// <inheritdoc/>
    public long Position => Volatile.Read(ref position);

    /// <inheritdoc/>
    public bool GivesFloat => entry.Driver.GivesFloat;

    /// <inheritdoc/>
    public void Render(Span<int> interleaved, int frames, int channels)
    {
        Span<float> piece = stackalloc float[Piece * 2];
        bool floats = GivesFloat;
        long from = Volatile.Read(ref position);
        for (int done = 0; done < frames; done += Piece)
        {
            int n = Math.Min(Piece, frames - done);
            entry.Driver.ReadAux(piece, n, bus, from + done);
            for (int i = 0; i < n; i++)
            {
                // the same rounding as the main output of the driver
                int l = floats ? FloatTake.Round(piece[i * 2]) : (int)Math.Clamp(Math.Round(piece[i * 2] * 32767), -32768, 32767);
                int r = floats ? FloatTake.Round(piece[(i * 2) + 1]) : (int)Math.Clamp(Math.Round(piece[(i * 2) + 1] * 32767), -32768, 32767);
                int at = (done + i) * channels;
                if (channels == 1)
                {
                    interleaved[at] = (l + r) / 2;
                    continue;
                }

                interleaved[at] = l;
                interleaved[at + 1] = r;
                for (int c = 2; c < channels; c++) interleaved[at + c] = 0;
            }
        }

        Advance(from, frames);
    }

    /// <inheritdoc/>
    public void RenderFloat(Span<float> interleaved, int frames, int channels)
    {
        Span<float> piece = stackalloc float[Piece * 2];
        long from = Volatile.Read(ref position);
        for (int done = 0; done < frames; done += Piece)
        {
            int n = Math.Min(Piece, frames - done);
            entry.Driver.ReadAux(piece, n, bus, from + done);
            for (int i = 0; i < n; i++)
            {
                int at = (done + i) * channels;
                if (channels == 1)
                {
                    interleaved[at] = (piece[i * 2] + piece[(i * 2) + 1]) * 0.5f;
                    continue;
                }

                interleaved[at] = piece[i * 2];
                interleaved[at + 1] = piece[(i * 2) + 1];
                for (int c = 2; c < channels; c++) interleaved[at + c] = 0;
            }
        }

        Advance(from, frames);
    }

    /// <inheritdoc/>
    public void Restart()
    {
        Volatile.Write(ref position, 0);
        // the main twin of the same voice restarts in the same seek: a second restart after it has rendered would drop its audio
        // (a driver with a main twin is seeked by the chain of that twin, never by a reader)
        if (!entry.Driver.HasOwner && entry.Driver.Position != 0) entry.Driver.Restart();
    }

    /// <inheritdoc/>
    public bool BeginAt(long frame)
    {
        long to = Math.Clamp(frame, 0, LengthFrames);
        Volatile.Write(ref position, to);
        if (!entry.Driver.HasOwner && entry.Driver.Position != to) entry.Driver.BeginAt(to);   // as in Restart: once for each jump
        return true;
    }

    /// <inheritdoc/>
    public bool NoteOn(int pitch, int velocity) => false;

    /// <inheritdoc/>
    public void NoteOff(int pitch)
    {
    }

    /// <summary>Lets go of the driver; the last user ends it.</summary>
    public void Dispose()
    {
        if (Interlocked.Exchange(ref released, 1) == 0) entry.Release();
    }

    private void Advance(long from, int frames)
    {
        long to = Math.Min(entry.Driver.Length, from + frames);
        Volatile.Write(ref position, to);
        if (!entry.Driver.HasOwner) entry.Driver.Follow(from + frames);   // the main twin paces a driver it owns
    }
}

/// <summary>
/// The plugin instruments that run live, by project, block and plugin: one driver (one running plugin) per block, shared by its main twin and by the readers of its extra
/// outputs. The users are counted; the driver ends with the last one. The main twin is the owner; a main twin that ends while readers remain leaves the driver to them.
/// </summary>
internal static class PluginLiveInstrumentHub
{
    private static readonly object Gate = new();
    private static readonly Dictionary<Key, Entry> Entries = [];

    /// <summary>What names one driver.</summary>
    /// <param name="Root">The project folder.</param>
    /// <param name="Block">The block name.</param>
    /// <param name="PluginId">The plugin the block names.</param>
    /// <param name="Notes">A hash of the notes the driver plays (a driver made for other notes is not shared).</param>
    internal readonly record struct Key(string Root, string Block, string PluginId, string Notes);

    /// <summary>One driver with the number of those that use it.</summary>
    internal sealed class Entry
    {
        private int users;

        /// <summary>Initializes a new instance of the <see cref="Entry"/> class.</summary>
        /// <param name="key">The key.</param>
        /// <param name="driver">The driver.</param>
        public Entry(Key key, PluginLiveInstrument driver)
        {
            Key = key;
            Driver = driver;
            users = 1;
        }

        /// <summary>Gets the key.</summary>
        public Key Key { get; }

        /// <summary>Gets the driver.</summary>
        public PluginLiveInstrument Driver { get; }

        /// <summary>Gets the users now (a test seam).</summary>
        public int Users => Volatile.Read(ref users);

        /// <summary>Adds a user; false when the last one already let go.</summary>
        /// <returns>True when it was added.</returns>
        internal bool TryJoin()
        {
            lock (Gate)
            {
                if (users == 0) return false;
                users++;
                return true;
            }
        }

        /// <summary>Lets go of one share; the last one ends the driver.</summary>
        public void Release() => PluginLiveInstrumentHub.Release(this);

        internal bool Drop()
        {
            lock (Gate)
            {
                if (users == 0) return false;
                return --users == 0;
            }
        }
    }

    /// <summary>Registers the main twin as the owner of its driver (it replaces an entry of an older main twin; that one ends with its own users).</summary>
    /// <param name="key">The key.</param>
    /// <param name="driver">The driver, made by the main twin.</param>
    /// <returns>The entry the driver holds.</returns>
    internal static Entry Register(Key key, PluginLiveInstrument driver)
    {
        Entry entry = new(key, driver);
        lock (Gate) Entries[key] = entry;
        driver.TakeOwnerShare();
        return entry;
    }

    /// <summary>Lets the main twin take the driver a reader made for the same notes, so the plugin has one pump.</summary>
    /// <param name="key">The key.</param>
    /// <returns>The driver, holding one more share for the main twin, or null when there is none to join.</returns>
    internal static PluginLiveInstrument? JoinAsOwner(Key key)
    {
        lock (Gate)
        {
            // a driver that another main twin owns (Pulse and Fuse at once, a rebuilt chain) is not shared: two players would seek it
            if (!Entries.TryGetValue(key, out Entry? have) || have.Driver.HasOwner || !have.TryJoin()) return null;
            have.Driver.TakeOwnerShare();
            return have.Driver;
        }
    }

    /// <summary>Gets the driver of a block for a reader: the one that runs, or a new one made with <paramref name="make"/> (the reader then owns it).</summary>
    /// <param name="key">The key.</param>
    /// <param name="make">Makes a driver like the main twin does, or null.</param>
    /// <returns>The entry, holding one share for the caller, or null when no driver can be made.</returns>
    internal static Entry? Acquire(Key key, Func<PluginLiveInstrument?> make)
    {
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out Entry? have) && have.TryJoin()) return have;
        }

        // the driver is made outside the lock (it starts a plugin thread); one that was made meanwhile wins
        PluginLiveInstrument? driver = make();
        if (driver is null) return null;
        lock (Gate)
        {
            if (Entries.TryGetValue(key, out Entry? other) && other.TryJoin())
            {
                driver.DisposeNow();
                return other;
            }

            Entry entry = new(key, driver);
            driver.Entry = entry;
            Entries[key] = entry;
            return entry;
        }
    }

    /// <summary>Gets the driver that runs for a block of a project, or null.</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <returns>The driver.</returns>
    internal static PluginLiveInstrument? FindFor(string root, string block)
    {
        lock (Gate) return Entries.Values.FirstOrDefault(e => e.Key.Root == root && e.Key.Block == block)?.Driver;
    }

    private static void Release(Entry entry)
    {
        if (!entry.Drop()) return;
        lock (Gate)
        {
            if (Entries.TryGetValue(entry.Key, out Entry? current) && ReferenceEquals(current, entry)) Entries.Remove(entry.Key);
        }

        entry.Driver.DisposeNow();
    }
}

/// <summary>The rules for a link that reads an extra output of a plugin instrument.</summary>
internal static class PluginInstrumentLiveRules
{
    /// <summary>
    /// Why a link that reads an extra output of a plugin instrument plays the take, or null when the output can be live. The plugin must have that output; it is known once
    /// the plugin of the block has run, so with no driver yet the answer is null and the twin decides.
    /// </summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block name.</param>
    /// <param name="output">The output the link reads (audio, or out2 to out5).</param>
    /// <returns>The reason, or null.</returns>
    public static string? AuxRefusal(string projectRoot, string block, string output)
    {
        if (PluginLiveEffect.BusOf(output) is not { } bus)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{block} reads {output}, which a plugin does not have: it plays from its take.");
        }

        if (bus == 0 || PluginLiveInstrumentHub.FindFor(projectRoot, block) is not { AuxKnown: true } driver || driver.AuxBuses >= bus) return null;
        return string.Create(
            CultureInfo.InvariantCulture, $"{block} reads {output}, but the plugin has {driver.AuxBuses + 1} output bus(es): it plays from its take.");
    }
}
