namespace Ample.Tracker.Playing;

/// <summary>Plays a whole song without sound: how long it is, where it ends and goes on again, how many voices it wants.</summary>
internal sealed class Scan
{
    /// <summary>So many first frames of ticks are kept for <see cref="TrackerPlayer.RestorePoint"/>.</summary>
    private const int MostTicks = 4_000_000;

    private readonly Score score;
    private readonly TrackerPlayOptions options;
    private readonly CancellationToken token;
    private readonly TrackerPlan? whole;
    private readonly long from;
    private readonly IssueList issues;
    private readonly Dictionary<long, long> visited = [];
    private readonly Dictionary<int, bool> reached = [];
    private readonly List<long> passes = [];
    private readonly List<int> ticks = [];
    private Engine engine;
    private VoiceReader reader;
    private long worked;
    private int voices;
    private long loopStart = -1;
    private TrackerEnd end = TrackerEnd.Finished;

    /// <summary>A song that starts at its own first row, or, with the plan of the whole song, at a frame of that plan where a row starts.</summary>
    internal Scan(Score score, CancellationToken token, TrackerPlan? whole = null, long from = 0)
    {
        this.whole = whole;
        this.from = from;
        this.score = score;
        this.token = token;
        options = score.Options;
        issues = new IssueList(score.Limits.MaxIssues);
        engine = new Engine(score, null, null, false);
        reader = new VoiceReader(engine);
    }

    /// <summary>The plan.</summary>
    internal TrackerPlan Run()
    {
        token.ThrowIfCancellationRequested();
        if (options.PlayPatterns && (whole is not null || options.StartOrder > 0 || options.StartRow > 0)) Chase();
        long song = options.PlayPatterns ? PlaySong() : PlayNotes();
        bool plugins = NeedsPlugins(false), built = NeedsPlugins(true);
        long length = song;
        if (options.Tail == TrackerTail.Ring && end != TrackerEnd.LimitReached) length = Ring(song, plugins || built);
        if (end == TrackerEnd.LimitReached)
        {
            issues.Warn("AMP5800", $"The song is cut at frame {song}: it passes the limit of {options.MaxFrames} frames or {score.Limits.MaxTicks} ticks.",
                TrackerPlace.None);
        }

        if (engine.Turned.Limited)
        {
            issues.Warn("AMP5800", $"Samples that an effect (EFx) changes pass the limit of {score.Limits.MaxMutatedBytes} bytes; they stay as they are.",
                TrackerPlace.None);
        }

        TellPlugins();
        TrackerCapabilities can = new(TrackerCheckpoints.Anywhere, !plugins, voices, engine.Lost > 0, score.HasOpl, score.HasPaula, built, plugins, 0);
        return new TrackerPlan(score.Module, options, length, song, loopStart, end, issues.Items, can)
        {
            Score = score,
            Passes = passes.ToArray(),
            Ticks = ticks.ToArray(),
        };
    }

    /// <summary>One tick of silence: everything moves on as it does with sound.</summary>
    private void Move()
    {
        while (engine.Gi[G.Left] > 0)
        {
            if (engine.NextOutside <= engine.Frame) engine.StrikeInside();
            voices = Math.Max(voices, SilentMove.Go(engine, reader));
        }
    }

    private void Begin()
    {
        if (ticks.Count < MostTicks && engine.Frame < int.MaxValue) ticks.Add((int)engine.Frame);
        engine.BeginTick();
        if (++worked % 1024 == 0) token.ThrowIfCancellationRequested();
    }

    /// <summary>What makes a row the same as one that was played: its place, and the pattern loops that are running.</summary>
    private long KeyOf()
    {
        long key = engine.AheadOrder * 1024L + engine.AheadRow;
        int hash = 0;
        for (int c = 0; c < score.Channels; c++)
        {
            int v = c * V.Size;
            if (engine.Vi[v + V.LoopCount] == 0) continue;
            hash = Mixed(Mixed(hash, c + 1), engine.Vi[v + V.LoopCount]);
        }

        if (engine.Gi[G.Broken] != 0 && engine.Gi[G.RowDelay] > 1) hash = Mixed(hash, 7);
        return key + (hash & 0x3FFFFFF) * 67108864L;
    }

    private bool LoopsRun()
    {
        for (int c = 0; c < score.Channels; c++)
        {
            if (engine.Vi[c * V.Size + V.LoopCount] != 0) return true;
        }

        return false;
    }

    //js-skip
    private static int Mixed(int hash, int value) => unchecked((hash ^ value ^ (hash >> 15)) * 16777619 + 1);

    //js: static mixed(hash, value) { return Math.imul(hash ^ value ^ (hash >> 15), 16777619) + 1 | 0; }

    /// <summary>Plays up to the first row, for the speed, the tempo, the volumes and the values of the plugins that it finds there. Without the
    /// whole plan that is the first time that the song comes at that row.</summary>
    private void Chase()
    {
        Score all = whole is null
            ? new Score(score.Module, options with { StartOrder = 0, StartRow = 0, Notes = [] }, score.Limits)
            : whole.Score ?? new Score(whole.Module, whole.Options, score.Limits);
        PluginChase? kept = all.Module.Plugins.Length > 0 ? new PluginChase() : null;
        PluginRack? rack = kept is null ? null : new PluginRack(all, kept) { Keeps = kept };
        Engine before = new(all, rack, null, false);
        if (whole is not null)
        {
            before.EndFrame = whole.SongFrames;
            before.Passes = whole.Passes;
        }

        long most = whole is null ? options.MaxFrames : whole.SongFrames;
        VoiceReader? voice = all.Options.Notes.Length > 0 ? new VoiceReader(before) : null;
        HashSet<long> seen = [];
        Engine own = engine;
        engine = before;
        for (long n = 0; n < score.Limits.MaxTicks && before.Frame < most; n++)
        {
            bool here = whole is not null && before.Frame >= from;
            if (whole is null && before.RowEnds)
            {
                before.LookAhead();
                if (before.AheadEmpty || (before.AheadOver && !LoopsRun()) || !seen.Add(KeyOf())) break;
                here = before.AheadOrder == options.StartOrder && before.AheadRow == options.StartRow;
            }

            if (here)
            {
                score.Chase = before.MakeChase();
                if (kept is not null) rack!.Give(kept);
                score.PlugChase = kept;
                break;
            }

            before.BeginTick();
            Pass(before, voice);
            rack?.Settle();
            if (before.Gi[G.Stopped] != 0) break;
            if (n % 1024 == 0) token.ThrowIfCancellationRequested();
        }

        engine = own;
        engine.Reset();
    }

    /// <summary>Leaves a tick behind; the voices are followed only when notes from outside may start inside it.</summary>
    private static void Pass(Engine before, VoiceReader? voice)
    {
        if (voice is null)
        {
            before.Frame += before.Gi[G.Left];
            before.Gi[G.Left] = 0;
            return;
        }

        while (before.Gi[G.Left] > 0)
        {
            if (before.NextOutside <= before.Frame) before.StrikeInside();
            SilentMove.Go(before, voice);
        }
    }

    private long PlaySong()
    {
        int left = options.Repeats, limit = options.EndOrder;
        while (true)
        {
            if (engine.RowEnds)
            {
                engine.LookAhead();
                if (engine.AheadEmpty) return engine.Frame;
                // a pattern loop that still runs goes on after the list starts again: that is no row that was played (RowVisitor.cpp, Visit)
                bool over = engine.AheadOver && !LoopsRun();
                if (limit >= 0 && engine.Frame > 0 && engine.AheadOrder == limit && engine.AheadRow == options.EndRow && !over) return engine.Frame;
                long key = KeyOf(), first = visited.GetValueOrDefault(key, -1);
                if (over || first >= 0)
                {
                    if (left == 0 || engine.Frame == 0)
                    {
                        end = over ? TrackerEnd.Finished : TrackerEnd.LoopsBack;
                        loopStart = over && score.Restart < 0 ? -1 : first;
                        return engine.Frame;
                    }

                    if (left > 0) left--;
                    passes.Add(engine.Frame);
                    visited.Clear();
                }

                visited[key] = engine.Frame;
            }

            if (worked >= score.Limits.MaxTicks) return Cut(engine.Frame);
            Begin();
            if (engine.Frame + engine.Gi[G.Left] > options.MaxFrames) return Cut(options.MaxFrames);
            Move();
            if (engine.Gi[G.Stopped] == 0) continue;
            end = TrackerEnd.StopEffect;
            return engine.Frame;
        }
    }

    private long Cut(long frame)
    {
        end = TrackerEnd.LimitReached;
        return frame;
    }

    /// <summary>Only notes from outside: the song ends at the first tick after the last of them.</summary>
    private long PlayNotes()
    {
        while (engine.NextOutside != long.MaxValue)
        {
            if (worked >= score.Limits.MaxTicks) return Cut(engine.Frame);
            Begin();
            if (engine.Frame + engine.Gi[G.Left] > options.MaxFrames) return Cut(options.MaxFrames);
            Move();
        }

        return engine.Frame;
    }

    /// <summary>Whether a voice is not heard any more and will not be again.</summary>
    private bool IsOver(int c)
    {
        int v = c * V.Size, w = c * W.Size;
        if (engine.Vi[v + V.Length] == 0 || engine.Vi[v + V.Opl] != 0) return true;
        bool still = engine.Vd[w + W.GoalL] == 0 && engine.Vd[w + W.GoalR] == 0 && engine.Vd[w + W.GainL] == 0 && engine.Vd[w + W.GainR] == 0;
        return (still || engine.LeavesOut(v)) && engine.Vi[v + V.VolOn] == 0;
    }

    /// <summary>What rings on after the song: until every voice is silent, or the whole time when a plugin may echo.</summary>
    private long Ring(long song, bool whole)
    {
        long most = song + (long)options.TailSeconds * score.Rate, fm = song;
        if (whole) KeepTicks(most);
        if (whole) return most;
        engine.EndFrame = song;
        if (engine.Opl is not null) fm = Math.Min(most, song + engine.Opl.TailFrames(score));
        while (engine.Frame < most && worked < score.Limits.MaxTicks)
        {
            Begin();
            bool over = engine.NextOutside == long.MaxValue;
            for (int c = 0; c < score.Voices; c++) over = over && IsOver(c);
            if (over) break;
            Move();
        }

        long until = Math.Min(most, engine.Frame);
        engine.Gi[G.Left] = 0;
        return Math.Max(until, fm);
    }

    /// <summary>The ticks of a tail whose sound does not matter for its length.</summary>
    private void KeepTicks(long until)
    {
        engine.EndFrame = engine.Frame;
        while (engine.Frame < until && worked < score.Limits.MaxTicks)
        {
            Begin();
            Move();
        }
    }

    /// <summary>Whether a slot that something plays through holds a built-in effect, or a plugin of the machine.</summary>
    private bool NeedsPlugins(bool builtIn)
    {
        foreach (TrackerPlugin plugin in score.Module.Plugins)
        {
            BuiltInKind kind = BuiltIn.KindOf(plugin);
            if (plugin.Id == 0 && plugin.Magic == 0) continue;
            if (builtIn ? kind is BuiltInKind.None or BuiltInKind.Midi : kind != BuiltInKind.None) continue;
            if (IsReached(plugin.Slot)) return true;
        }

        return false;
    }

    /// <summary>Whether a channel, an instrument, the sum or a slot before it leads to a slot. Each slot is worked out once: a file can have more ways through its
    /// slots than anyone can walk (issue 3272).</summary>
    private bool IsReached(int slot)
    {
        if (!reached.TryGetValue(slot, out bool known))
        {
            known = LeadsTo(slot);
            reached[slot] = known;
        }

        return known;
    }

    private bool LeadsTo(int slot)
    {
        foreach (TrackerPlugin plugin in score.Module.Plugins)
        {
            if (plugin.Slot == slot && (plugin.Routing & 1) != 0) return true;
            if (plugin.Output == slot && plugin.Slot < slot && IsReached(plugin.Slot)) return true;
        }

        foreach (TrackerChannel channel in score.Module.Channels)
        {
            if (channel.Plugin == slot) return true;
        }

        for (int i = 1; i < score.Instruments.Length; i++)
        {
            if (score.Instruments[i].Source.Plugin == slot) return true;
        }

        return false;
    }

    private void TellPlugins()
    {
        foreach (TrackerPlugin plugin in score.Module.Plugins)
        {
            if (BuiltIn.KindOf(plugin) != BuiltInKind.None || (plugin.Id == 0 && plugin.Magic == 0) || !IsReached(plugin.Slot)) continue;
            int notes = engine.Unplayed[plugin.Slot & 255];
            string name = plugin.Name != "" ? plugin.Name : plugin.Library != "" ? plugin.Library : "a plugin without a name";
            issues.Warn("AMP7051", notes > 0
                ? $"Slot {plugin.Slot} is {name}. Without it {notes} notes are silent."
                : $"Slot {plugin.Slot} is {name}. Without it the sound passes unchanged.", TrackerPlace.None);
        }
    }
}
