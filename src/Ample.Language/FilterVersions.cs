namespace Ample.Language;

/// <summary>
/// The rule of the <c>filter</c> block 2.0 (plan instrument-depth ID03): a filter that writes <c>model</c> (clean, ladder or diode) runs on the filters of the voice
/// engine and takes their types, slopes and options; a filter without it is the 1.x filter, byte for byte, so no old song changes. A 2.0 word in a filter without a
/// model is ignored (a warning), and so is a model in a block pinned to 1.x or a type the model cannot do. The model is behind the sections switch
/// until the instrument-depth track ships. One rule, one function: the parser calls <see cref="Problems"/>, the build reads <see cref="IsTwo"/>.
/// </summary>
public static class FilterVersions
{
    /// <summary>The parameters only a 2.0 filter has.</summary>
    public static readonly IReadOnlyList<string> TwoParameters = ["model", "drive", "gain", "vowel"];

    /// <summary>The types of the 1.x filter.</summary>
    public static readonly IReadOnlyList<string> OneTypes = ["lowpass", "highpass", "bandpass", "notch"];

    /// <summary>The slopes of the 1.x filter.</summary>
    public static readonly IReadOnlyList<string> OneSlopes = ["12", "24", "36", "48"];

    /// <summary>The types each model takes (the same table as <c>Ample.Audio.Voice.Filters.Takes</c>, checked by a test).</summary>
    public static readonly IReadOnlyDictionary<string, IReadOnlyList<string>> ModelTypes = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal)
    {
        ["clean"] = ["lowpass", "highpass", "bandpass", "notch", "peak", "allpass", "lowshelf", "highshelf", "comb+", "comb-", "formant"],
        ["ladder"] = ["lowpass", "highpass", "bandpass"],
        ["diode"] = ["lowpass", "bandpass"],
    };

    private static string? Written(BlockNode block, string name) =>
        block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v ? v : null;

    /// <summary>Whether a block is a 2.0 filter (it writes a model).</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a filter with a model.</returns>
    public static bool IsTwo(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        // a model in a block pinned to 1.x is ignored (AMP2106 warns): the block is the 1.x filter, as the build reads it
        bool pinnedOne = block.Class == "pinned" && !Sections.VersionTakes(block.Version, "2.0");
        return block.Type == "filter" && !pinnedOne && Written(block, "model") is not null;
    }

    /// <summary>The model a filter runs with: the written one, or nothing for a 1.x filter (also one whose model is ignored by its pin).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The model, or an empty text.</returns>
    public static string ModelOf(BlockNode block) => IsTwo(block) ? Written(block, "model")! : string.Empty;

    /// <summary>What is wrong with the version words of a filter block: (parameter, code, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <param name="sectionsOn">Whether the sections switch is on (the 2.0 filter ships with the instrument-depth track).</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Code, string Message, string Hint)> Problems(BlockNode block, bool sectionsOn)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "filter") yield break;
        Parameter? model = block.Parameters.LastOrDefault(p => p.Name == "model");
        string? modelWord = Written(block, "model");
        string type = Written(block, "type") ?? "lowpass", slope = Written(block, "slope") ?? "12";
        if (modelWord is null)
        {
            foreach (Parameter p in block.Parameters)
            {
                // a word of 2.0 only; a typing error in type or slope is not one (the 1.x filter reads it as before)
                bool two = (TwoParameters.Contains(p.Name) && p.Name != "model")
                    || (p.Name == "type" && !OneTypes.Contains(type) && ModelTypes["clean"].Contains(type))
                    || (p.Name == "slope" && slope is "6" or "18");
                if (two)
                {
                    yield return (p, "AMP2106", $"{p.Name} {p.Value.Trim()} is an option of the filter 2.0: this filter has no model, so it is the 1.x filter and the option is ignored here.",
                        "Add model clean (or ladder, diode) to use the filters of the voice engine; a filter without a model sounds as before.");
                }
            }

            yield break;
        }

        if (!sectionsOn)
        {
            yield return (model!, "AMP6020", "filter model is not supported yet in this AMPLE version.", string.Empty);
            yield break;
        }

        if (block.Class == "pinned" && !Sections.VersionTakes(block.Version, "2.0"))
        {
            yield return (model!, "AMP2106", $"model is an option of the filter 2.0, and this block is pinned to {block.Version}: the model is ignored here.",
                "Remove the model, or pin the block to 2.0 (the sound changes).");
            yield break;
        }

        if (!ModelTypes.TryGetValue(modelWord, out IReadOnlyList<string>? types))
        {
            yield return (model!, "AMP2107", $"model {modelWord}: a filter model is clean, ladder or diode.", string.Empty);
            yield break;
        }

        if (!types.Contains(type))
        {
            Parameter at = block.Parameters.LastOrDefault(p => p.Name == "type") ?? model!;
            yield return (at, "AMP2107", $"A {modelWord} filter has no {type}: it takes {string.Join(", ", types)}.",
                "Choose another type, or model clean, which takes every type.");
        }
    }
}
