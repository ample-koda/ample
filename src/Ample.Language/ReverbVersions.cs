namespace Ample.Language;

/// <summary>
/// The rule of the <c>reverb</c> block 2.0 (plan instrument-depth M13): a reverb with sections takes its decay as a time (room { time }), so the flat
/// <c>decay</c> and <c>rounding</c> of 1.x next to sections would be ignored, and that is an error. The measured model (<c>room { model nectar }</c>) reads
/// only its <c>nectar</c> section, so every other option written next to it is an error too, and a <c>nectar</c> section without that model is one.
/// </summary>
public static class ReverbVersions
{
    /// <summary>The flat options of the 1.x reverb that the 2.0 does not read.</summary>
    public static readonly IReadOnlyList<string> OneParameters = ["decay", "rounding"];

    /// <summary>The flat options the nectar model does not read either (its size and levels are in the nectar section).</summary>
    public static readonly IReadOnlyList<string> NectarParameters = ["size", "mix"];

    /// <summary>Whether a reverb block is the measured model (<c>room { model nectar }</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the nectar model.</returns>
    public static bool IsNectar(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "reverb" && block.Sections.Any(s => s.Kind == "room" && s.Parameters.LastOrDefault(p => p.Name == "model")?.Value.Trim().Trim('"') == "nectar");
    }

    /// <summary>Those options written in a reverb with sections: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "reverb" || block.Sections.Count == 0) yield break;
        foreach (Parameter p in block.Parameters.Where(p => OneParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} {p.Value.Trim()} is an option of the 1.x reverb: this reverb has sections.", "The 2.0 decay is room { time 1.5 s }.");
        }

        bool nectar = IsNectar(block);
        if (!nectar)
        {
            foreach (Parameter p in block.Sections.Where(s => s.Kind == "nectar").SelectMany(s => s.Parameters))
            {
                yield return (p, $"nectar {{ {p.Name} }} is read only by the measured reverb.", "Add room { model nectar }.");
            }

            yield break;
        }

        foreach (Parameter p in block.Parameters.Where(p => NectarParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} is not read by room {{ model nectar }}.", p.Name == "mix" ? "Use nectar { wet 0.25 }." : "Use nectar { size 0.402 }.");
        }

        foreach (SectionNode s in block.Sections.Where(s => s.Kind != "nectar"))
        {
            foreach (Parameter p in s.Parameters.Where(p => !(s.Kind == "room" && p.Name == "model")))
            {
                yield return (p, $"{s.Kind} {{ {p.Name} }} is not read by room {{ model nectar }}.", "Set the measured reverb in nectar { }.");
            }
        }
    }
}
