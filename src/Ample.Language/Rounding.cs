namespace Ample.Language;

/// <summary>
/// How the filters of an eq, filter or reverb count (version 1.1 of these blocks). <c>precise</c> carries extra bits, so silence ends in silence. <c>legacy</c> is
/// version 1.0: whole 16-bit steps that round down, so the filter stops short of its input and leaves a constant offset behind.
/// </summary>
public static class Rounding
{
    /// <summary>The extra bits of precise.</summary>
    public const int Precise = 16;

    /// <summary>
    /// The one rule for every renderer: a written <c>rounding</c> line wins; a block pinned at 1.0 keeps the old behaviour; everything else is precise.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns><c>legacy</c> or <c>precise</c>.</returns>
    public static string Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "rounding")?.Value.Trim().Trim('"');
        if (written is { Length: > 0 })
        {
            return written is "legacy" or "precise"
                ? written
                : throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"{block.Type} {block.Name}: rounding is precise or legacy, not '{written}'.");
        }

        return Pins.AtVersionOne(block) ? "legacy" : "precise";
    }

    /// <summary>The extra bits a block's filters carry: 0 for legacy.</summary>
    /// <param name="block">The block.</param>
    /// <returns>The number of bits.</returns>
    public static int Bits(BlockNode block) => Of(block) == "legacy" ? 0 : Precise;
}
