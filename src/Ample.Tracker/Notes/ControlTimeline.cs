using Ample.Tracker.Playing;

namespace Ample.Tracker.Notes;

/// <summary>One step of a movement: from this frame on it has this value.</summary>
internal readonly record struct ControlStep(long Frame, int Value);

/// <summary>Follows one value of a module from tick to tick.</summary>
internal static class ControlTimeline
{
    /// <summary>The steps of a source, from 0 to 1000. The first is at frame 0.</summary>
    internal static List<ControlStep> Of(TrackerPlan plan, TrackerControlSource source, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Score score = plan.Score ?? new Score(plan.Module, plan.Options, TrackerLimits.Default);
        PluginRack? rack = source.Kind == TrackerControlKind.Plugin && score.Module.Plugins.Length > 0 ? new PluginRack(score, null) : null;
        Engine engine = new(score, rack, null, false);
        engine.EndFrame = plan.SongFrames;
        engine.Passes = plan.Passes;
        VoiceReader reader = new(engine);
        List<ControlStep> steps = [];
        int ticks = 0, last = -1;
        while (engine.Frame < plan.LengthFrames)
        {
            engine.BeginTick();
            if (engine.Gi[G.Ended] != 0) break;
            int value = Math.Clamp(ValueOf(engine, rack, source), 0, 1000);
            if (value != last) steps.Add(new ControlStep(engine.Frame, value));
            last = value;
            while (engine.Gi[G.Left] > 0)
            {
                if (engine.NextOutside <= engine.Frame) engine.StrikeInside();
                SilentMove.Go(engine, reader);
            }

            rack?.Settle();
            ticks++;
            if (ticks % 1024 == 0) token.ThrowIfCancellationRequested();
        }

        if (steps.Count == 0) steps.Add(new ControlStep(0, 0));
        return steps;
    }

    private static int ValueOf(Engine engine, PluginRack? rack, TrackerControlSource source)
    {
        int[] song = engine.Gi;
        switch (source.Kind)
        {
            case TrackerControlKind.Global:
                return Part(song[G.GlobalVolume], 256);
            case TrackerControlKind.Plugin:
                return rack is null ? 0 : (int)Math.Floor(Math.Max(0, rack.Get(source.A, source.B)) * 1000 + 0.5);
            case TrackerControlKind.Row:
                return Part(song[G.Row], Math.Max(1, RowsOf(engine.Score, song[G.Pattern]) - 1));
            case TrackerControlKind.Beat:
                return Beat(engine);
        }

        if (source.A < 1 || source.A > engine.Score.Channels) return 0;
        int c = source.A - 1, v = c * V.Size;
        if (source.Kind == TrackerControlKind.Pan) return Part(engine.Vi[v + V.RealPan], 256);
        if (source.Kind == TrackerControlKind.Macro) return Part(engine.Vi[v + V.MacroValue], 127);
        if (engine.Vi[v + V.Length] == 0 || song[G.GlobalVolume] == 0) return 0;

        // the level holds the global volume as well, and that is a control of its own
        return (int)Math.Floor(engine.Vd[c * W.Size + W.Level] * 256 / song[G.GlobalVolume] * 1000 + 0.5);
    }

    private static int RowsOf(Score score, int pattern) => pattern >= 0 && pattern < score.Module.Patterns.Length ? score.Module.Patterns[pattern].Rows : 1;

    private static int Part(int value, int whole) => (int)((value * 2000L + whole) / (whole * 2L));

    /// <summary>1000 on the beat and a straight line down to 0 at the next, one step per tick.</summary>
    private static int Beat(Engine engine)
    {
        int[] song = engine.Gi;
        if (song[G.Tail] != 0 || song[G.Pattern] < 0) return 0;
        int rows = engine.Score.BeatOf(song[G.Pattern]), ticks = Math.Max(1, engine.TicksOnRow);
        long done = song[G.Row] % rows * (long)ticks + Math.Min(song[G.Tick], ticks - 1), whole = (long)rows * ticks;
        return (int)(1000 - (done * 2000 + whole) / (whole * 2));
    }
}
