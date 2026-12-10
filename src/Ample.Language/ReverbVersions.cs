namespace Ample.Language;

/// <summary>
/// The rule of the <c>reverb</c> block 2.0 (plan instrument-depth M13): a reverb with sections takes its decay as a time (room { time }), so the flat
/// <c>decay</c> and <c>rounding</c> of 1.x next to sections is ignored, and that is a warning. The measured model (<c>room { model nectar }</c>) reads
/// only its <c>nectar</c> section, so every other option written next to it is ignored (a warning too), and a <c>nectar</c> section without that model is ignored as well.
/// The same holds for Jezar's Freeverb (<c>room { model freeverb }</c>) and its <c>freeverb</c> section, and for kCyberCity (<c>room { model kcybercity }</c>).
/// </summary>
public static class ReverbVersions
{
    /// <summary>The flat options of the 1.x reverb that the 2.0 does not read.</summary>
    public static readonly IReadOnlyList<string> OneParameters = ["decay", "rounding"];

    /// <summary>The flat options the nectar model does not read either (its size and levels are in the nectar section).</summary>
    public static readonly IReadOnlyList<string> NectarParameters = ["size", "mix"];

    /// <summary>The models that read only a section of their own (the section has the name of the model).</summary>
    public static readonly IReadOnlyList<string> SectionModels = ["nectar", "freeverb", "kcybercity", "alien-spaceship"];

    /// <summary>Whether a reverb block is the measured model (<c>room { model nectar }</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the nectar model.</returns>
    public static bool IsNectar(BlockNode block) => ModelOf(block) == "nectar";

    /// <summary>Whether a reverb block is Jezar's Freeverb (<c>room { model freeverb }</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the freeverb model.</returns>
    public static bool IsFreeverb(BlockNode block) => ModelOf(block) == "freeverb";

    /// <summary>The model a reverb block writes in its room section (nectar, freeverb), or null for the room of AMPLE or another block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The model with a section of its own, or null.</returns>
    public static string? SectionModelOf(BlockNode block) => ModelOf(block) is { } m && SectionModels.Contains(m) ? m : null;

    private static string? ModelOf(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "reverb" ? block.Sections.LastOrDefault(s => s.Kind == "room")?.Parameters.LastOrDefault(p => p.Name == "model")?.Value.Trim().Trim('"') : null;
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
            yield return (p, $"{p.Name} {p.Value.Trim()} is an option of the 1.x reverb: this reverb has sections, so the option is ignored here.", "The 2.0 decay is room { time 1.5 s }.");
        }

        string? model = SectionModelOf(block);
        foreach (string other in SectionModels.Where(m => m != model))
        {
            string reader = Reader(other);
            foreach (Parameter p in block.Sections.Where(s => s.Kind == other).SelectMany(s => s.Parameters))
            {
                yield return (p, $"{other} {{ {p.Name} }} is read only by {reader}: it is ignored here.", $"Add room {{ model {other} }}.");
            }
        }

        if (model is null) yield break;
        foreach (Parameter p in block.Parameters.Where(p => NectarParameters.Contains(p.Name)))
        {
            string hint = model switch
            {
                "nectar" => p.Name == "mix" ? "Use nectar { wet 0.25 }." : "Use nectar { size 0.402 }.",
                "freeverb" => p.Name == "mix" ? "Use freeverb { wet 0.333 }." : "Use freeverb { room-size 0.5 }.",
                "kcybercity" => "Use kcybercity { regen 0.5  dry-wet 0.5 }.",
                _ => p.Name == "mix" ? "Use alien-spaceship { wet 0.5 }." : "Use alien-spaceship { regen 0.5 }.",
            };
            yield return (p, $"{p.Name} is not read by room {{ model {model} }}: it is ignored here.", hint);
        }

        if (model == "freeverb")
        {
            // the jezar flavour reads wet and dry, the stk flavour one mix knob: the knob of the other flavour would be ignored
            SectionNode? f = block.Sections.LastOrDefault(s => s.Kind == "freeverb");
            bool stk = f?.Parameters.LastOrDefault(p => p.Name == "flavour")?.Value.Trim().Trim('"') == "stk";
            foreach (Parameter p in f?.Parameters ?? [])
            {
                if (stk && p.Name is "wet" or "dry")
                {
                    yield return (p, $"freeverb {{ {p.Name} }} is not read by flavour stk: it is ignored here.", "Use freeverb { mix 0.75 }.");
                }
                else if (!stk && p.Name == "mix")
                {
                    yield return (p, "freeverb { mix } is read only by flavour stk: it is ignored here.", "Use freeverb { wet 0.333  dry 0.5 }, or add flavour stk.");
                }
            }
        }

        foreach (SectionNode s in block.Sections.Where(s => !SectionModels.Contains(s.Kind)))
        {
            foreach (Parameter p in s.Parameters.Where(p => !(s.Kind == "room" && p.Name == "model")))
            {
                string hint = $"Set {Reader(model)} in {model} {{ }}.";
                yield return (p, $"{s.Kind} {{ {p.Name} }} is not read by room {{ model {model} }}: it is ignored here.", hint);
            }
        }
    }

    // the name of a model with a section of its own, for the messages
    private static string Reader(string model) => model switch
    {
        "nectar" => "the measured reverb",
        "freeverb" => "Freeverb",
        "kcybercity" => "kCyberCity",
        _ => "the AlienSpaceship",
    };
}
