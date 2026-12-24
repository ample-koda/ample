namespace Ample.Tracker.Playing;

/// <summary>Everything of a player that a saved state replaces: the engine, the mix, the plugins and the frames that were made ahead. A state is
/// read into a new deck, so one that is wrong changes nothing.</summary>
internal sealed class Deck
{
    /// <summary>The first word of a state: AMPT.</summary>
    internal const long Magic = 0x414D5054;

    /// <summary>Goes up when the words of a state mean something else.</summary>
    internal const int Layout = 3;

    /// <summary>The words before the first section: magic, layout, four of the plan, frame, count.</summary>
    internal const int Head = 8;

    private const int Quantum = PluginRack.Quantum;
    private const int Spots = 128;
    private const int SpotFields = 8;

    internal readonly Engine Engine;
    internal readonly Mixer Mixer;
    internal readonly PluginRack? Rack;

    /// <summary>The next frame that is given.</summary>
    internal long Position;

    /// <summary>What the last call of <see cref="Make"/> gave.</summary>
    internal readonly double[] Left = new double[Quantum];
    internal readonly double[] Right = new double[Quantum];
    internal readonly double[][] LaneL = new double[Mixer.Lanes][];
    internal readonly double[][] LaneR = new double[Mixer.Lanes][];

    /// <summary>True when a plugin of the machine plays: then sound is made in whole blocks and ahead of time.</summary>
    internal readonly bool Ahead;

    private readonly Score score;
    private readonly ITrackerEvents? events;
    private readonly bool hasLanes;

    // notes for the ear that wait for the next frame: 1 strikes, 2 releases
    private readonly TrackerCell[] earCells = new TrackerCell[Score.MostOutside];
    private readonly byte[] earWaits = new byte[Score.MostOutside];
    private bool earBusy;

    // the block that was made ahead, what of it was given, and what has to be thrown away before the first frame
    private readonly double[] blockL = new double[Quantum];
    private readonly double[] blockR = new double[Quantum];
    private readonly double[][] blockLaneL = new double[Mixer.Lanes][];
    private readonly double[][] blockLaneR = new double[Mixer.Lanes][];
    private int given = Quantum;
    private int early;

    // the lanes wait as long as the slowest plugin
    private readonly float[] laneLine;
    private int laneAt;
    private readonly int latency;

    // the global volume over the piece or the block, which waits as long as the sound does
    private readonly double[] master = new double[Quantum];
    private readonly double[] masterLine;
    private int masterAt;

    // where the song was at the last ticks, for the place that is heard
    private readonly long[] spots;
    private int spotCount;

    internal Deck(TrackerPlan plan, Score score, ITrackerPlugins? plugins, ITrackerEvents? events, ITrackerControls? controls)
    {
        this.score = score;
        this.events = events;
        Rack = score.Module.Plugins.Length > 0 ? new PluginRack(score, plugins) : null;
        Engine = new Engine(score, Rack, controls, true);
        Engine.EndFrame = plan.SongFrames;
        Engine.Passes = plan.Passes;
        Mixer = new Mixer(Engine);
        Ahead = Rack is not null && Rack.HasHost;
        latency = Ahead ? Rack!.Latency : 0;
        hasLanes = HasAny(score.Options.LaneOfChannel) || HasAny(score.Options.LaneOfInstrument);
        for (int i = 0; i < Mixer.Lanes; i++)
        {
            LaneL[i] = Ahead ? new double[Quantum] : Mixer.LaneL[i];
            LaneR[i] = Ahead ? new double[Quantum] : Mixer.LaneR[i];
            blockLaneL[i] = new double[Ahead ? Quantum : 0];
            blockLaneR[i] = new double[Ahead ? Quantum : 0];
        }

        laneLine = new float[Ahead && hasLanes ? latency * Mixer.Lanes * 2 : 0];
        masterLine = new double[latency];
        spots = new long[Ahead ? Spots * SpotFields : 0];
        early = latency;
    }

    private static bool HasAny(System.Collections.Immutable.ImmutableArray<int> lanes)
    {
        foreach (int lane in lanes)
        {
            if (lane != 0) return true;
        }

        return false;
    }

    /// <summary>To frame 0. Channels that a person muted stay so.</summary>
    internal void Reset()
    {
        int[] mutes = Mutes();
        Engine.Reset();
        SetMutes(mutes);
        Position = 0;
        given = Quantum;
        early = latency;
        Array.Clear(laneLine);
        laneAt = 0;
        Array.Clear(masterLine);
        masterAt = 0;
        spotCount = 0;
        Array.Clear(earWaits);
        earBusy = false;
        Array.Clear(Mixer.Peaks);
    }

    /// <summary>Which channels are muted now.</summary>
    internal int[] Mutes()
    {
        int[] mutes = new int[score.Channels];
        for (int c = 0; c < mutes.Length; c++) mutes[c] = Engine.Vi[c * V.Size + V.Muted];
        return mutes;
    }

    /// <summary>Mutes at once, without a glide.</summary>
    internal void SetMutes(int[] mutes)
    {
        for (int c = 0; c < mutes.Length; c++)
        {
            Engine.Vi[c * V.Size + V.Muted] = mutes[c];
            Engine.Vi[c * V.Size + V.MuteLeft] = 0;
        }
    }

    /// <summary>A note for the ear at the next frame.</summary>
    internal void Ear(int channel, TrackerCell cell, bool off)
    {
        earCells[channel - 1] = cell;
        earWaits[channel - 1] = (byte)(off ? 2 : 1);
        earBusy = true;
    }

    private void StrikeEar()
    {
        earBusy = false;
        int random = Engine.Gi[G.Random];
        for (int i = 0; i < earWaits.Length; i++)
        {
            if (earWaits[i] == 0) continue;
            Engine.StrikeNow(score.Ear + i, earCells[i], earWaits[i] == 2, 0);
            earWaits[i] = 0;
        }

        // the song itself goes on with its own random numbers
        Engine.Gi[G.Random] = random;
    }

    private void BeginTick()
    {
        Engine.BeginTick();
        if (Ahead) KeepSpot();
        if (Engine.RowBegan && events is not null) events.Row(Spot());
    }

    /// <summary>The place of the engine now.</summary>
    private TrackerPosition Spot()
    {
        int[] g = Engine.Gi;
        return new TrackerPosition(Engine.Frame, score.Options.Sequence, g[G.Order], g[G.Pattern], g[G.Row], g[G.Tick], g[G.Pass], g[G.Speed], g[G.Tempo]);
    }

    private void KeepSpot()
    {
        int at = spotCount % Spots * SpotFields;
        int[] g = Engine.Gi;
        spots[at] = Engine.Frame;
        spots[at + 1] = g[G.Order];
        spots[at + 2] = g[G.Pattern];
        spots[at + 3] = g[G.Row];
        spots[at + 4] = g[G.Tick];
        spots[at + 5] = g[G.Pass];
        spots[at + 6] = g[G.Speed];
        spots[at + 7] = g[G.Tempo];
        spotCount++;
    }

    /// <summary>The place of the last frame that was given.</summary>
    internal TrackerPosition Now()
    {
        long frame = Math.Max(0, Position - 1);
        if (Position == 0)
        {
            TrackerPlayOptions o = score.Options;
            int pattern = o.StartOrder < score.Orders.Length ? Math.Max(-1, score.Orders[o.StartOrder]) : -1;
            return new TrackerPosition(0, o.Sequence, o.StartOrder, pattern, o.StartRow, 0, 0, score.FirstSpeed, score.FirstTempo);
        }

        if (!Ahead) return Spot() with { Frame = frame };
        for (int back = 1; back <= Math.Min(spotCount, Spots); back++)
        {
            int at = (spotCount - back) % Spots * SpotFields;
            if (spots[at] > frame && back < Math.Min(spotCount, Spots)) continue;
            return new TrackerPosition(frame, score.Options.Sequence, (int)spots[at + 1], (int)spots[at + 2], (int)spots[at + 3], (int)spots[at + 4],
                (int)spots[at + 5], (int)spots[at + 6], (int)spots[at + 7]);
        }

        return Spot() with { Frame = frame };
    }

    /// <summary>Makes at most so many frames and gives how many it made. A quiet call makes no sound and moves everything.</summary>
    internal int Make(int most, bool lanes, bool quiet)
    {
        int frames = Ahead ? FromBlock(most) : Direct(most, lanes, quiet && (Rack is null || !Rack.Sounds));
        Position += frames;
        return frames;
    }

    /// <summary>The frames until the next thing happens, after everything that happens now.</summary>
    private int Piece(int most)
    {
        if (Engine.Gi[G.Left] == 0) BeginTick();
        else if (Engine.NextOutside <= Engine.Frame) Engine.StrikeInside();
        if (earBusy) StrikeEar();
        int frames = Math.Min(most, Engine.Gi[G.Left]);
        long next = Engine.NextOutside - Engine.Frame;
        return next < frames ? (int)Math.Max(1, next) : frames;
    }

    private void Pass(int frames)
    {
        Engine.MoveMaster(frames);
        Engine.Frame += frames;
        Engine.Gi[G.Left] -= frames;
    }

    /// <summary>Gives two sides the global volume of the piece or the block.</summary>
    private void Scale(double[] left, double[] right, int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            left[i] *= master[i];
            right[i] *= master[i];
        }
    }

    /// <summary>Lets the global volume wait for the slowest plugin.</summary>
    private void DelayMaster()
    {
        for (int i = 0; latency > 0 && i < Quantum; i++)
        {
            double now = master[i];
            master[i] = masterLine[masterAt];
            masterLine[masterAt] = now;
            masterAt = (masterAt + 1) % latency;
        }
    }

    private int Direct(int most, bool lanes, bool quiet)
    {
        int frames = Piece(most);
        if (Rack is not null) Rack.ClearBuses(frames);
        Mixer.Mix(frames, lanes, quiet);
        if (Rack is not null) Rack.Run(Mixer.SumL, Mixer.SumR, frames);
        if (score.ByMaster)
        {
            Engine.FillMaster(master, 0, frames);
            Scale(Mixer.SumL, Mixer.SumR, frames);
            for (int i = 0; lanes && i < Mixer.Lanes; i++) Scale(Mixer.LaneL[i], Mixer.LaneR[i], frames);
        }

        Array.Copy(Mixer.SumL, Left, frames);
        Array.Copy(Mixer.SumR, Right, frames);
        Pass(frames);
        return frames;
    }

    /// <summary>A whole block with the plugins of the machine.</summary>
    private void MakeBlock()
    {
        Rack!.ClearBuses(Quantum);
        for (int i = 0; hasLanes && i < Mixer.Lanes; i++)
        {
            Array.Clear(blockLaneL[i]);
            Array.Clear(blockLaneR[i]);
        }

        int at = 0;
        while (at < Quantum)
        {
            Rack.Offset = at;
            int frames = Piece(Quantum - at);
            Mixer.BusAt = at;
            Mixer.Mix(frames, hasLanes, false);
            Array.Copy(Mixer.SumL, 0, blockL, at, frames);
            Array.Copy(Mixer.SumR, 0, blockR, at, frames);
            if (score.ByMaster) Engine.FillMaster(master, at, frames);
            for (int i = 0; hasLanes && i < Mixer.Lanes; i++)
            {
                Array.Copy(Mixer.LaneL[i], 0, blockLaneL[i], at, frames);
                Array.Copy(Mixer.LaneR[i], 0, blockLaneR[i], at, frames);
            }

            Pass(frames);
            at += frames;
        }

        Rack.Run(blockL, blockR, Quantum);
        if (score.ByMaster)
        {
            // the lanes are made to wait later, when they are given
            for (int i = 0; hasLanes && i < Mixer.Lanes; i++) Scale(blockLaneL[i], blockLaneR[i], Quantum);
            DelayMaster();
            Scale(blockL, blockR, Quantum);
        }

        given = 0;
    }

    private int FromBlock(int most)
    {
        while (true)
        {
            if (given == Quantum) MakeBlock();
            int frames = Math.Min(early > 0 ? early : most, Quantum - given);
            for (int i = 0; i < frames; i++)
            {
                Left[i] = blockL[given + i];
                Right[i] = blockR[given + i];
            }

            for (int lane = 0; hasLanes && lane < Mixer.Lanes; lane++) DelayLane(lane, frames);
            if (latency > 0) laneAt = (laneAt + frames) % latency;
            given += frames;
            if (early == 0) return frames;
            early -= frames;
        }
    }

    private void DelayLane(int lane, int frames)
    {
        double[] fromL = blockLaneL[lane], fromR = blockLaneR[lane], toL = LaneL[lane], toR = LaneR[lane];
        int at = laneAt, first = lane * latency * 2;
        for (int i = 0; i < frames; i++)
        {
            if (latency == 0)
            {
                toL[i] = fromL[given + i];
                toR[i] = fromR[given + i];
                continue;
            }

            toL[i] = laneLine[first + at * 2];
            toR[i] = laneLine[first + at * 2 + 1];
            laneLine[first + at * 2] = (float)fromL[given + i];
            laneLine[first + at * 2 + 1] = (float)fromR[given + i];
            at++;
            if (at == latency) at = 0;
        }
    }

    /// <summary>Writes the state, or counts its words when the writer is empty.</summary>
    internal void Save(StateWriter to, string plan, byte[][] host)
    {
        to.Put(Magic);
        to.Put(Layout);
        for (int i = 0; i < 4; i++) to.Put(Bits.OfHex(plan, i * 8));
        to.Put(Position);
        to.Put(to.Words.Length);
        Engine.Save(to);
        if (Rack is not null) Rack.Save(to);
        if (Ahead)
        {
            to.Put(given);
            to.Put(early);
            to.Put(laneAt);
            to.PutFloats(laneLine);
            to.Put(masterAt);
            for (int i = 0; i < latency; i++) to.PutDouble(masterLine[i]);
            SaveBlock(to, blockL);
            SaveBlock(to, blockR);
            for (int i = 0; hasLanes && i < Mixer.Lanes; i++)
            {
                SaveBlock(to, blockLaneL[i]);
                SaveBlock(to, blockLaneR[i]);
            }

            to.Put(Math.Min(spotCount, Spots) + spotCount % Spots * 1000L);
            for (int i = 0; i < spots.Length; i++) to.Put(spots[i]);
            for (int i = 0; i < host.Length; i++) to.PutBytes(host[i]);
        }

        to.Put(to.Words.Length > 0 ? Bits.Sum(to.Words, to.Count) : 0);
    }

    /// <summary>What is left of the block.</summary>
    private void SaveBlock(StateWriter to, double[] block)
    {
        for (int i = given; i < Quantum; i++) to.PutDouble(block[i]);
    }

    private void LoadBlock(StateReader from, double[] block)
    {
        for (int i = given; i < Quantum; i++) block[i] = from.TakeDouble();
    }

    /// <summary>Reads a state into this new deck; null when it is wrong, else the states of the plugins of the machine.</summary>
    internal byte[][]? Load(long[] words, string plan)
    {
        int end = words.Length - 1;
        if (end <= Head || words[0] != Magic || words[1] != Layout || words[6] < 0 || words[7] != words.Length) return null;
        for (int i = 0; i < 4; i++)
        {
            if (words[2 + i] != Bits.OfHex(plan, i * 8)) return null;
        }

        if (words[end] != Bits.Sum(words, end)) return null;
        Position = words[6];
        StateReader from = new(words, Head, end);
        Engine.Load(from);
        if (from.Good && Rack is not null) Rack.Load(from);
        byte[][] host = new byte[Ahead ? Rack!.Count : 0][];
        if (from.Good && Ahead)
        {
            given = from.TakeInt(0, Quantum);
            early = from.TakeInt(0, latency);
            laneAt = from.TakeInt(0, Math.Max(0, latency - 1));
            from.TakeFloats(laneLine);
            masterAt = from.TakeInt(0, Math.Max(0, latency - 1));
            for (int i = 0; i < latency; i++) masterLine[i] = from.TakeDouble();
            LoadBlock(from, blockL);
            LoadBlock(from, blockR);
            for (int i = 0; hasLanes && i < Mixer.Lanes; i++)
            {
                LoadBlock(from, blockLaneL[i]);
                LoadBlock(from, blockLaneR[i]);
            }

            int count = from.TakeInt(0, 1000 * Spots), place = count / 1000;
            spotCount = count % 1000 == Spots ? Spots + place : place;
            for (int i = 0; i < spots.Length; i++) spots[i] = from.Take(-1, 1L << 52);
            for (int i = 0; i < host.Length; i++) host[i] = from.TakeBytes();
        }

        return from.IsWhole ? host : null;
    }
}
