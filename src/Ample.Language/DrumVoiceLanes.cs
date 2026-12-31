namespace Ample.Language;

/// <summary>The voices a drum-voice block has for its pattern (AMP2109): its own sections, and those of the kit it starts from, as the build reads them.</summary>
public static class DrumVoiceLanes
{
    private const string SynthPrefix = "synth:";

    /// <summary>The names of the voices of a block.</summary>
    /// <param name="block">The drum-voice block.</param>
    /// <param name="blocks">The blocks of the song (<c>kit synth:base</c> names another drum-voice block).</param>
    /// <returns>The names in lower case; null when a file has a say, which only the build reads.</returns>
    public static IReadOnlySet<string>? Of(BlockNode block, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(blocks);
        HashSet<string> voices = new(StringComparer.Ordinal);
        HashSet<BlockNode> seen = [];   // a loop of kits is another diagnostic: here it ends
        for (BlockNode? at = block; at is not null && seen.Add(at);)
        {
            if (at.Parameters.Any(p => p.Name == "file")) return null;
            voices.UnionWith(at.Sections.Where(s => s.Kind == "voice" && s.Label is not null).Select(s => s.Label!.ToLowerInvariant()));
            string kit = Comments.WithoutTrailing(at.Parameters.LastOrDefault(p => p.Name == "kit")?.Value ?? string.Empty).Trim().Trim('"').Trim();
            if (DrumKitCatalog.KitOf(kit) is { } builtIn)
            {
                voices.UnionWith(DrumKitCatalog.Names[builtIn].Voices);
                break;
            }

            string source = kit.StartsWith(SynthPrefix, StringComparison.Ordinal) ? kit[SynthPrefix.Length..].Trim() : kit;
            if (DrumVoiceFile.IsPath(source)) return null;
            // a kit that is not found, or not made of voices, gives none: the build leaves them out or refuses it
            at = source.Length == kit.Length ? null : blocks.FirstOrDefault(b => !b.Skipped && b.Type == "drum-voice" && b.Name == source);
        }

        return voices;
    }
}
