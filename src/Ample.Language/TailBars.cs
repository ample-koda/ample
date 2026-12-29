namespace Ample.Language;

/// <summary>
/// <c>tail-bars</c> of an import-audio: the bars its file sounds on after its placement, into the tail of the master, such as a baked reverb that rings past the last bar of the song.
/// They are bars of the take and not of the song.
/// </summary>
public static class TailBars
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "tail-bars";

    /// <summary>The most bars it takes, as the template says.</summary>
    public const int Most = 1000;

    /// <summary>Whether a line of a block is the <c>tail-bars</c> line. It is left out of the identity of a take, as the word came later: the bars of the take say it.</summary>
    /// <param name="type">The block type.</param>
    /// <param name="name">The name of the line.</param>
    /// <returns>True when it is.</returns>
    public static bool IsLine(string type, string name) => name == Parameter && type == "import-audio";

    /// <summary>The bars of a block.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The bars; 0 for every other block, and for one without a placement (its file says how long it is).</returns>
    public static int Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parts.Count > 0 && block.Parameters.LastOrDefault(p => IsLine(block.Type, p.Name)) is { Number: >= 1 and <= Most and double bars } ? (int)bars : 0;
    }
}
