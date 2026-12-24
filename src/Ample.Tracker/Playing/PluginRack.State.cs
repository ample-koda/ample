namespace Ample.Tracker.Playing;

internal sealed partial class PluginRack
{
    /// <summary>The states of the plugins of the machine, one per slot; null when one of them gives none.</summary>
    internal byte[][]? HostStates()
    {
        byte[][] states = new byte[Count][];
        for (int i = 0; i < Count; i++)
        {
            states[i] = [];
            if (!hosted[i]) continue;
            byte[]? state = host!.SaveState(slots[i].Slot);
            if (state is null) return null;
            states[i] = state;
        }

        return states;
    }

    /// <summary>Gives the plugins of the machine their states; false when one refuses.</summary>
    internal bool SetHostStates(byte[][] states)
    {
        for (int i = 0; i < Count; i++)
        {
            if (hosted[i] && !host!.RestoreState(slots[i].Slot, states[i])) return false;
        }

        return true;
    }

    /// <summary>Keeps how the slots are now, for a song that starts here.</summary>
    internal void Give(PluginChase to)
    {
        to.Close();
        to.Values = [.. Values];
        to.Dry = [.. Dry];
        to.Programs = [.. Programs];
        to.Memory = new double[Count][];
        to.Marks = new int[Count][];
        for (int i = 0; i < Count; i++)
        {
            bool wave = Effects[i].Kind == BuiltInKind.Lfo;
            to.Memory[i] = wave ? [.. Effects[i].Memory] : [];
            to.Marks[i] = wave ? [.. Effects[i].Marks] : [];
        }
    }

    /// <summary>Sets every slot as the rows before the first one left it, right after <see cref="Reset"/>. Echoes and notes from before are missing.</summary>
    internal void Take(PluginChase from)
    {
        if (from.Dry.Length != Count) return;
        for (int i = 0; i < Values.Length; i++) Values[i] = from.Values[i];
        for (int i = 0; i < Programs.Length; i++) Programs[i] = from.Programs[i];
        for (int i = 0; i < Count; i++)
        {
            Dry[i] = from.Dry[i];
            mixedDry[i] = from.Dry[i];
            BuiltIn effect = Effects[i];
            for (int k = 0; k < effect.Knobs.Length; k++)
            {
                double value = from.Values[i * Parameters + k];
                if (effect.Knobs[k] != value) effect.Set(k, value);
            }

            for (int m = 0; m < from.Memory[i].Length; m++) effect.Memory[m] = from.Memory[i][m];
            for (int m = 0; m < from.Marks[i].Length; m++) effect.Marks[m] = from.Marks[i][m];
        }

        for (int i = 0; i < from.Events.Length; i++)
        {
            int slot = from.Events[i].Slot, place = PlaceOf(slot);
            if (place >= 0 && hosted[place]) host!.Send(slot, from.Events[i].Event);
        }
    }

    /// <summary>Writes everything but the plugins of the machine. No event waits between two blocks.</summary>
    internal void Save(StateWriter to)
    {
        int known = 0;
        for (int i = 0; i < Values.Length; i++) known += Values[i] >= 0 ? 1 : 0;
        to.Put(known);
        for (int i = 0; i < Values.Length; i++)
        {
            if (Values[i] < 0) continue;
            to.Put(i);
            to.PutDouble(Values[i]);
        }

        to.PutDoubles(Dry);
        to.PutDoubles(mixedDry);
        to.PutInts(Held);
        to.PutInts(Programs);
        to.PutInts(delayAt);
        to.PutInts(dryAt);
        for (int i = 0; i < delays.Length; i++) to.PutFloats(delays[i]);
        for (int i = 0; i < Count; i++)
        {
            to.PutFloats(dryDelays[i]);
            to.PutDoubles(Effects[i].Knobs);
            to.PutFloats(Effects[i].Line);
            to.PutInts(Effects[i].Marks);
            to.PutDoubles(Effects[i].Memory);
        }
    }

    /// <summary>Reads what <see cref="Save"/> wrote.</summary>
    internal void Load(StateReader from)
    {
        waiting = 0;
        Offset = 0;
        Array.Fill(Values, -1);
        int known = from.TakeInt(0, Values.Length);
        for (int i = 0; i < known && from.Good; i++)
        {
            int at = from.TakeInt(0, Values.Length - 1);
            Values[at] = from.TakeDouble();
        }

        from.TakeDoubles(Dry);
        from.TakeDoubles(mixedDry);
        from.TakeInts(Held);
        from.TakeInts(Programs);
        from.TakeInts(delayAt);
        from.TakeInts(dryAt);
        for (int i = 0; i < delays.Length; i++)
        {
            from.TakeFloats(delays[i]);
            if (delayAt[i] < 0 || delayAt[i] >= Math.Max(1, delays[i].Length / 2)) from.Good = false;
        }

        for (int i = 0; i < Count; i++)
        {
            if (dryAt[i] < 0 || dryAt[i] >= Math.Max(1, dryDelays[i].Length / 2)) from.Good = false;
            from.TakeFloats(dryDelays[i]);
            BuiltIn effect = Effects[i];
            from.TakeDoubles(effect.Knobs);
            if (!from.Good || !effect.HasGoodKnobs())
            {
                from.Good = false;
                return;
            }

            effect.Tune();
            from.TakeFloats(effect.Line);
            from.TakeInts(effect.Marks);
            from.TakeDoubles(effect.Memory);
            if (!effect.HasGoodMarks()) from.Good = false;
        }
    }
}
