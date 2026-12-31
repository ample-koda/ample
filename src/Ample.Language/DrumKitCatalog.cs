namespace Ample.Language;

/// <summary>The built-in kits of the drums block with a one-line description each: the completion, the hover and the kit picker of Serendipity list them in this order.</summary>
public static partial class DrumKitCatalog
{
    /// <summary>The kit a drums block without <c>kit</c> plays.</summary>
    public const string Circuit = "ample-circuit";

    /// <summary>The built-in sound of AMPLE 0.1.32 and before, byte for byte.</summary>
    public const string Legacy = "ample-legacy-v0.1.32";

    /// <summary>The spellings that mean the old built-in sound on purpose (besides <see cref="Legacy"/>).</summary>
    public static readonly IReadOnlyList<string> LegacySpellings = ["builtin", "kit/tape"];

    /// <summary>The Big Rusty samples (CC0) as a kit.</summary>
    public const string Rusty = "pack:big-rusty";

    /// <summary>The kits, in the order they are listed.</summary>
    public static readonly IReadOnlyList<(string Name, string Description)> All =
    [
        (Circuit, "Tight kick, dark hats, open toms, stick ride"),
        ("808", "Long kick, snappy snare, clap, noise hats"),
        ("909", "Punchy kick, bright snare and hats, in balance from ample 4 (909 modern: the levels before it)"),
        ("chip", "Square kick and snare, short noise hats"),
        (Legacy, "Sound of AMPLE 0.1.32 and before, for old songs only"),
        (Rusty, "Big Rusty samples (CC0): kick, snare, hat, open hat, tom; needs the free pack"),
    ];
}
