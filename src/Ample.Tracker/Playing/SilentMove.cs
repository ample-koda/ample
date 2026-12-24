namespace Ample.Tracker.Playing;

/// <summary>Moves the voices of an engine on without making sound.</summary>
internal static class SilentMove
{
    /// <summary>Goes to the end of the tick, or to the next note from outside when that comes first. Gives how many voices sounded.</summary>
    internal static int Go(Engine engine, VoiceReader reader)
    {
        int frames = (int)Math.Min(engine.Gi[G.Left], engine.NextOutside - engine.Frame), count = 0;
        for (int c = 0; c < engine.Score.Voices; c++)
        {
            int v = c * V.Size, w = c * W.Size;
            if (engine.Vi[v + V.Length] == 0 || engine.Vi[v + V.Sounding] == 0) continue;
            count++;
            if (engine.Vi[v + V.Opl] != 0) continue;
            int after = Math.Max(0, engine.Vi[v + V.Ramp] - reader.Skip(c, frames));
            engine.Vd[w + W.GainL] = engine.Vd[w + W.GoalL] - engine.Vd[w + W.StepL] * after;
            engine.Vd[w + W.GainR] = engine.Vd[w + W.GoalR] - engine.Vd[w + W.StepR] * after;
            engine.Vi[v + V.Ramp] = after;
        }

        engine.MoveMaster(frames);
        engine.Frame += frames;
        engine.Gi[G.Left] -= frames;
        return count;
    }
}
