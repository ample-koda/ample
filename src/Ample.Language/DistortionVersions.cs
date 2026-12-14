namespace Ample.Language;

/// <summary>
/// The rule of the <c>distortion</c> block 2.0: <c>saturation { model density3 }</c> (or purestdrive, mackity, tube2, desk4, peaksonly) picks one of the Airwindows saturations, which
/// reads only the section of its own name. The flat options of the plain distortion (drive, mode, tone, level, mix) and the sections of the other models would be
/// ignored next to it, and that is an error, as is a model section without its model. The model <c>peaksonly</c> has no knobs and no section.
/// The model <c>ample</c> (the default) is the plain distortion set by the flat options.
/// </summary>
public static class DistortionVersions
{
    /// <summary>The models that read a section of their own (the section has the name of the model).</summary>
    public static readonly IReadOnlyList<string> SectionModels = ["density3", "purestdrive", "mackity", "tube2", "desk4"];

    /// <summary>Every model of the saturation section: the models with a section of their own, and peaksonly, which has no knobs and so no section.</summary>
    public static readonly IReadOnlyList<string> Models = [.. SectionModels, "peaksonly"];

    /// <summary>The flat options the saturation models do not read (their own knobs are in their section).</summary>
    public static readonly IReadOnlyList<string> FlatParameters = ["drive", "mode", "tone", "level", "mix", "oversample"];

    /// <summary>The oversample word of the shaping of AMPLE 0.2.2 and ample 1 and 2: four points on a straight line, no filters (ample 3 shapes at 4x).</summary>
    public const string LegacyOversample = "ample-legacy-v0.2.2";

    /// <summary>The oversample word of the shaping at four times the rate (the default from ample 3 on).</summary>
    public const string Oversample4x = "4x";

    /// <summary>The version from which a distortion without an oversample line shapes at 4x.</summary>
    public const int OversampleSince = 3;

    /// <summary>
    /// Whether a distortion shapes as 0.2.2 did: the block's own <c>oversample</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 3 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsLegacyOversample(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "oversample")?.Value;
        return IsLegacyOversample(written, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether an oversample word (null or empty when not written) gives the 0.2.2 shaping in a block of <paramref name="blockVersion"/>.</summary>
    /// <param name="written">The value of the oversample line as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool IsLegacyOversample(string? written, int blockVersion)
    {
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word == LegacyOversample : blockVersion < OversampleSince;
    }

    /// <summary>The oversample word a distortion plays (<see cref="IsLegacyOversample(BlockNode, int)"/>), for readers that hand words on.</summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static string OversampleOf(BlockNode block, int songVersion) => IsLegacyOversample(block, songVersion) ? LegacyOversample : Oversample4x;

    /// <summary>
    /// The step of ample 2 to 3: the plain distortion shapes at four times the rate (oversample 4x); a block of ample 1 or 2 keeps its sound with
    /// oversample <see cref="LegacyOversample"/>. A block with a saturation model does not run the plain distortion and is left as it is, so is a block that
    /// already writes oversample.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>The block, with the word added where it keeps the sound.</returns>
    public static BlockNode KeepOldShaping(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "distortion" || ModelOf(block) is not null || block.Parameters.Any(p => p.Name == "oversample")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("oversample", LegacyOversample, block.Line)]);
    }

    /// <summary>The model a distortion block writes in its saturation section (a model with a section of its own, or peaksonly), or null for the plain distortion or another block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>density3, purestdrive, mackity, tube2, desk4, peaksonly or null.</returns>
    public static string? ModelOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? model = block.Type == "distortion"
            ? block.Sections.LastOrDefault(s => s.Kind == "saturation")?.Parameters.LastOrDefault(p => p.Name == "model")?.Value.Trim().Trim('"')
            : null;
        return model is not null && Models.Contains(model) ? model : null;
    }

    /// <summary>The options written in a distortion with sections that no model reads: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "distortion" || block.Sections.Count == 0) yield break;
        string? model = ModelOf(block);
        foreach (string other in SectionModels.Where(m => m != model))
        {
            foreach (Parameter p in block.Sections.Where(s => s.Kind == other).SelectMany(s => s.Parameters))
            {
                yield return (p, $"{other} {{ {p.Name} }} is read only with saturation {{ model {other} }}.", $"Add saturation {{ model {other} }}.");
            }
        }

        if (model is null) yield break;
        foreach (Parameter p in block.Parameters.Where(p => FlatParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} is not read by saturation {{ model {model} }}.", $"Set the model in {model} {{ }}.");
        }
    }
}
