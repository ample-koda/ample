using System.Collections.Concurrent;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>
/// The players that a tree of live chains shares: every reader of a lane of one tracker block gets the same <see cref="TrackerTiles"/>, so the module is played once. A tree has
/// one table; a twin that is made without one has a player of its own.
/// </summary>
/// <param name="keepStates">Whether its players save states while they play, for jumps and edits. Only where a worker plays them: saving allocates.</param>
/// <param name="keepFrames">The frames each player keeps, or 0 for <see cref="TrackerTiles.Capacity"/>.</param>
/// <param name="mostPlayers">The most players of one block; past it the one that was read longest ago is sent to the new place.</param>
/// <param name="before">The table of the tree that this one replaces (a jump, an edit), or null: the states of its players are used again where the music is the same.</param>
public sealed class TrackerTileTable(bool keepStates = false, int keepFrames = 0, int mostPlayers = 8, TrackerTileTable? before = null)
{
    private readonly Dictionary<string, TrackerTiles> elders = before?.Newest() ?? [];   // the players, not the table: a table does not hold every one before it
    private readonly Dictionary<string, List<TrackerTiles>> made = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (string Key, TrackerTiles Tiles)> near = new(StringComparer.Ordinal);

    /// <summary>
    /// Gets the running plugins that its players may use, or null: a tracker that wants a plugin then plays its take. Only for live play that says it is approximate.
    /// </summary>
    public TrackerLiveRacks? Racks { get; init; }

    /// <summary>Gets whether the twins that are made with it are only read (an edit is compared with what plays): it starts no plugin.</summary>
    public bool Drafts { get; init; }

    /// <summary>Gets how many players there are (a test).</summary>
    public int Players
    {
        get
        {
            lock (made) return made.Values.Sum(t => t.Sum(p => p.Players));
        }
    }

    internal TrackerTiles Of(string block, TrackerPrepared prepared, TrackerLiveRack? rack = null)
    {
        TrackerValues values = TrackerValues.Of(prepared);
        lock (made)
        {
            // what a player plays may have changed since it was made (an edit while it plays), so it is asked, not remembered
            if (!made.TryGetValue(block, out List<TrackerTiles>? all)) made[block] = all = [];
            if (all.Find(t => t.Key == values.Key) is { } there) return there;
            TrackerTiles tiles = new(values, keepStates, keepFrames, mostPlayers, rack);
            if (keepStates && (all.Count > 0 ? all[^1] : elders.GetValueOrDefault(block)) is { } elder) tiles.Inherit(elder);
            all.Add(tiles);
            return tiles;
        }
    }

    private Dictionary<string, TrackerTiles> Newest()
    {
        lock (made)
        {
            Dictionary<string, TrackerTiles> all = new(elders, StringComparer.Ordinal);   // a block that this tree did not play keeps what was there
            foreach ((string block, List<TrackerTiles> tiles) in made) all[block] = tiles[^1];
            return all;
        }
    }

    /// <summary>The player of a quick start near a place (<see cref="TrackerNear"/>): only the last place of a block is held.</summary>
    /// <param name="block">The block.</param>
    /// <param name="prepared">The block as it starts there.</param>
    /// <returns>The player.</returns>
    internal TrackerTiles Near(string block, TrackerPrepared prepared)
    {
        TrackerValues values = TrackerValues.Of(prepared);
        lock (made)
        {
            if (near.TryGetValue(block, out (string Key, TrackerTiles Tiles) held) && held.Key == values.Key) return held.Tiles;
            TrackerTiles tiles = new(values, keepStates: false, keepFrames, mostPlayers);
            near[block] = (values.Key, tiles);
            return tiles;
        }
    }
}

/// <summary>
/// One tracker block that several readers play from: each asks for frames of the mix or of a lane, and the module is played once for all that are close together. A player keeps
/// the last <see cref="Capacity"/> frames of every output that is read, on the block's own time. A reader that goes further back than that, or far ahead, gets a player of its own
/// that walks there; one that nobody reads any more is used again. Workers only: a reader waits for the one that plays the frames it wants too.
/// </summary>
internal sealed partial class TrackerTiles
{
    /// <summary>The most frames played in one go.</summary>
    public const int Tile = 1024;

    /// <summary>The frames a player keeps when nothing else is asked, and how far ahead of it a reader may be before it gets another one.</summary>
    public const int Capacity = 32 * Tile;

    /// <summary>The seconds that a player with running plugins keeps.</summary>
    private const int LiveSeconds = 20;

    /// <summary>The virtual channels of keys that are played along, from the highest down.</summary>
    private const int FirstKey = 64, Keys = 8;

    private readonly Lock table = new();
    private readonly List<Ring> rings = [];
    private readonly bool[] wanted = new bool[TrackerRun.Outputs];
    private readonly ConcurrentQueue<(int Pitch, int Velocity)> struck = new();
    private readonly int[] keys = new int[Keys];
    private readonly TrackerPlayer?[] keyOf = new TrackerPlayer?[Keys];   // the player a key sounds on: after an edit that can be the one before it
    private readonly bool keepStates;
    private readonly TrackerStates? states;
    private readonly int capacity, mostPlayers, reach;
    private readonly TrackerLiveRack? rack;
    private long reads;
    private TrackerValues values;
    private float[] peaks, peaksNext;

    public TrackerTiles(TrackerValues values, bool keepStates, int keepFrames = 0, int mostPlayers = 8, TrackerLiveRack? rack = null)
    {
        this.values = values;
        this.rack = rack;
        int rate = values.Prepared.Settings.Clock.Rate;
        // running plugins give no state and belong to one player: that one keeps more frames, so that readers a little apart do not send it back and forth
        this.keepStates = keepStates && rack is null;
        states = this.keepStates ? new TrackerStates(rate) : null;
        this.mostPlayers = rack is null ? Math.Max(1, mostPlayers) : 1;
        if (rack is not null) keepFrames = Math.Max(keepFrames, LiveSeconds * rate);
        capacity = Math.Max(Capacity, (keepFrames + Tile - 1) / Tile * Tile);
        reach = rack is null ? capacity : Math.Min(capacity, 2 * rate);
        if (rack is not null)
        {
            wanted[0] = true;
            foreach (int lane in values.Prepared.Settings.Routing.LaneItems.Keys) wanted[lane] = true;
        }

        int channels = Math.Max(1, values.Controls.Channels);
        peaks = new float[channels];
        peaksNext = new float[channels];
        Array.Fill(keys, -1);
    }

    /// <summary>Gets the block as it sounds now.</summary>
    public TrackerPrepared Prepared => Volatile.Read(ref values).Prepared;

    /// <summary>Gets the key of what it plays now (<see cref="TrackerValues.Key"/>).</summary>
    public string Key => Volatile.Read(ref values).Key;

    /// <summary>Gets the frames of the block.</summary>
    public long LengthFrames => Prepared.Places.Frames;

    /// <summary>
    /// Gets whether plugins of this machine play in it: it is close to the take, not equal. After a jump it begins at the row there, without the notes and echoes from before.
    /// </summary>
    public bool Approximate => rack is not null;

    /// <summary>Gets how many players there are.</summary>
    public int Players
    {
        get
        {
            lock (table) return rings.Count;
        }
    }

    /// <summary>Gets the frames that were walked without sound (a test).</summary>
    public long Walked => Interlocked.Read(ref walked);

    private long walked;

    /// <summary>Gets the thread that played last (a test: never the audio thread).</summary>
    public int LastThread => Volatile.Read(ref lastThread);

    private int lastThread;

    /// <summary>The highest level of every channel in the frames that were played last. The list is not written any more once it is given.</summary>
    public IReadOnlyList<float> Peaks => Volatile.Read(ref peaks);

    /// <summary>A reader of an output, at frame 0.</summary>
    /// <param name="output">0 for the mix, 1 to 8 for a lane.</param>
    /// <returns>The reader.</returns>
    public Reader Open(int output)
    {
        lock (table) wanted[output] = true;
        return new Reader(this, output);
    }

    /// <summary>Whether a player can go on with other values: only gain, mute, solo, pitch and channel values differ.</summary>
    /// <param name="next">The values.</param>
    /// <returns>True when <see cref="Take"/> will do it.</returns>
    public bool Fits(TrackerValues next)
    {
        TrackerValues now = Volatile.Read(ref values);
        return now.Rest == next.Rest && next.Controls.Fits(now.Controls);
    }

    /// <summary>Goes on with other values at the next frame that is played. Every reader of the block may ask; the first does it.</summary>
    /// <param name="next">The values.</param>
    /// <returns>False when they do not fit.</returns>
    public bool Take(TrackerValues next)
    {
        lock (table)
        {
            if (values.Key == next.Key) return true;
            if (!Fits(next)) return false;
            Volatile.Write(ref values, next);
            states?.Clear();
            rings.RemoveAll(static r => r.Readers == 0);   // nobody reads it: the next reader begins with the new values
            bool first = true;
            foreach (Ring ring in rings)
            {
                // the readers of a curve belong to one player, so a second one gets its own (rare: two readers far apart)
                ring.Take(first ? next : TrackerValues.Of(next.Prepared));
                first = false;
            }

            return true;
        }
    }

    /// <summary>Strikes or releases a key; it is heard from the next frames that are played on, and is in no state and no take.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127, or 0 to release.</param>
    public void Strike(int pitch, int velocity) => struck.Enqueue((pitch, velocity));

    // the player that has a frame for an output, or that can be there soonest; the reader leaves the one it had
    private Ring Join(Ring? left, int output, long frame, long[]? state)
    {
        lock (table)
        {
            if (left is not null) left.Readers = Math.Max(0, left.Readers - 1);
            // every player is exact, so one that is there is as good as the state
            Ring? found = rings.Find(r => r.Readers > 0 && r.Has(output, frame)) ?? rings.Find(r => r.Has(output, frame));
            if (found is null)
            {
                found = rings.Find(r => r.Readers == 0);
                if (found is null && rings.Count >= mostPlayers)
                {
                    // a reader that was dropped without a word still counts, so the one that was read longest ago goes; a reader it still has finds its frames gone and asks again
                    found = rings.MinBy(r => r.Used)!;
                    found.Readers = 0;
                }

                if (found is null)
                {
                    found = new Ring(this);
                    rings.Add(found);
                }

                found.Aim(frame, state);
            }

            found.Readers++;
            found.Used = Interlocked.Increment(ref reads);
            return found;
        }
    }

    private void Keyed(TrackerPlayer player)
    {
        while (struck.TryDequeue(out (int Pitch, int Velocity) key))
        {
            int at = Array.IndexOf(keys, key.Pitch);
            if (key.Velocity <= 0)
            {
                if (at < 0) continue;
                keys[at] = -1;
                (keyOf[at] ?? player).StopNote(FirstKey - at);
                keyOf[at] = null;
                continue;
            }

            if (at < 0) at = Math.Max(0, Array.IndexOf(keys, -1));   // more keys than voices: the first one is struck again
            if (keyOf[at] is { } before && !ReferenceEquals(before, player)) before.StopNote(FirstKey - at);
            keyOf[at] = player;
            keys[at] = key.Pitch;
            int volume = Math.Clamp(((key.Velocity * 64) + 63) / 127, 1, 64);
            byte note = (byte)Math.Clamp(key.Pitch + 1, 1, 120);
            byte instrument = (byte)Math.Clamp(Prepared.Settings.Instrument, 1, 255);
            player.PlayNote(FirstKey - at, new TrackerCell(note, instrument, VolumeCommand.Volume, (ushort)volume, TrackerEffect.None, 0));
        }
    }

    private void Measure(TrackerPlayer player)
    {
        // two lists that take turns: a panel reads the one that is not written
        float[] next = peaksNext;
        player.ChannelPeaks(next);
        peaksNext = Volatile.Read(ref peaks);
        Volatile.Write(ref peaks, next);
    }

    /// <summary>One output of the block as one chain reads it.</summary>
    public sealed class Reader
    {
        private readonly TrackerTiles tiles;
        private readonly int output;
        private readonly Func<bool> letGo;
        private Ring? ring;
        private bool closed;
        private long[]? waiting;   // a state that belongs to the place it stands at

        public Reader(TrackerTiles tiles, int output)
        {
            this.tiles = tiles;
            this.output = output;
            letGo = () => Volatile.Read(ref closed);   // made once: a read allocates nothing
        }

        /// <summary>Gets the block it reads.</summary>
        public TrackerTiles Tiles => tiles;

        /// <summary>Gets the output: 0 for the mix, 1 to 8 for a lane.</summary>
        public int Output => output;

        /// <summary>Gets the next frame.</summary>
        public long Position { get; private set; }

        /// <summary>Copies the next frames; it plays them when nobody did yet.</summary>
        /// <param name="into">Interleaved stereo.</param>
        /// <param name="frames">How many.</param>
        public void Read(Span<float> into, int frames)
        {
            int done = 0;
            while (done < frames)
            {
                if (ring is null || !ring.Has(output, Position)) Move();
                int got = ring!.Copy(output, Position, into[(2 * done)..(2 * frames)], frames - done, letGo);
                if (got == 0)
                {
                    if (!letGo()) continue;   // the player went on in between: the frames are not there any more
                    into[(2 * done)..(2 * frames)].Clear();
                    got = frames - done;
                }

                Position += got;
                done += got;
            }
        }

        /// <summary>Goes to a frame when that costs nothing: the start, where it stands, and what a player still has.</summary>
        /// <param name="frame">The frame.</param>
        /// <returns>False when a state or <see cref="WalkTo"/> must follow; it then stands there without one.</returns>
        public bool SkipTo(long frame)
        {
            if (frame == Position && waiting is null) return true;
            waiting = null;
            Position = frame;
            if (tiles.Approximate) return true;   // no place is exact: it begins at the row there
            return frame == 0 || ring?.Holds(output, frame) == true || Begins(frame);
        }

        /// <summary>Goes to a frame, exactly; the player walks there now.</summary>
        /// <param name="frame">The frame.</param>
        public void WalkTo(long frame)
        {
            waiting = null;
            Position = frame;
            if (ring is null || !ring.Has(output, frame)) Move();
            ring!.Settle(letGo);
        }

        /// <summary>The state at <see cref="Position"/>.</summary>
        /// <returns>The words.</returns>
        public long[] Save()
        {
            if (tiles.Approximate) throw new NotSupportedException("A tracker whose plugins play live gives no state; its take does.");
            if (waiting is not null) return waiting;
            if (ring is null || !ring.Has(output, Position)) Move();
            if (ring!.StateAt(Position) is { } state) return state;
            // the player is further than this reader and kept no state there: one that is only for this walks to it, from the nearest state the player has
            TrackerRun run = new(tiles.Prepared);
            if (ring.Before(Position) is { } near) run.RestoreState(near);
            // no token: the state of a live twin is asked without one, and a walk that ends halfway has no state to give
            run.WalkTo(Position, CancellationToken.None);
            return run.SaveState();
        }

        /// <summary>Takes a state of the place it stands at.</summary>
        /// <param name="state">The state.</param>
        public void Restore(long[] state) => waiting = tiles.Approximate ? null : state;

        /// <summary>Lets go of its player; a walk that it waits for ends.</summary>
        public void Close() => Volatile.Write(ref closed, true);

        /// <summary>Goes on in the place of another reader (a twin of new values).</summary>
        /// <param name="from">The reader; it is not used any more.</param>
        public void Continue(Reader from)
        {
            Position = from.Position;
            waiting = from.waiting;
            ring = from.ring;
            from.ring = null;
        }

        // with placements that start the module again, a place where it begins or is silent needs no state
        private bool Begins(long frame)
        {
            TrackerPlaces places = tiles.Prepared.Places;
            if (!places.Restart) return false;
            for (int i = 0; i < places.Parts.Count; i++)
            {
                (long start, long end) = places.Parts[i];
                if (frame > start && frame < end) return false;
            }

            return true;
        }

        private void Move()
        {
            long[]? state = waiting;
            waiting = null;
            ring = tiles.Join(ring, output, Position, state);
        }
    }

    // one player and the last frames it gave
    private sealed partial class Ring
    {
        private readonly TrackerTiles tiles;
        private readonly Lock gate = new();
        private readonly float[]?[] data = new float[]?[TrackerRun.Outputs];
        private readonly float[]?[] fresh = new float[]?[TrackerRun.Outputs];
        private readonly long[] from = new long[TrackerRun.Outputs];
        private readonly (long Frame, long[] State)[] saved = new (long Frame, long[] State)[8];
        private TrackerRun run;
        private long to;
        private long[]? restore;
        private bool aimed;   // the place it must go to first is `to`
        private bool stale;   // it took other values: another start needs a new player
        private int next;

        public Ring(TrackerTiles tiles)
        {
            this.tiles = tiles;
            run = new TrackerRun(tiles.Prepared);
        }

        /// <summary>Gets or sets how many readers it has (under the lock of the table).</summary>
        public int Readers { get; set; }

        /// <summary>Gets or sets when a reader came to it last (a count that goes up).</summary>
        public long Used { get; set; }

        private int Capacity => tiles.capacity;

        /// <summary>Whether it has a frame, or gets to it by playing on.</summary>
        public bool Has(int output, long frame) => frame >= Volatile.Read(ref from[output]) && frame <= Volatile.Read(ref to) + tiles.reach;

        /// <summary>Whether it has a frame now, or stands at it.</summary>
        public bool Holds(int output, long frame) => frame >= Volatile.Read(ref from[output]) && frame <= Volatile.Read(ref to);

        /// <summary>Sends it to a frame (nobody reads it; the first reader waits for it).</summary>
        public void Aim(long frame, long[]? state)
        {
            lock (gate)
            {
                Volatile.Write(ref to, frame);
                for (int o = 0; o < from.Length; o++) Volatile.Write(ref from[o], frame);
                restore = state;
                aimed = true;
                Array.Clear(saved);
            }
        }

        public void Take(TrackerValues next)
        {
            lock (gate)
            {
                if (aimed) stale = true;   // it has not begun: it starts with the values
                else stale |= run.TakeValues(next);
                coming?.TakeValues(next);
                Array.Clear(saved);
            }
        }

        public void Settle(Func<bool> closed)
        {
            lock (gate) Arrive(closed);
        }

        /// <summary>The state at a frame, or null when it is past it and kept none there.</summary>
        public long[]? StateAt(long frame)
        {
            lock (gate)
            {
                if (!Arrive(() => false)) return null;
                foreach ((long Frame, long[] State) s in saved)
                {
                    if (s.State is not null && s.Frame == frame) return s.State;
                }

                if (frame < to) return null;
                while (to < frame) Play(frame);
                long[] state = run.SaveState();
                saved[next] = (to, state);   // the readers of the other lanes ask for the same place
                next = (next + 1) % saved.Length;
                return state;
            }
        }

        /// <summary>The nearest state before a frame that belongs to the values it plays now, or null.</summary>
        public long[]? Before(long frame)
        {
            lock (gate)
            {
                if (stale) return null;
                (long Frame, long[] State) best = (-1, []);
                foreach ((long Frame, long[] State) s in saved)
                {
                    if (s.State is not null && s.Frame <= frame && s.Frame > best.Frame) best = s;
                }

                TrackerPrepared plays = run.Prepared;
                if (tiles.states?.At(frame, (of, _) => ReferenceEquals(of, plays)) is { } kept && kept.Frame > best.Frame) best = (kept.Frame, kept.State);
                return best.Frame > 0 ? best.State : null;
            }
        }

        public int Copy(int output, long frame, Span<float> into, int frames, Func<bool> closed)
        {
            lock (gate)
            {
                if (!Arrive(closed)) return 0;
                if (data[output] is null) Begin(output);
                if (frame < from[output]) return 0;
                while (to < frame + frames && to - frame < Tile) Play(frame + frames);
                int count = (int)Math.Min(frames, to - frame), at = (int)(frame % Capacity);
                count = Math.Min(count, Capacity - at);
                data[output].AsSpan(2 * at, 2 * count).CopyTo(into);
                return count;
            }
        }

        // an output that nobody read before: it has the frames from here on
        private void Begin(int output)
        {
            data[output] = new float[2 * Capacity];
            fresh[output] = new float[2 * Tile];
            Volatile.Write(ref from[output], to);
        }

        // plays up to a frame, at most a tile and never over the end of the ring
        private void Play(long until)
        {
            if (to >= ends)
            {
                aimed = true;   // it began in the middle of a placement and that is over: the next one is played from its start
                Arrive(static () => false);
            }

            until = Math.Min(until, ends);
            for (int o = 0; o < data.Length; o++)
            {
                if (data[o] is null && Volatile.Read(ref tiles.wanted[o])) Begin(o);
            }

            int at = (int)(to % Capacity);
            int count = Turn((int)Math.Min(Math.Min(Tile, until - to), Capacity - at));
            tiles.Keyed(run.Player);
            run.Render(fresh, count);
            Blend(count);
            for (int o = 0; o < data.Length; o++)
            {
                if (data[o] is not { } ring) continue;
                long oldest = to + count - Capacity;
                if (from[o] < oldest) Volatile.Write(ref from[o], oldest);
                fresh[o].AsSpan(0, 2 * count).CopyTo(ring.AsSpan(2 * at));
            }

            Volatile.Write(ref to, to + count);
            Volatile.Write(ref tiles.lastThread, Environment.CurrentManagedThreadId);
            tiles.Measure(run.Player);
            if (tiles.states is { } keep && !stale && keep.Wants(to)) keep.Add(to, run.SaveState(), run.Prepared);
        }

        // goes to the place it was sent to: with the state that came along, from the nearest state it kept, or by playing on; false when the reader that waits lets go
        private bool Arrive(Func<bool> closed)
        {
            if (!aimed) return true;
            if (tiles.rack is { } plugins) return Near(plugins, closed);
            if (stale)
            {
                run = new TrackerRun(tiles.Prepared);
                stale = false;
                coming = null;
            }

            if (restore is { } state)
            {
                run.SkipTo(0);
                run.RestoreState(state);
                restore = null;
            }

            if (!run.SkipTo(to))
            {
                if (tiles.Nearest(run.Prepared, to) is not { } near || (run.Position <= to && near.Frame <= run.Position) || !Stand(run, near))
                {
                    if (run.Position > to) run.SkipTo(0);
                }
            }

            int step = Math.Max(Tile, tiles.Prepared.Settings.Clock.Rate);
            while (run.Position < to)
            {
                if (closed()) return false;
                long count = Math.Min(step, to - run.Position);
                // no token: one second of music at most, and closed() is asked before each
                run.Advance(count, CancellationToken.None);
                Interlocked.Add(ref tiles.walked, count);
                if (tiles.states is { } keep && keep.Wants(run.Position)) keep.Add(run.Position, run.SaveState(), run.Prepared);
            }

            aimed = false;
            return true;
        }
    }
}
