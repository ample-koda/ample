namespace Ample.Language;

/// <summary>
/// The kit a song names without a name of its sounds. From ample 4 <c>kit 909</c> plays <c>909 balanced</c>; ample 2 and 3 played <c>909 modern</c> (the table is <c>byAmple</c> in
/// spec/drum-kits.json). An older song gets the name it played written out wherever it names a built-in kit: <c>kit</c>, <c>fallback</c>, the folders of <c>map</c> and the
/// <c>source</c> of a <c>voice</c> section. The browser twin is <c>explicitKit</c>, <c>explicitMap</c> and <c>explicitSource</c> in <c>web/lib/drum-kit-names.mjs</c>.
/// </summary>
public static class KitDefaults
{
    /// <summary>The version from which <c>kit 909</c> without a name plays <c>balanced</c>.</summary>
    public const int BalancedFrom = 4;

    /// <summary>Gets the blocks that name a kit.</summary>
    public static IReadOnlySet<string> Types { get; } = new HashSet<string>(StringComparer.Ordinal) { "drums", "drum-voice" };

    /// <summary>The step from ample 3: the names that ample 3 played, written out. A value it changes keeps its text of before for the identity of a take.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The block; the same object when it names no kit whose default changed.</returns>
    public static BlockNode Keep(BlockNode block) => Keep(block, BalancedFrom - 1);

    /// <summary>The names that a song of ample N played, written out.</summary>
    /// <param name="block">The block.</param>
    /// <param name="ample">The ample N.</param>
    /// <returns>The block; the same object when nothing changes.</returns>
    public static BlockNode Keep(BlockNode block, int ample)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type)) return block;
        List<Parameter> parameters = [.. block.Parameters.Select(p => Kept(p, ValueOf(block.Type, p, ample)))];
        List<SectionNode> sections = block.Type == "drums" ? [.. block.Sections.Select(s => Kept(s, ample))] : block.Sections;
        bool inSections = !sections.SequenceEqual(block.Sections);
        if (!inSections && parameters.SequenceEqual(block.Parameters)) return block;
        return AmpleVersions.WithParameters(block, parameters, inSections ? sections : null);
    }

    /// <summary>Whether a drums block plays the new default kit in its <c>fallback</c> or <c>map</c>: no other part of its plan says which sounds those are.</summary>
    /// <param name="block">The block, as the build reads it.</param>
    /// <returns>True when it does.</returns>
    public static bool InFallbackOrMap(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "drums" && block.Parameters.Any(p => p.Name is "fallback" or "map" && ValueOf(block.Type, p, BalancedFrom - 1) != p.Value);
    }

    /// <summary>Whether a song may name such a kit (<see cref="UpgradeStep.InText"/>).</summary>
    /// <param name="lines">The lines of the song.</param>
    /// <returns>True when one may.</returns>
    public static bool MayBeIn(IReadOnlyList<string> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Any(line => Changed.Any(kit => line.Contains(kit, StringComparison.Ordinal)));
    }

    // the kits whose default name is another one from BalancedFrom on
    private static readonly string[] Changed =
        [.. DrumKitCatalog.Names.Where(k => k.Value.DefaultName(BalancedFrom - 1) != k.Value.DefaultName(BalancedFrom)).Select(k => k.Key)];

    private static string ValueOf(string type, Parameter p, int ample) => p.Name switch
    {
        "kit" => DrumKitCatalog.Explicit(p.Value, ample),
        "fallback" when type == "drums" => DrumKitCatalog.Explicit(p.Value, ample),
        "map" when type == "drums" => DrumKitCatalog.ExplicitMap(p.Value, ample),
        _ => p.Value,
    };

    private static Parameter Kept(Parameter p, string value) => value == p.Value ? p : p with { Value = value, Before = p.Identity };

    private static SectionNode Kept(SectionNode section, int ample)
    {
        if (section.Kind != "voice" || !section.Parameters.Any(p => p.Name == "source" && DrumKitCatalog.ExplicitSource(p.Value, ample) != p.Value)) return section;
        SectionNode copy = new()
        {
            Kind = section.Kind,
            Label = section.Label,
            Path = section.Path,
            Line = section.Line,
            Column = section.Column,
            CloseLine = section.CloseLine,
            CloseColumn = section.CloseColumn,
        };
        copy.Parameters.AddRange(section.Parameters.Select(p => p.Name == "source" ? Kept(p, DrumKitCatalog.ExplicitSource(p.Value, ample)) : p));
        copy.Sections.AddRange(section.Sections);
        return copy;
    }
}
