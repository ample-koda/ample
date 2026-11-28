namespace Ample.Language;

/// <summary>
/// How the level follower of a compressor, gate or de-esser counts (version 1.1 of these blocks). <c>precise</c> lets go completely. <c>legacy</c> is version 1.0: whole
/// 16-bit steps, so a small step is lost and the follower stays above the sound (a long release holds a compression, a gate never closes).
/// </summary>
public static class Envelopes
{
    /// <summary>
    /// The one rule for every renderer: a written <c>envelope</c> line wins; a block pinned at 1.0 keeps the old behaviour; everything else is precise. Keeping 1.0 is
    /// support that can end per block and version; a version that is no longer reproduced must then get a warning.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns><c>legacy</c> or <c>precise</c>.</returns>
    public static string Of(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "envelope")?.Value.Trim().Trim('"');
        if (written is { Length: > 0 })
        {
            return written is "legacy" or "precise"
                ? written
                : throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"{block.Type} {block.Name}: envelope is precise or legacy, not '{written}'.");
        }
        return block.Class == "pinned" && AtVersionOne(block.Version) ? "legacy" : "precise";
    }

    // version one however it is written: 1, 1.0, 1.0.0 (the parser takes any number of parts for a block pin), 1.00
    private static bool AtVersionOne(string version)
    {
        string[] parts = version.Split('.');
        return parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))
            && int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int major) && major == 1
            && parts.Skip(1).All(p => p.All(c => c == '0'));
    }
}
