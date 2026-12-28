// After OpenMPT soundlib/Snd_fx.cpp and Sndmix.cpp (BSD-3-Clause, see LICENSES/OpenMPT.txt).
namespace Ample.Tracker.Playing;

// The state of the engine in words. Notes of the ear and mutes belong to the person and not to the song, so they are not in it.

internal sealed partial class Engine
{
    private bool IsKept(int c)
    {
        if (c < Score.Ear) return true;
        if (c < Score.Spare) return false;
        int v = c * V.Size, owner = Vi[v + V.Owner];
        return owner <= Score.Ear && (Vi[v + V.Length] != 0 || owner != 0 || Vi[v + V.PlugNote] != 0);
    }

    /// <summary>Writes the engine.</summary>
    internal void Save(StateWriter to)
    {
        to.Put(Frame);
        to.Put(Lost);
        to.PutInts(Clock.State);
        if (Outer.Runs) to.Put(Outer.Steady);
        to.PutInts(Gi);
        int count = 0;
        for (int c = 0; c < Score.Voices; c++) count += IsKept(c) ? 1 : 0;
        to.Put(count);
        for (int c = 0; c < Score.Voices; c++)
        {
            if (!IsKept(c)) continue;
            to.Put(c);
            for (int i = 0; i < V.Size; i++) to.Put(i == V.Muted || i == V.MuteLeft ? 0 : Vi[c * V.Size + i]);
            for (int i = 0; i < W.Size; i++) to.PutDouble(Vd[c * W.Size + i]);
        }

        SaveTurned(to);
        Rests.Save(to);
        if (Paula is not null)
        {
            count = 0;
            for (int c = 0; c < Score.Voices; c++) count += IsKept(c) && Paula.IsUsed(c) ? 1 : 0;
            to.Put(count);
            for (int c = 0; c < Score.Voices; c++)
            {
                if (!IsKept(c) || !Paula.IsUsed(c)) continue;
                to.Put(c);
                int at = to.Room(PaulaBank.Words);
                if (at + PaulaBank.Words <= to.Words.Length) Paula.Save(c, to.Words, at);
            }
        }

        if (Opl is null) return;
        int from = to.Room(Opl.StateWords);
        if (from + Opl.StateWords <= to.Words.Length) Opl.Save(to.Words, from);
    }

    /// <summary>The frames that EFx turned: sample, word of 32 frames, marks.</summary>
    private void SaveTurned(StateWriter to)
    {
        int count = 0;
        for (int i = 0; i < Turned.Marks.Length; i++)
        {
            foreach (int marks in Turned.Marks[i]) count += marks != 0 ? 1 : 0;
        }

        to.Put(count);
        for (int i = 0; i < Turned.Marks.Length; i++)
        {
            for (int word = 0; word < Turned.Marks[i].Length; word++)
            {
                if (Turned.Marks[i][word] == 0) continue;
                to.Put(i);
                to.Put(word);
                to.Put(Turned.Marks[i][word]);
            }
        }
    }

    /// <summary>Reads the engine into one that is new.</summary>
    internal void Load(StateReader from)
    {
        Frame = from.Take(0, 1L << 52);
        Lost = from.TakeInt(0, int.MaxValue);
        from.TakeInts(Clock.State);
        if (!Clock.IsPossible) from.Good = false;
        if (Outer.Runs) Outer.Steady = from.Take(0, 1L << 52);
        from.TakeInts(Gi);
        if (Gi[G.Left] < 0 || Gi[G.Outside] < 0 || Gi[G.Outside] > options.Notes.Length || Gi[G.Speed] < 1 || Gi[G.Tempo] < 1) from.Good = false;
        if (Gi[G.Pattern] < -1 || Gi[G.Pattern] >= Score.Module.Patterns.Length || Gi[G.Row] < 0 || Gi[G.Order] < 0) from.Good = false;
        if (Gi[G.NextOrder] < 0 || Gi[G.NextRow] < 0 || Gi[G.Pass] < 0 || Gi[G.Random] == 0) from.Good = false;
        if (!Within(Gi[G.LastMoved], Score.Voices - 1) || !Within(Gi[G.OldFilter], 1) || !IsMasterPossible()) from.Good = false;
        int count = from.TakeInt(0, Score.Voices), last = -1;
        for (int n = 0; n < count && from.Good; n++)
        {
            int c = from.TakeInt(last + 1, Score.Voices - 1), v = c * V.Size;
            last = c;
            for (int i = 0; i < V.Size; i++) Vi[v + i] = from.TakeInt(int.MinValue, int.MaxValue);
            for (int i = 0; i < W.Size; i++) Vd[c * W.Size + i] = from.TakeDouble();
            if (!IsPossible(v)) from.Good = false;
        }

        count = from.TakeInt(0, Math.Max(0, Turned.Words));
        for (int n = 0; n < count && from.Good; n++)
        {
            int sample = from.TakeInt(0, Turned.Marks.Length - 1);
            int word = from.TakeInt(0, Math.Max(0, Turned.Marks[sample].Length - 1)), marks = from.TakeInt(int.MinValue, int.MaxValue);
            if (word < Turned.Marks[sample].Length) Turned.Set(sample, word, marks);
            else from.Good = false;
        }

        Rests.Load(from, Frame, Score.Voices, Score.Channels);
        if (Paula is not null)
        {
            count = from.TakeInt(0, Score.Voices);
            for (int n = 0; n < count && from.Good; n++)
            {
                int c = from.TakeInt(0, Score.Voices - 1);
                if (!from.Fits(PaulaBank.Words)) return;
                if (!Paula.Load(c, from.Words, from.At)) from.Good = false;
                from.At += PaulaBank.Words;
            }
        }

        if (Opl is null || !from.Fits(Opl.StateWords)) return;
        if (!Opl.Load(from.Words, from.At)) from.Good = false;
        from.At += Opl.StateWords;
    }

    /// <summary>Whether the glide of the global volume can be as it was read.</summary>
    private bool IsMasterPossible() => Within(Gi[G.MasterFrom], Whole) && Gi[G.MasterGoal] >= -1 && Gi[G.MasterGoal] <= Whole
        && Within(Gi[G.MasterLeft], Gi[G.MasterFrames]) && (Gi[G.MasterLeft] == 0 || Gi[G.MasterFrames] > 0);

    private static bool Within(int value, int most) => value >= 0 && value <= most;

    /// <summary>Whether the numbers of a voice point at things that are there.</summary>
    private bool IsPossible(int v)
    {
        int sample = Vi[v + V.Sample], length = Vi[v + V.Length], start = Vi[v + V.LoopStart], end = Vi[v + V.LoopEnd];
        if (!Within(sample, Score.Samples.Length - 1) || !Within(Vi[v + V.Swap], Score.Samples.Length - 1)) return false;
        if (!Within(Vi[v + V.Instr], Score.Instruments.Length - 1) || !Within(Vi[v + V.Owner], Score.Spare)) return false;
        // a voice that is over keeps the loop of the sound it had: nobody reads it before the next sound brings its own
        int longest = length == 0 ? int.MaxValue : Math.Max(1, FramesOf(Score.Samples[sample]));
        if (!Within(length, Math.Max(1, FramesOf(Score.Samples[sample]))) || start < 0 || !Within(end, longest)) return false;
        if (Vi[v + V.Loop] != 0 && start >= end) return false;
        if (Math.Abs((long)Vi[v + V.Bent]) > Score.MostCents || !Within(Vi[v + V.Finetune], 65535)) return false;
        if (Vi[v + V.Pos] < -1073741824 || Vi[v + V.Pos] > 1073741823) return false;
        double part = Vd[v / V.Size * W.Size + W.Frac], step = Vd[v / V.Size * W.Size + W.IncFrac];
        if (part < 0 || part >= 4294967296.0 || step < 0 || step >= 4294967296.0 || Vi[v + V.Inc] < 0) return false;
        return Within(Vi[v + V.Kernel], 5) && Within(Vi[v + V.AutoPos], 255) && Within(Vi[v + V.Macro], 15) && Within(Vi[v + V.PlugNote], 127) && Within(Vi[v + V.PlugArp], 127)
            && Within(Vi[v + V.PlugChannel], 16) && Within(Vi[v + V.PlugSlot], 255) && Vi[v + V.VolPos] >= 0 && Vi[v + V.PanPos] >= 0
            && Vi[v + V.PitchPos] >= 0 && Within(Vi[v + V.Cutoff], 127) && Within(Vi[v + V.Resonance], 127) && Within(Vi[v + V.RealPan], 256)
            && Vi[v + V.Ramp] >= 0 && Within(Vi[v + V.LoopRow], ModelLimits.Rows) && Vi[v + V.LoopCount] >= 0;
    }
}
