namespace Ample.Language;

/// <summary>
/// How a VST3 plugin is hosted, one rule for the checks, the build, the live twins and the migration. Up to 0.3.1 the host had the numbers for sound and for notes the
/// wrong way round: a plugin that takes notes was an effect, any other an instrument, its sound output was never switched on, its two halves were not connected and
/// a changed knob did not reach the part that makes the sound. From ample 4 the host is right. A song of ample 3 or older keeps the old host, because the kind of a plugin
/// decides whether its block builds at all, and what it plays. <c>vst3-host ample-legacy-v0.3.1</c> keeps the old host in a block; <c>vst3-host fixed</c> asks for the
/// right one in an older song.
/// </summary>
public static class Vst3Host
{
    /// <summary>The name of the line.</summary>
    public const string Parameter = "vst3-host";

    /// <summary>The word of the right host (the default from ample 4 on).</summary>
    public const string Fixed = "fixed";

    /// <summary>The word of the old host (0.3.1 is the last release that had it).</summary>
    public const string Legacy = "ample-legacy-v0.3.1";

    /// <summary>The first version whose blocks get the right host when they say nothing.</summary>
    public const int FixedFrom = 4;

    // ForeignPlugins makes the id of a VST3 plugin as vst3.<vendor>.<name>
    private const string IdStart = "vst3.";

    /// <summary>The block types the line belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { PluginSchema.BlockType, PluginSchema.EffectType };

    /// <summary>Whether a block names a VST3 plugin: only then the line means something.</summary>
    /// <param name="block">The block.</param>
    public static bool IsVst3(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return Types.Contains(block.Type) && Said(block, "plugin").StartsWith(IdStart, StringComparison.Ordinal);
    }

    /// <summary>Whether a block gets the old host.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsLegacy(BlockNode block, int songVersion) =>
        IsVst3(block) && IsLegacy(Said(block, "plugin"), Said(block, Parameter), AmpleVersions.OfBlock(block, songVersion));

    /// <summary>Whether a block gets the old host, from the words of its lines.</summary>
    /// <param name="plugin">The plugin id.</param>
    /// <param name="word">What the line says ("" when it is not written).</param>
    /// <param name="version">The version the block is read as.</param>
    public static bool IsLegacy(string plugin, string? word, int version)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        if (!plugin.StartsWith(IdStart, StringComparison.Ordinal)) return false;
        return CurveCalls.Word(word ?? string.Empty) switch
        {
            Legacy => true,
            Fixed => false,
            _ => version < FixedFrom,
        };
    }

    /// <summary>
    /// The name under which a project keeps what the takes of a plugin were made with: the id, and for a VST3 plugin with the right host the id and <c>..2</c>, so
    /// two blocks of one song with another host never mark each other's take outdated. No id holds two dots.
    /// </summary>
    /// <param name="plugin">The plugin id.</param>
    /// <param name="legacy">Whether it has the old host.</param>
    public static string PrintName(string plugin, bool legacy)
    {
        ArgumentNullException.ThrowIfNull(plugin);
        return !legacy && plugin.StartsWith(IdStart, StringComparison.Ordinal) ? plugin + "..2" : plugin;
    }

    /// <summary>
    /// The lines of a block as the identity of its take has them: the word of the right host for every block that has that host, none for one with the old host, so
    /// a take of an older song is found again.
    /// </summary>
    /// <param name="block">The block, as it is built (<see cref="AmpleVersions"/>).</param>
    public static IEnumerable<Parameter> Identity(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (!Types.Contains(block.Type)) return block.Parameters;
        IEnumerable<Parameter> rest = block.Parameters.Where(p => p.Name != Parameter);
        return IsVst3(block) && !IsLegacy(block, AmpleVersions.Current) ? rest.Append(new Parameter(Parameter, Fixed, block.Line)) : rest;
    }

    /// <summary>The step from ample 3 (a sound choice): a block with a VST3 plugin that says nothing gets the word of the old host; any other block is left as it is.</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepLegacy(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return !IsVst3(block) || block.Parameters.Any(p => p.Name == Parameter)
            ? block
            : AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter(Parameter, Legacy, block.Line)]);
    }

    private static string Said(BlockNode block, string name) =>
        block.Parameters.LastOrDefault(p => p.Name == name) is { } p ? CurveCalls.Word(p.Value) : string.Empty;
}
