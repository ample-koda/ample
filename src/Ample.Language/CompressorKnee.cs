namespace Ample.Language;

/// <summary>
/// The knee of a compressor 1.x that writes none: mode nectar then has its measured knee of 5.5 dB, every other mode a hard one. The template's default (0 dB)
/// cannot say which it is, so a reader of a block's values gives an empty text for it.
/// </summary>
public static class CompressorKnee
{
    /// <summary>Whether <paramref name="name"/> is the knee of a compressor that writes no knee.</summary>
    /// <param name="block">The block.</param>
    /// <param name="name">The parameter that is read.</param>
    /// <returns>True when the reader gives an empty text.</returns>
    public static bool NotWritten(BlockNode block, string name)
    {
        ArgumentNullException.ThrowIfNull(block);
        return name == "knee" && block.Type == "compressor" && !block.Parameters.Any(p => p.Name == "knee");
    }
}
