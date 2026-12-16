using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>Whether plugin blocks run: the machine has plugin support on (Settings, Plugins) and the song switched plugins on (features { plugins on }).</summary>
public static class PluginPolicy
{
    /// <summary>Gets or sets whether this program has plugin support switched off by the person (the Studio sets it at the start). Programs that never set it keep their own behaviour.</summary>
    public static bool MachineSwitchedOff { get; set; }

    /// <summary>The reason a plugin block does nothing, or null when it may run.</summary>
    /// <param name="blockType">The block type.</param>
    /// <param name="doc">The song.</param>
    public static string? Off(string blockType, AmpleDocument doc)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (blockType is not ("plugin-instrument" or "plugin-effect")) return null;
        if (MachineSwitchedOff) return "AMP5003: plugin support is off on this computer (Settings, Plugins).";
        return AmpleVersions.PluginsOn(doc) ? null : "AMP5004: this song does not switch plugins on (features { plugins on } in the composition line).";
    }
}
