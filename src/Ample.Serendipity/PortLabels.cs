namespace Ample.Serendipity;

/// <summary>
/// The texts of the ports of a group card: an input reads "in1 · block" (the port, then the block inside it feeds), an output "block · out1" (the block it comes from,
/// then the port), so the block name always sits toward the inside of the card. The block name is small and dimmed and loses its middle when there is no room.
/// </summary>
public static class PortLabels
{
    /// <summary>The text between the port and the block.</summary>
    public const string Separator = " · ";

    /// <summary>
    /// The name of an output as a group card shows it: the name the song writes, with its number when that name does not tell the outputs of the block apart ("out"
    /// of a block with more outputs is "out1", as inputs are "in1"); a single output, and an output with a name of its own ("audio", "mix"), stays as it is.
    /// </summary>
    /// <param name="block">The block the output belongs to (null when unknown).</param>
    /// <param name="output">The output.</param>
    /// <param name="given">True when the name was given on the web (kept as it is).</param>
    /// <returns>The name.</returns>
    public static string OutputName(GraphNode? block, string output, bool given)
    {
        ArgumentNullException.ThrowIfNull(output);
        if (given || block is null) return output;
        string name = block.OutputLabel(output);
        int index = -1;
        for (int i = 0; i < block.Outputs.Count; i++)
        {
            if (block.Outputs[i] == output) { index = i; break; }
        }

        bool numbered = name.Length > 0 && char.IsAsciiDigit(name[^1]);
        bool vague = name == "out" || block.Outputs.Where(o => o != output).Any(o => block.OutputLabel(o) == name);
        return block.Outputs.Count > 1 && index >= 0 && !numbered && vague ? $"{name}{index + 1}" : name;
    }

    /// <summary>A text cut in its middle with an ellipsis so that it fits a width ("transition_riser_bus" becomes "transit…ser_bus"); the text itself when it fits.</summary>
    /// <param name="text">The text.</param>
    /// <param name="width">The room.</param>
    /// <param name="measure">The width of a text.</param>
    /// <returns>The text that fits (at least the ellipsis with a character of each end, when there is room for nothing).</returns>
    public static string MiddleEllipsis(string text, double width, Func<string, double> measure)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(measure);
        if (text.Length <= 2 || measure(text) <= width) return text;
        string best = $"{text[0]}…{text[^1]}";
        int low = 2, high = text.Length - 1;
        while (low <= high)
        {
            int keep = (low + high) / 2;
            int head = (keep + 1) / 2;
            string cut = $"{text[..head]}…{text[^(keep - head)..]}";
            if (measure(cut) <= width)
            {
                best = cut;
                low = keep + 1;
            }
            else
            {
                high = keep - 1;
            }
        }

        return best;
    }
}
