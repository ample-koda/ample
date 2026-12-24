namespace Ample.Tracker.Playing;

/// <summary>Plays a plan without sound and keeps where every row starts.</summary>
internal static class RowWalk
{
    /// <summary>Every row in the order of play.</summary>
    internal static List<TrackerRowTime> All(Score score, TrackerPlan plan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        List<TrackerRowTime> rows = [];
        if (!score.Options.PlayPatterns) return rows;
        Engine engine = new(score, null, null, false);
        engine.EndFrame = plan.SongFrames;
        engine.Passes = plan.Passes;
        int count = 0;
        while (engine.Frame < plan.SongFrames)
        {
            engine.BeginTick();
            int[] g = engine.Gi;
            if (g[G.Ended] != 0) break;
            if (engine.RowBegan) rows.Add(new TrackerRowTime(engine.Frame, g[G.Order], g[G.Pattern], g[G.Row], g[G.Pass], g[G.Speed], g[G.Tempo]));
            engine.Frame += g[G.Left];
            g[G.Left] = 0;
            if ((++count & 1023) == 0) token.ThrowIfCancellationRequested();
        }

        return rows;
    }
}
