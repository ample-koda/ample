namespace Ample.Language;

/// <summary>
/// The rule of the <c>bitcrusher</c> block 2.0: <c>crusher { model bitglitter }</c> (and the other lo-fi models) picks one of the Airwindows lo-fi effects, which
/// reads only the section of its own name. The flat options of the plain bitcrusher (bits, downsample, mix) and the sections of the other models would be
/// ignored next to it, and that is an error, as is a model section without its model. The model <c>ample</c> (the default) is the plain bitcrusher set by the flat options.
/// </summary>
public static class BitcrusherVersions
{
    /// <summary>The models that read a section of their own (the section has the name of the model).</summary>
    public static readonly IReadOnlyList<string> SectionModels = ["bitglitter", "derez5", "pockey2"];

    /// <summary>The flat options the lo-fi models do not read (their own knobs are in their section).</summary>
    public static readonly IReadOnlyList<string> FlatParameters = ["bits", "downsample", "mix"];

    /// <summary>The model a bitcrusher block writes in its crusher section (a model with a section of its own), or null for the plain bitcrusher or another block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>bitglitter, derez5, pockey2 or null.</returns>
    public static string? ModelOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? model = block.Type == "bitcrusher"
            ? block.Sections.LastOrDefault(s => s.Kind == "crusher")?.Parameters.LastOrDefault(p => p.Name == "model")?.Value.Trim().Trim('"')
            : null;
        return model is not null && SectionModels.Contains(model) ? model : null;
    }

    /// <summary>The options written in a bitcrusher with sections that no model reads: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "bitcrusher" || block.Sections.Count == 0) yield break;
        string? model = ModelOf(block);
        foreach (string other in SectionModels.Where(m => m != model))
        {
            foreach (Parameter p in block.Sections.Where(s => s.Kind == other).SelectMany(s => s.Parameters))
            {
                yield return (p, $"{other} {{ {p.Name} }} is read only with crusher {{ model {other} }}.", $"Add crusher {{ model {other} }}.");
            }
        }

        if (model is null) yield break;
        foreach (Parameter p in block.Parameters.Where(p => FlatParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} is not read by crusher {{ model {model} }}.", $"Set the model in {model} {{ }}.");
        }
    }
}
