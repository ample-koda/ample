using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Playback.Host;

/// <summary>
/// The trackers of a song in a player. A module may want plugins that this computer does not have, or that this host may not start. In the Studio that stops the build, because
/// the person can do something about it; a player plays the song without them and says so once.
/// </summary>
internal static class HostTrackers
{
    /// <summary>The song as this host plays it: a tracker whose plugins are not here plays with those slots silent.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="root">The folder of the project (the stage).</param>
    /// <param name="token">Stops the read of the modules.</param>
    /// <returns>The song and what to say, a sentence per tracker.</returns>
    public static (AmpleDocument Doc, IReadOnlyList<string> Warnings) Playable(AmpleDocument doc, string root, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(doc);
        List<string> warnings = [];
        AmpleDocument played = doc;
        foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "tracker" && !b.Skipped))
        {
            if (Without(block, root, warnings, token) is { } silent) played = played.WithBlock(silent);
        }

        return (played, warnings);
    }

    private static BlockNode? Without(BlockNode block, string root, List<string> warnings, CancellationToken token)
    {
        TrackerLoaded? loaded = TrackerFiles.TryLoad(BuildFiles.Of(root, null), block, TrackerLimits.Default, token).Loaded;
        if (loaded is null || loaded.Module.Plugins.IsEmpty) return null;   // music that cannot be read is said by the block itself
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, TrackerPreflight.ClockOf(block), 0, TrackerLimits.Default, token);
        if (TrackerPluginHost.Facts(root, loaded, settings, live: false) is not { Missing.Count: > 0 } facts) return null;
        int slots = facts.Missing.Count;
        warnings.Add($"{block.Name}: {slots} {(slots == 1 ? "plugin" : "plugins")} of the module {(slots == 1 ? "is" : "are")} not played here: {string.Join(' ', facts.Missing)}");
        // a sample that is gone still stops the block: missing silent would hide that too
        if (settings.SilentWhenMissing || loaded.Missing.Count > 0) return null;
        return AmpleVersions.WithParameters(block, [.. block.Parameters.Where(p => p.Name != "missing"), new Parameter("missing", "silent", block.Line)]);
    }
}
