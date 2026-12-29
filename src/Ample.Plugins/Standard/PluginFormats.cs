using System.Text;
using Ample.Language;

namespace Ample.Plugins.Standard;

/// <summary>What AMPLE does with one ability of a plugin, per format. An empty text is a plain yes; a text that starts with "no" is a no with its reason.</summary>
/// <param name="What">The ability.</param>
/// <param name="Clap">CLAP.</param>
/// <param name="Vst3">VST3, in songs of ample 4 and later.</param>
/// <param name="Legacy">The older format of 2.x.</param>
/// <param name="Standard">A plugin of the AMPLE Standard.</param>
public sealed record PluginAbility(string What, string Clap, string Vst3, string Legacy, string Standard);

/// <summary>
/// What each plugin format can do in AMPLE, in one place: what a block refuses is read from it, and <c>docs/plugin-formats.md</c> is made from it. What one plugin can do is
/// less: its own buses and window are in its scan record.
/// </summary>
public static class PluginFormats
{
    private const string Yes = "";

    /// <summary>Gets a sidechain: the audio of another block at the key input.</summary>
    public static PluginAbility Sidechain { get; } = new("Sidechain (the key input)", "the second input of the plugin",
        "the second input of the plugin", "no: the key is left out, with a warning", Yes);

    /// <summary>Gets the whole table.</summary>
    public static IReadOnlyList<PluginAbility> All { get; } =
    [
        new("Notes and velocity", Yes, Yes, Yes, Yes),
        new("Controllers, pitch bend and channel pressure", "as MIDI", "only what the plugin gives a controller to", Yes, Yes),
        new("Pressure per note", "as MIDI", "no", Yes, Yes),
        new("Note expression per note", "no", "no", "no", "no"),
        Sidechain,
        new("Extra outputs (out2 to out5)", Yes, "no", Yes, Yes),
        new("A parameter changes on its own frame", Yes, Yes, "once per 64 frames", "the plugin decides"),
        new("Changes the plugin makes itself", "while its window is open", "live, and a preset while its window is open", "while its window is open", Yes),
        new("The plugin is told that it plays live or renders a build", "from ample 4", Yes, "no", "no"),
        new("Another latency while it plays", "while it plays live, and the block is placed with it from the next start",
            "while it plays live, and the block is placed with it from the next start", "no", "no"),
        new("State", Yes, "the sound and the page of the window", Yes, Yes),
    ];

    /// <summary>Whether the plugin has to be started with the input for the key on: a VST3 plugin takes one only while it is off.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="block">The block. It is read here and not told by the caller: who only asks how a block plays does not say that it has a key, and two answers for one
    /// block would start its plugin again and again.</param>
    /// <returns>True for a VST3 plugin of ample 4 and later, in a block with a connected key.</returns>
    public static bool StartsWithKey(InstalledPlugin plugin, BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        ArgumentNullException.ThrowIfNull(block);
        return plugin.Foreign is { Format: "vst3" } && !plugin.OldHost && block.Froms.Any(f => !f.Disabled && f.Input == "key");
    }

    /// <summary>The warning for a key that the plugin does not get.</summary>
    /// <param name="plugin">The plugin.</param>
    /// <param name="inputs">How many inputs the running plugin has.</param>
    /// <returns>The warning, or null when the key goes in.</returns>
    public static string? KeyLeftOut(InstalledPlugin plugin, int inputs)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return plugin.Foreign is { } f && (f.Format == "legacy" || plugin.OldHost || inputs < 2) ? $"{plugin.Name} has no sidechain here: the key of the block is not used." : null;
    }

    private static bool No(string text) => text == "no" || text.StartsWith("no:", StringComparison.Ordinal);

    /// <summary>The table as Markdown.</summary>
    /// <returns>The text.</returns>
    public static string Markdown()
    {
        StringBuilder text = new();
        text.Append("| | CLAP | VST3 (from ample 4) | Legacy 2.x | AMPLE Standard |\n|---|---|---|---|---|\n");
        foreach (PluginAbility a in All)
        {
            text.Append("| ").Append(a.What);
            foreach (string cell in (string[])[a.Clap, a.Vst3, a.Legacy, a.Standard]) text.Append(" | ").Append(Cell(cell));
            text.Append(" |\n");
        }

        return text.ToString();
    }

    private static string Cell(string text) => text.Length == 0 ? "yes" : No(text) ? text : "yes: " + text;
}
