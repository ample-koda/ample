namespace Ample.Serendipity.Playback;

/// <summary>
/// The one map between a component instance as written and its parts in the song as it plays (plan/pulse/component-graph-live.md): the expansion names a
/// part <c>instance__node</c> (<c>ComponentExpanderAudio.NodeBlock</c>). The states, the preview and the meter all ask here.
/// </summary>
public static class ComponentParts
{
    /// <summary>The separator the expansion puts between an instance and the node of its part.</summary>
    public const string Separator = "__";

    /// <summary>The instance a part belongs to (the written block), or null for a block that is no part.</summary>
    /// <param name="block">The name in the expanded song.</param>
    /// <returns>The instance.</returns>
    public static string? InstanceOf(string block)
    {
        ArgumentNullException.ThrowIfNull(block);
        int at = block.IndexOf(Separator, StringComparison.Ordinal);
        return at > 0 ? block[..at] : null;
    }

    /// <summary>
    /// The part of an instance that is heard last in a plan and its branches (a mixer or send input, a key): the chain nearest the target first, then each
    /// branch the same way, so an instance inside a mixer input is found too (F5.1). Null when none of it runs live.
    /// </summary>
    /// <param name="plan">The plan.</param>
    /// <param name="instance">The instance.</param>
    /// <returns>The part.</returns>
    public static string? Output(FusePlan plan, string instance)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (Output(plan.Live, instance) is { } part) return part;
        return In(plan.Inputs, instance) ?? In(plan.Keys, instance);
    }

    private static string? In(IReadOnlyDictionary<string, FusePlan>? branches, string instance)
    {
        if (branches is null) return null;
        foreach (FusePlan branch in branches.Values)
        {
            if (Output(branch, instance) is { } part) return part;
        }

        return null;
    }

    // whether a name is "instance__node" for this instance (what InstanceOf says, without making the instance's name)
    private static bool IsPartOf(string block, string instance)
    {
        int at = block.IndexOf(Separator, StringComparison.Ordinal);
        return at > 0 && at == instance.Length && block.StartsWith(instance, StringComparison.Ordinal);
    }

    /// <summary>The part of an instance that is heard last in a live chain (its output), or null when none of it runs live.</summary>
    /// <param name="live">The live blocks of the plan, from the source to the target.</param>
    /// <param name="instance">The instance.</param>
    /// <returns>The part.</returns>
    public static string? Output(IReadOnlyList<string> live, string instance)
    {
        ArgumentNullException.ThrowIfNull(live);
        for (int i = live.Count - 1; i >= 0; i--)
        {
            if (IsPartOf(live[i], instance)) return live[i];   // by index and without a substring: a card meter asks twenty times a second (F5.1)
        }

        return null;
    }

    /// <summary>The states with one more entry per instance: the most urgent state of its parts (<c>FuseChainHost.BranchState</c>), so the board shows it.</summary>
    /// <param name="states">The states by expanded name.</param>
    /// <returns>The states, the instances added.</returns>
    public static IReadOnlyDictionary<string, FuseKind> WithInstances(IReadOnlyDictionary<string, FuseKind> states)
    {
        ArgumentNullException.ThrowIfNull(states);
        Dictionary<string, Dictionary<string, FuseKind>>? byInstance = null;
        foreach ((string block, FuseKind kind) in states)
        {
            if (InstanceOf(block) is not { } instance || states.ContainsKey(instance)) continue;
            byInstance ??= new(StringComparer.Ordinal);
            if (!byInstance.TryGetValue(instance, out Dictionary<string, FuseKind>? parts)) byInstance[instance] = parts = new(StringComparer.Ordinal);
            parts[block] = kind;
        }

        if (byInstance is null) return states;
        Dictionary<string, FuseKind> all = new(states, StringComparer.Ordinal);
        foreach ((string instance, Dictionary<string, FuseKind> parts) in byInstance) all[instance] = FuseChainHost.BranchState(parts);
        return all;
    }
}
