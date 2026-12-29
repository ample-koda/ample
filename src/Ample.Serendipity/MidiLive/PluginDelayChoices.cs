namespace Ample.Serendipity.MidiLive;

/// <summary>How far ahead a plugin on the keys runs (<see cref="Ample.Plugins.Standard.PluginSharedKeys.ShortDelay"/>).</summary>
public static class PluginDelayChoices
{
    /// <summary>The default: it starts at 384 frames.</summary>
    public const string Normal = "normal";

    /// <summary>Half of that, with more risk of gaps.</summary>
    public const string Short = "short";

    /// <summary>Gets the choices with their words, the default first.</summary>
    public static IReadOnlyList<(string Value, string Label)> Labels { get; } = [(Normal, "Normal"), (Short, "Short")];

    /// <summary>Holds a value from a file to a known one.</summary>
    /// <param name="value">The value.</param>
    /// <returns>The value, or <see cref="Normal"/>.</returns>
    public static string Known(string? value) => value == Short ? Short : Normal;
}
