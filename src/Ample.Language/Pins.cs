namespace Ample.Language;

/// <summary>Pins of a block that keep an old behaviour: one rule, so <see cref="Envelopes"/> and <see cref="Rounding"/> read a pin the same way.</summary>
public static class Pins
{
    /// <summary>
    /// Whether a block is pinned at version one, however the version is written: 1, 1.0, 1.0.0 (the parser takes any number of parts for a block pin), 1.00.
    /// The web preview has the same rule (<c>pinnedAtOne</c> in web/lib/dynamics-core.mjs).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>True for a pin at version one.</returns>
    public static bool AtVersionOne(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (block.Class != "pinned") return false;
        string[] parts = block.Version.Split('.');
        return parts.All(p => p.Length > 0 && p.All(char.IsAsciiDigit))
            && int.TryParse(parts[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int major) && major == 1
            && parts.Skip(1).All(p => p.All(c => c == '0'));
    }
}
