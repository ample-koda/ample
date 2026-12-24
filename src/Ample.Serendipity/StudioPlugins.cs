using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The places where instrument plugins join the Studio. Without plugins a block is never a plugin and the spec stays as it is; a build with plugins fills the
/// partial methods in.
/// </summary>
internal static partial class StudioPlugins
{
    /// <summary>Whether a block of this type plays an instrument plugin (its controls and its avatar come from the plugin).</summary>
    /// <param name="type">The block type.</param>
    /// <returns>True for a plugin block.</returns>
    public static bool IsPluginBlock(string type)
    {
        bool yes = false;
        IsPlugin(type, ref yes);
        return yes;
    }

    /// <summary>The spec as a block reads it: a plugin block gets the lines of its plugin.</summary>
    /// <param name="spec">The spec.</param>
    /// <param name="block">The block, or null.</param>
    /// <param name="songVersion">The version of the song (a VST3 plugin has the host of its version).</param>
    /// <returns>The spec, changed only for a known plugin block.</returns>
    public static SpecData SpecFor(SpecData spec, BlockNode? block, int songVersion)
    {
        SpecData read = spec;
        ForBlock(block, songVersion, ref read);
        return read;
    }

    /// <summary>Whether the Toolbox leaves a block type out.</summary>
    /// <param name="type">The block type.</param>
    /// <returns>True when it is not offered.</returns>
    public static bool HiddenFromToolbox(string type)
    {
        bool hidden = false;
        Hidden(type, ref hidden);
        return hidden;
    }

    static partial void IsPlugin(string type, ref bool yes);

    static partial void ForBlock(BlockNode? block, int songVersion, ref SpecData spec);

    static partial void Hidden(string type, ref bool hidden);
}
