namespace Ample.Language;

/// <summary>
/// The output limit of the delay-llama (one rule for the build, Pulse, the live voices and the migration): <c>limit clean</c> (ample 3) turns the voice down for a
/// moment when a peak would pass -0.5 dBFS, so the waveform keeps its shape; <c>limit ample-legacy-v0.2.2</c> is the soft knee of ample 1 and 2 (from 0.8, tanh),
/// which bends the peaks. A block that says nothing plays the reading of its version: the knee before ample 3, clean from ample 3 on.
/// </summary>
public static class LlamaLimit
{
    /// <summary>The word of the clean limit (the default from ample 3 on).</summary>
    public const string Clean = "clean";

    /// <summary>The word of the soft knee of ample 1 and 2 (0.2.2 is the last release that played it).</summary>
    public const string Legacy = "ample-legacy-v0.2.2";

    /// <summary>The version from which a delay-llama without a limit line plays <see cref="Clean"/>.</summary>
    public const int CleanSince = 3;

    /// <summary>The block types the limit belongs to.</summary>
    public static readonly IReadOnlySet<string> Types = new HashSet<string>(StringComparer.Ordinal) { "delay-llama" };

    /// <summary>
    /// Whether a delay-llama plays the soft knee: the block's own <c>limit</c> line decides, else its version (<see cref="AmpleVersions.OfBlock"/>).
    /// Read from the block's own parameters, never through a reader that fills in the template default (the default is the ample 3 word).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="songVersion">The version of the song.</param>
    public static bool IsLegacy(BlockNode block, int songVersion)
    {
        ArgumentNullException.ThrowIfNull(block);
        string? written = block.Parameters.LastOrDefault(p => p.Name == "limit")?.Value;
        return IsLegacy(written, AmpleVersions.OfBlock(block, songVersion));
    }

    /// <summary>Whether a limit word (null or empty when not written) plays the soft knee in a block of <paramref name="blockVersion"/>.</summary>
    /// <param name="written">The value of the limit line as written, or null.</param>
    /// <param name="blockVersion">The version the block is read as.</param>
    public static bool IsLegacy(string? written, int blockVersion)
    {
        string word = Comments.WithoutTrailing(written ?? string.Empty).Trim().Trim('"').Trim();
        return word.Length > 0 ? word == Legacy : blockVersion < CleanSince;
    }

    /// <summary>The step from ample 2: a delay-llama that says nothing gets the knee it played, written (every such block: whether the knee bends a peak is only known by rendering).</summary>
    /// <param name="block">The block.</param>
    public static BlockNode KeepKnee(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        // also a block switched off: switched on again later, it keeps the reading of its song
        if (!Types.Contains(block.Type) || block.Parameters.Any(p => p.Name == "limit")) return block;
        return AmpleVersions.WithParameters(block, [.. block.Parameters, new Parameter("limit", Legacy, block.Line)]);
    }
}
