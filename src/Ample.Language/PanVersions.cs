namespace Ample.Language;

/// <summary>
/// The rule of the <c>pan</c> block's models: without <c>model</c> (or with <c>model ample</c>) the block is the pan of AMPLE and sounds as before; with
/// <c>model mda-roundpan</c> it is the mda RoundPan (the two channels summed and turned round the listener), which reads only <c>angle</c> and <c>turn</c>.
/// So <c>angle</c> or <c>turn</c> without that model is an error (it would be ignored), and so is <c>pan</c> or <c>channels</c> with it.
/// One rule, one function: the parser calls <see cref="Problems"/>, the build and the twins read <see cref="IsRoundPan(BlockNode)"/>.
/// </summary>
public static class PanVersions
{
    /// <summary>The options only the RoundPan reads.</summary>
    public static readonly IReadOnlyList<string> RoundPanParameters = ["angle", "turn"];

    /// <summary>The options of the AMPLE pan that the RoundPan does not read.</summary>
    public static readonly IReadOnlyList<string> AmpleParameters = ["pan", "channels"];

    /// <summary>Whether a written model word (trimmed, without quotes) is the RoundPan.</summary>
    /// <param name="model">The written word, or null.</param>
    /// <returns>True for mda-roundpan.</returns>
    public static bool IsRoundPan(string? model) => model?.Trim().Trim('"') == "mda-roundpan";

    /// <summary>Whether a block is a pan with <c>model mda-roundpan</c>.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True for the RoundPan.</returns>
    public static bool IsRoundPan(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Type == "pan" && IsRoundPan(block.Parameters.LastOrDefault(p => p.Name == "model")?.Value);
    }

    /// <summary>The options written for the other model: (parameter, message, hint).</summary>
    /// <param name="block">The block.</param>
    /// <returns>The problems.</returns>
    public static IEnumerable<(Parameter Parameter, string Message, string Hint)> Problems(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Type != "pan") yield break;
        bool round = IsRoundPan(block);
        IReadOnlyList<string> foreign = round ? AmpleParameters : RoundPanParameters;
        foreach (Parameter p in block.Parameters.Where(p => foreign.Contains(p.Name)))
        {
            yield return round
                ? (p, $"{p.Name} is not read by model mda-roundpan.", "Use angle and turn, or remove the line.")
                : (p, $"{p.Name} is read only by model mda-roundpan.", "Add model mda-roundpan.");
        }
    }
}
