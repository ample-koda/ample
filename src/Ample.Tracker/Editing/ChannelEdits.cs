namespace Ample.Tracker.Editing;

/// <summary>Changes the channels.</summary>
internal static class ChannelEdits
{
    // Makes the channels anew: from has the old number of each new one, or 0 for an empty one; to has the new number of each old one,
    // or -1.
    private static void Take(EditState state, int[] from, int[] to, TrackerChannel[] strips)
    {
        TrackerModule m = state.Now;
        List<TrackerPattern> patterns = [];
        foreach (TrackerPattern p in m.Patterns)
        {
            TrackerCell[] cells = new TrackerCell[p.Rows * from.Length];
            for (int r = 0; r < p.Rows; r++)
            {
                for (int c = 0; c < from.Length; c++) cells[r * from.Length + c] = from[c] == 0 ? CellEdits.Nothing : p.Cells[r * p.Channels + from[c] - 1];
            }

            patterns.Add(p with { Channels = from.Length, Cells = [.. cells] });
        }

        List<RawPeriod> periods = [];
        foreach (RawPeriod r in m.RawPeriods)
        {
            for (int c = 0; c < from.Length; c++)
            {
                if (from[c] == r.Channel) periods.Add(r with { Channel = c + 1 });
            }
        }

        state.Move("channel", to);
        state.Now = m with { Channels = [.. strips], Patterns = [.. patterns], RawPeriods = [.. periods] };
    }

    // Puts a channel at a number; old is the channel that its cells come from, or 0.
    private static void Put(EditState state, int at, int old, TrackerChannel strip)
    {
        TrackerModule m = state.Now;
        int count = m.Channels.Length;
        if (count >= ModelLimits.Channels)
        {
            state.Over($"A module has at most {ModelLimits.Channels} channels.");
            return;
        }

        if (at < 1 || at > count + 1)
        {
            state.NotThere($"channel {at}: a new one can be 1 to {count + 1}");
            return;
        }

        int[] from = new int[count + 1], to = new int[count + 1];
        TrackerChannel[] strips = new TrackerChannel[count + 1];
        to[0] = -1;
        for (int i = 0; i <= count; i++)
        {
            from[i] = i + 1 < at ? i + 1 : i + 1 == at ? old : i;
            strips[i] = i + 1 == at ? strip : m.Channels[(i + 1 < at ? i + 1 : i) - 1];
            if (i + 1 < at) to[i + 1] = i + 1;
            else if (i + 1 > at) to[i] = i + 1;
        }

        Take(state, from, to, strips);
    }

    /// <summary>Adds a channel, at a number or behind the last.</summary>
    internal static void Add(EditState state, int? at, string name)
    {
        if (EditRun.IsLine(state, "A name", name)) Put(state, at ?? state.Now.Channels.Length + 1, 0, new TrackerChannel(name));
    }

    /// <summary>Adds a copy of a channel right behind it.</summary>
    internal static void Duplicate(EditState state, int channel)
    {
        if (state.HasChannel(channel)) Put(state, channel + 1, channel, state.Now.Channels[channel - 1]);
    }

    /// <summary>Deletes a channel and its cells.</summary>
    internal static void Delete(EditState state, int channel)
    {
        int count = state.Now.Channels.Length;
        if (!state.HasChannel(channel)) return;
        if (count == 1)
        {
            state.Over("A module has at least one channel.");
            return;
        }

        int[] from = new int[count - 1], to = new int[count + 1];
        TrackerChannel[] strips = new TrackerChannel[count - 1];
        to[0] = -1;
        for (int i = 1; i <= count; i++) to[i] = i < channel ? i : i == channel ? -1 : i - 1;
        for (int i = 0; i < from.Length; i++)
        {
            from[i] = i + 1 < channel ? i + 1 : i + 2;
            strips[i] = state.Now.Channels[from[i] - 1];
        }

        Take(state, from, to, strips);
    }

    /// <summary>Moves a channel to another number.</summary>
    internal static void Move(EditState state, int channel, int number)
    {
        int count = state.Now.Channels.Length;
        if (!state.HasChannel(channel) || !state.HasChannel(number)) return;
        int[] from = new int[count], to = new int[count + 1];
        TrackerChannel[] strips = new TrackerChannel[count];
        to[0] = -1;
        for (int i = 1; i <= count; i++)
        {
            int at = i == channel ? number : i > channel && i <= number ? i - 1 : i < channel && i >= number ? i + 1 : i;
            to[i] = at;
            from[at - 1] = i;
            strips[at - 1] = state.Now.Channels[i - 1];
        }

        Take(state, from, to, strips);
    }

    /// <summary>Sets what is said about a channel; null leaves it.</summary>
    internal static void Set(EditState state, int channel, string? name, int? pan, int? volume, bool? surround, bool? muted, int? plugin, string? color)
    {
        if (!state.HasChannel(channel) || (name is not null && !EditRun.IsLine(state, "A name", name))) return;
        TrackerChannel c = state.Now.Channels[channel - 1];
        if (name is not null) c = c with { Name = name };
        if (pan is not null && state.Within("The pan", pan.Value, 0, 256)) c = c with { Pan = pan.Value };
        if (volume is not null && state.Within("The volume of a channel", volume.Value, 0, 64)) c = c with { Volume = volume.Value };
        if (surround is not null) c = c with { Surround = surround.Value };
        if (muted is not null) c = c with { Muted = muted.Value };
        if (plugin is not null && state.Within("The plugin", plugin.Value, 0, ModelLimits.Plugins)) c = c with { Plugin = plugin.Value };
        if (color is not null)
        {
            int value = EditRun.Color(state, color);
            c = c with { Color = value < 0 ? null : value };
        }

        if (state.Refused) return;
        TrackerChannel[] all = [.. state.Now.Channels];
        all[channel - 1] = c;
        state.Now = state.Now with { Channels = [.. all] };
    }
}
