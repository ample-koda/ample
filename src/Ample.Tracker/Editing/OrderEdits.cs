namespace Ample.Tracker.Editing;

/// <summary>Changes the order lists.</summary>
internal static class OrderEdits
{
    // An order list by its number from 0, or null and refused.
    private static TrackerSequence? Get(EditState state, int sequence)
    {
        if (sequence >= 0 && sequence < state.Now.Sequences.Length) return state.Now.Sequences[sequence];
        state.NotThere($"sequence {sequence + 1}");
        return null;
    }

    private static void Keep(EditState state, int sequence, TrackerSequence s)
    {
        if (s.Orders.Length > ModelLimits.Orders)
        {
            state.Over($"A sequence has at most {ModelLimits.Orders} orders.");
            return;
        }

        TrackerSequence[] all = [.. state.Now.Sequences];
        all[sequence] = s;
        state.Now = state.Now with { Sequences = [.. all] };
    }

    // The value of an order: -1 is skip, -2 is end; -1 and refused when there is no such pattern.
    private static int Value(EditState state, int pattern)
    {
        if (pattern == -1) return TrackerSequence.Skip;
        if (pattern == -2) return TrackerSequence.End;
        return state.Pattern(pattern) is null ? -1 : pattern;
    }

    private static bool AreThere(EditState state, TrackerSequence s, int order, int count)
    {
        if (order >= 0 && order < s.Orders.Length && count >= 1 && order + count <= s.Orders.Length) return true;
        if (count < 1) state.Bad("The number of orders is at least 1.");
        else state.NotThere(count == 1 ? $"order {order}" : $"orders {order} to {order + count - 1}");
        return false;
    }

    /// <summary>Sets an order.</summary>
    internal static void Set(EditState state, int sequence, int order, int pattern)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null || !AreThere(state, s, order, 1)) return;
        int value = Value(state, pattern);
        if (value < 0) return;
        ushort[] orders = [.. s.Orders];
        orders[order] = (ushort)value;
        Keep(state, sequence, s with { Orders = [.. orders] });
    }

    // The orders with others put in at a place; the restart goes along with its order.
    private static TrackerSequence With(TrackerSequence s, int at, List<ushort> more)
    {
        List<ushort> orders = [];
        for (int i = 0; i <= s.Orders.Length; i++)
        {
            if (i == at) orders.AddRange(more);
            if (i < s.Orders.Length) orders.Add(s.Orders[i]);
        }

        return s with { Orders = [.. orders], Restart = s.Restart > 0 && s.Restart >= at ? s.Restart + more.Count : s.Restart };
    }

    private static TrackerSequence Without(TrackerSequence s, int at, int count)
    {
        List<ushort> orders = [];
        for (int i = 0; i < s.Orders.Length; i++)
        {
            if (i < at || i >= at + count) orders.Add(s.Orders[i]);
        }

        int restart = s.Restart >= at + count ? s.Restart - count : s.Restart > at ? at : s.Restart;
        return s with { Orders = [.. orders], Restart = Math.Min(restart, Math.Max(0, orders.Count - 1)) };
    }

    /// <summary>Puts an order in; the place behind the last one is good too.</summary>
    internal static void Insert(EditState state, int sequence, int order, int pattern)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null) return;
        if (order < 0 || order > s.Orders.Length)
        {
            state.NotThere($"order {order}");
            return;
        }

        int value = Value(state, pattern);
        if (value >= 0) Keep(state, sequence, With(s, order, [(ushort)value]));
    }

    /// <summary>Takes orders out.</summary>
    internal static void Delete(EditState state, int sequence, int order, int count)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is not null && AreThere(state, s, order, count)) Keep(state, sequence, Without(s, order, count));
    }

    /// <summary>Moves orders; to is the place of the first one afterwards.</summary>
    internal static void Move(EditState state, int sequence, int order, int to, int count)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null || !AreThere(state, s, order, count)) return;
        if (to < 0 || to + count > s.Orders.Length)
        {
            state.NotThere($"order {to} to move to: {count} from there on do not fit");
            return;
        }

        List<ushort> moved = [];
        for (int i = 0; i < count; i++) moved.Add(s.Orders[order + i]);
        TrackerSequence made = With(Without(s, order, count), to, moved);
        int restart = s.Restart;
        if (restart >= order && restart < order + count) restart = to + restart - order;
        else if (restart > 0)
        {
            int left = restart >= order + count ? restart - count : restart;
            restart = left >= to ? left + count : left;
        }

        Keep(state, sequence, made with { Restart = restart });
    }

    /// <summary>Repeats orders behind themselves.</summary>
    internal static void Duplicate(EditState state, int sequence, int order, int count)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null || !AreThere(state, s, order, count)) return;
        List<ushort> more = [];
        for (int i = 0; i < count; i++) more.Add(s.Orders[order + i]);
        Keep(state, sequence, With(s, order + count, more));
    }

    /// <summary>Gives an order its own copy of its pattern.</summary>
    internal static void MakeUnique(EditState state, int sequence, int order)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null || !AreThere(state, s, order, 1)) return;
        if (s.Orders[order] >= TrackerSequence.Skip)
        {
            state.Bad("This order plays no pattern.");
            return;
        }

        int number = PatternEdits.Duplicate(state, s.Orders[order]);
        if (number >= 0) Set(state, sequence, order, number);
    }

    /// <summary>Adds an order list, empty or a copy; -1 is empty.</summary>
    internal static void Add(EditState state, string name, int copyOf)
    {
        TrackerModule m = state.Now;
        if (m.Sequences.Length >= ModelLimits.Sequences)
        {
            state.Over($"A module has at most {ModelLimits.Sequences} sequences.");
            return;
        }

        if (!EditRun.IsLine(state, "A name", name)) return;
        int tempo = m.Sequences.Length > 0 ? m.Sequences[0].Tempo : 1250000, speed = m.Sequences.Length > 0 ? m.Sequences[0].Speed : 6;
        TrackerSequence? s = copyOf < 0 ? new TrackerSequence("", [], 0, tempo, speed) : Get(state, copyOf);
        if (s is not null) state.Now = m with { Sequences = [.. m.Sequences, s with { Name = name }] };
    }

    /// <summary>Deletes an order list; the last one stays.</summary>
    internal static void DeleteList(EditState state, int sequence)
    {
        TrackerModule m = state.Now;
        if (Get(state, sequence) is null) return;
        if (m.Sequences.Length == 1)
        {
            state.Over("A module has at least one sequence.");
            return;
        }

        int[] to = new int[m.Sequences.Length + 1];
        List<TrackerSequence> left = [];
        for (int i = 0; i < m.Sequences.Length; i++)
        {
            to[i + 1] = i < sequence ? i + 1 : i == sequence ? -1 : i;
            if (i != sequence) left.Add(m.Sequences[i]);
        }

        state.Move("sequence", to);
        state.Now = m with { Sequences = [.. left] };
    }

    /// <summary>Sets the name, the restart order, the tempo or the speed; null leaves one.</summary>
    internal static void SetList(EditState state, int sequence, string? name, int? restart, double? tempo, int? speed)
    {
        TrackerSequence? s = Get(state, sequence);
        if (s is null || (name is not null && !EditRun.IsLine(state, "A name", name))) return;
        if (name is not null) s = s with { Name = name };
        if (restart is not null)
        {
            if (restart.Value < -1 || restart.Value >= Math.Max(1, s.Orders.Length))
            {
                state.NotThere($"order {restart.Value} to start again at");
                return;
            }

            s = s with { Restart = restart.Value };
        }

        if (tempo is not null && state.Within("The tempo", tempo.Value, 1, 1000)) s = s with { Tempo = (int)Math.Floor(tempo.Value * 10000 + 0.5) };
        if (speed is not null && state.Within("The speed", speed.Value, 1, 255)) s = s with { Speed = speed.Value };
        if (!state.Refused) Keep(state, sequence, s);
    }
}
