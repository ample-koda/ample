using Ample.Tracker.Playing;

namespace Ample.Tracker;

public static partial class TrackerPluginState
{
    public static partial byte[]? ToHostState(TrackerPlugin plugin, string backend, out TrackerIssue? why)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(backend);
        HostState state = PluginStates.Of(plugin, backend);
        why = state.Why;
        return state.Bytes;
    }

    public static partial TrackerPlugin WithHostState(TrackerPlugin plugin, string backend, byte[] state)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(state);
        return PluginStates.With(plugin, backend, state);
    }
}
