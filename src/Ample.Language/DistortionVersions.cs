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
    public static readonly IReadOnlyList<string> FlatParameters = ["drive", "mode", "tone", "level", "mix"];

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
