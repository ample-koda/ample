using System.Collections.Immutable;
using Ample.Audio.Voice;
using Ample.Language;
using Ample.Tracker.Foundations;

namespace Ample.Audio.Engine;

/// <summary>The sounds that come with the <c>opl</c> block. All were made for AMPLE; none comes from a game, a card or a driver. Twin: OPL_PRESETS in
/// web/lib/tracker-host/opl-block.mjs; both are compared with spec-tests/opl/presets.json.</summary>
public static class OplPresets
{
    /// <summary>The word for no preset: the sound starts from the defaults of the options.</summary>
    public const string None = "none";

    /// <summary>What an operator plays when nothing is written: the defaults of the options of <c>op</c>.</summary>
    internal const string Neutral = "01 01 0C 0C F4 F4 46 46 00 00 00 00";

    /// <summary>The names with their bytes, in the order of the choice.</summary>
    internal static readonly (string Name, string Bytes)[] All =
    [
        ("electric-piano", "01 01 1C 00 F3 F2 46 26 00 00 04 00"),
        ("glass-bells", "07 02 18 00 F4 F3 F5 F4 00 00 00 00"),
        ("hollow-organ", "21 22 08 08 F0 F0 07 07 00 02 01 00"),
        ("brass-stab", "21 21 16 00 84 94 25 17 00 00 0C 00"),
        ("plucked-string", "02 01 1A 00 F5 F4 A6 96 01 00 0A 00"),
        ("round-bass", "01 01 20 00 F5 F3 36 47 00 00 06 00"),
        ("growl-bass", "21 21 10 00 F3 F2 35 28 01 00 0E 00"),
        ("soft-pad", "61 21 22 04 42 41 14 14 00 00 02 00"),
        ("reed", "22 21 1D 00 93 A2 14 27 02 00 08 00"),
        ("marimba", "04 01 22 00 F8 F5 F8 F7 00 00 00 00"),
        ("square-lead", "21 61 3F 06 F0 F1 0F 17 00 06 00 00"),
        ("wide-organ", "21 22 10 0C F0 F0 07 07 00 00 01 00 24 21 14 0A F0 F0 07 07 00 02 01 00"),
    ];

    /// <summary>Gets the names of the presets, <see cref="None"/> first.</summary>
    public static IReadOnlyList<string> Names { get; } = [None, .. All.Select(p => p.Name)];

    /// <summary>Gets the words for how the operators are joined, in the order of the template.</summary>
    public static IReadOnlyList<string> Connections { get; } = [.. SynthPatchReader.OplConnections.Select(c => c.Word)];

    /// <summary>The word of the connection of a sound.</summary>
    /// <param name="patch">The sound.</param>
    /// <returns>One of <see cref="Connections"/>.</returns>
    public static string ConnectionOf(OplPatch patch)
    {
        ArgumentNullException.ThrowIfNull(patch);
        return SynthPatchReader.OplConnectionOf(patch);
    }

    /// <summary>The additive bits of a connection and whether it has four operators.</summary>
    /// <param name="word">One of <see cref="Connections"/>.</param>
    /// <returns>What the chip gets.</returns>
    public static (bool Four, int First, int Second) BitsOf(string word)
    {
        (_, bool four, int first, int second) = SynthPatchReader.OplConnections.First(c => c.Word == word);
        return (four, first, second);
    }

    /// <summary>The sound of a block as the build reads it.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="block">The block.</param>
    /// <param name="template">Its template.</param>
    /// <returns>The sound.</returns>
    /// <exception cref="Ample.Core.Abstractions.AmpleException">A file, a preset or a section cannot be used.</exception>
    public static OplSound SoundOf(string projectRoot, BlockNode block, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(template);
        return OplRenderer.SoundOf(projectRoot, block, template);
    }

    /// <summary>The bytes of a preset.</summary>
    /// <param name="name">Its name, or <see cref="None"/>.</param>
    /// <returns>The patch, or null when there is no such preset.</returns>
    public static OplPatch? Find(string name)
    {
        if (name is null || name.Length == 0 || name == None) return FromHex(Neutral);
        foreach ((string known, string bytes) in All)
        {
            if (known == name) return FromHex(bytes);
        }

        return null;
    }

    /// <summary>A patch from hex digits with spaces or commas between them; null when it is not a text of 12 or 24 bytes (11 bytes are read too).</summary>
    internal static OplPatch? FromHex(string text)
    {
        if (text.Any(c => !char.IsAsciiHexDigit(c) && c is not (' ' or ',' or '\t'))) return null;
        byte[] data = [.. text.Select(c => (byte)c)];
        return OplPatch.TryParse(data, out OplPatch? patch, out _) ? patch : null;
    }

    /// <summary>The bytes of a second pair that nobody wrote.</summary>
    internal static ImmutableArray<byte> NeutralPair => FromHex(Neutral)!.Bytes;
}
