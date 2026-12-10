namespace Ample.Language;

/// <summary>
/// The rule of the chorus model <c>stereo-ensemble</c> (<c>voices { model stereo-ensemble }</c>, the Airwindows StereoEnsemble): it reads only its
/// <c>stereo-ensemble</c> section, so the flat depth, period and mix and every other section written next to it would be ignored, and that is an error;
/// a <c>stereo-ensemble</c> section without that model is one too.
/// </summary>
public static class ChorusVersions
{
    /// <summary>The flat options of the chorus that the stereo-ensemble does not read.</summary>
    public static readonly IReadOnlyList<string> FlatParameters = ["depth", "period", "mix"];

    /// <summary>Whether a chorus block is the StereoEnsemble (<c>voices { model stereo-ensemble }</c>).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the model.</returns>
    public static bool IsEnsemble(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "chorus"
            && block.Sections.LastOrDefault(s => s.Kind == "voices")?.Parameters.LastOrDefault(p => p.Name == "model")?.Value.Trim().Trim('"') == "stereo-ensemble";
    }

    /// <summary>The options a chorus with sections writes that its model does not read: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "chorus" || block.Sections.Count == 0) yield break;
        if (!IsEnsemble(block))
        {
            foreach (Parameter p in block.Sections.Where(s => s.Kind == "stereo-ensemble").SelectMany(s => s.Parameters))
            {
                yield return (p, $"stereo-ensemble {{ {p.Name} }} is read only by the StereoEnsemble.", "Add voices { model stereo-ensemble }.");
            }

            yield break;
        }

        foreach (Parameter p in block.Parameters.Where(p => FlatParameters.Contains(p.Name)))
        {
            yield return (p, $"{p.Name} is not read by voices {{ model stereo-ensemble }}.", "Set it in stereo-ensemble { depth 50 %  level 100 % }.");
        }

        foreach (SectionNode s in block.Sections.Where(s => s.Kind != "stereo-ensemble"))
        {
            foreach (Parameter p in s.Parameters.Where(p => !(s.Kind == "voices" && p.Name == "model")))
            {
                yield return (p, $"{s.Kind} {{ {p.Name} }} is not read by voices {{ model stereo-ensemble }}.", "Set the StereoEnsemble in stereo-ensemble { }.");
            }
        }
    }
}
