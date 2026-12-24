using Ample.Language;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity;

/// <summary>The instrument plugins (the Standard host and the built-in cat) in the Studio.</summary>
internal static partial class StudioPlugins
{
    static partial void IsPlugin(string type, ref bool yes) => yes = type is "plugin-instrument" or "plugin-effect" or MiauwPlugin.BlockType;

    static partial void ForBlock(BlockNode? block, int songVersion, ref SpecData spec) => spec = PluginCatalog.For(spec, block, songVersion);

    // the plugin-instrument block is not offered for now (owner, 2026-11-29); a song that has it still works
    static partial void Hidden(string type, ref bool hidden) => hidden = type is "plugin-instrument" or "plugin-effect";
}

/// <summary>Only the native Studio runs plugins (also for --mcp builds).</summary>
public partial class App
{
    static partial void InstallPlugins()
    {
        // plugin support is off until the person switches it on (Settings, Plugins): a plugin is a program that runs with the rights of the Studio
        if (ForeignPlugins.MachineEnabled()) StandardHost.Install();
        else Ample.Audio.Engine.PluginPolicy.MachineSwitchedOff = true;
    }
}

/// <summary>A plugin instrument plays notes.</summary>
public static partial class BlockActivity
{
    static partial void ExtendKinds(Dictionary<string, string> kinds)
    {
        kinds["plugin-instrument"] = "note";
        kinds["plugin-effect"] = "sweep";
    }
}
