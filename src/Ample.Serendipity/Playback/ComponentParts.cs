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

    /// <summary>The part of an instance that is heard last in a live chain (its output), or null when none of it runs live.</summary>
    /// <param name="live">The live blocks of the plan, from the source to the target.</param>
    /// <param name="instance">The instance.</param>
    /// <returns>The part.</returns>
    public static string? Output(IReadOnlyList<string> live, string instance)
    {
        ArgumentNullException.ThrowIfNull(live);
        string? last = null;
        foreach (string block in live)
        {
            if (InstanceOf(block) == instance) last = block;
        }

        return last;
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
