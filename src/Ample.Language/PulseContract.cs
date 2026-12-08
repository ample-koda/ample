namespace Ample.Language;

/// <summary>
/// The realtime categories of a block type (plan/pulse/segments-on-demand.md 20.2b, <c>pulse.realtimeClass</c> in the template). A refusal of today's planner is
/// <see cref="NotYet"/>, never <see cref="Cannot"/>.
/// </summary>
public enum RealtimeClass
{
    /// <summary>Realtime and exact with nothing else needed (no state across bars, no look-ahead, no analysis).</summary>
    Live,

    /// <summary>Realtime; needs the state of everything before (checkpoint, warm-up or convergence).</summary>
    History,

    /// <summary>Realtime with latency, or (reverse) a look-ahead over the whole input.</summary>
    Lookahead,

    /// <summary>Realtime once a global analysis of the signal exists.</summary>
    Analysis,

    /// <summary>Realtime-capable; only the planner or a twin lacks it.</summary>
    NotYet,

    /// <summary>Not a function of the song inside a time budget (AI generation, external tools).</summary>
    Cannot,

    /// <summary>Realtime with other, named live semantics (never exact).</summary>
    DeclaredLive,
}

/// <summary>The Pulse contract of a block type, read from <c>pulse</c> in its template.</summary>
/// <param name="RealtimeClasses">One or two categories.</param>
/// <param name="Note">A short line, mostly where the class is uncertain (empty: none).</param>
public sealed record PulseContract(IReadOnlyList<RealtimeClass> RealtimeClasses, string Note = "")
{
    /// <summary>Gets whether the block has the category.</summary>
    /// <param name="c">The category.</param>
    /// <returns>True when it is one of the block's categories.</returns>
    public bool Has(RealtimeClass c) => RealtimeClasses.Contains(c);

    /// <summary>The category of a word in a template (<c>not-yet</c>, <c>declared-live</c>, ...), or null when it is unknown.</summary>
    /// <param name="word">The word.</param>
    /// <returns>The category.</returns>
    public static RealtimeClass? ClassOf(string word) => word switch
    {
        "live" => RealtimeClass.Live,
        "history" => RealtimeClass.History,
        "lookahead" => RealtimeClass.Lookahead,
        "analysis" => RealtimeClass.Analysis,
        "not-yet" => RealtimeClass.NotYet,
        "cannot" => RealtimeClass.Cannot,
        "declared-live" => RealtimeClass.DeclaredLive,
        _ => null,
    };

    /// <summary>Reads the <c>pulse</c> object of a template.</summary>
    /// <param name="pulse">The object, or a missing property (undefined kind).</param>
    /// <returns>The contract, or null when there is none.</returns>
    public static PulseContract? Read(System.Text.Json.JsonElement pulse)
    {
        if (pulse.ValueKind != System.Text.Json.JsonValueKind.Object || !pulse.TryGetProperty("realtimeClass", out System.Text.Json.JsonElement classes)
            || classes.ValueKind != System.Text.Json.JsonValueKind.Array) return null;
        List<RealtimeClass> list = [];
        foreach (System.Text.Json.JsonElement c in classes.EnumerateArray())
        {
            if (ClassOf(c.GetString() ?? string.Empty) is { } known) list.Add(known);
        }

        return new PulseContract(list, pulse.TryGetProperty("note", out System.Text.Json.JsonElement note) ? note.GetString() ?? string.Empty : string.Empty);
    }
}

/// <summary>The Pulse contract of one input of a block (<c>pulse</c> in the input of a template).</summary>
/// <param name="Role">audio, key or analysis.</param>
/// <param name="Range">same, mirrored or analysis: which range of the input an output range needs.</param>
/// <param name="Optional">True when the block still makes sense without this input (an unused mixer lane).</param>
public sealed record PortPulse(string Role, string Range, bool Optional)
{
    /// <summary>Reads the <c>pulse</c> object of an input.</summary>
    /// <param name="input">The input object of the template.</param>
    /// <returns>The contract, or null when the input has none.</returns>
    public static PortPulse? Read(System.Text.Json.JsonElement input)
    {
        if (!input.TryGetProperty("pulse", out System.Text.Json.JsonElement p) || p.ValueKind != System.Text.Json.JsonValueKind.Object) return null;
        return new PortPulse(
            p.TryGetProperty("role", out System.Text.Json.JsonElement role) ? role.GetString() ?? string.Empty : string.Empty,
            p.TryGetProperty("range", out System.Text.Json.JsonElement range) ? range.GetString() ?? string.Empty : string.Empty,
            p.TryGetProperty("optional", out System.Text.Json.JsonElement optional) && optional.ValueKind == System.Text.Json.JsonValueKind.True);
    }
}
