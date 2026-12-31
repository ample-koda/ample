// Made by node tools/gen-drum-kits.mjs from spec/drum-kits.json; do not edit.
namespace Ample.Language;

public static partial class DrumKitCatalog
{
    /// <summary>The names and versions of every built-in kit made of voices, and the name of each ample N.</summary>
    public static readonly IReadOnlyDictionary<string, KitNameTable> Names = new Dictionary<string, KitNameTable>(StringComparer.Ordinal)
    {
        ["ample-circuit"] = new(
            ["clap", "rim", "kick", "snare", "hat", "open", "lowtom", "tom", "hightom", "crash", "ride"],
            [(1, "classic"), (2, "modern")],
            [("classic", [new("1", 1)]), ("modern", [new("2", 2)])]),
        ["808"] = new(
            ["kick", "snare", "clap", "rim", "cowbell", "hat", "open", "tom", "lowtom", "hightom", "crash", "ride"],
            [(1, "classic"), (2, "modern")],
            [("classic", [new("1", 1)]), ("modern", [new("2", 2)])]),
        ["909"] = new(
            ["kick", "snare", "clap", "rim", "hat", "open", "tom", "lowtom", "hightom", "crash", "ride"],
            [(1, "classic"), (2, "modern"), (4, "balanced")],
            [("classic", [new("1", 1)]), ("modern", [new("2", 2)]), ("balanced", [new("3", 4)])]),
        ["chip"] = new(
            ["kick", "snare", "hat", "open", "clap", "rim", "tom", "lowtom", "hightom", "crash", "ride"],
            [(1, "classic")],
            [("classic", [new("1", 1)])]),
    };
}
