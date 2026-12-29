namespace Ample.Language;

/// <summary>
/// The length of a block that says none (no placement, no <c>bars</c>). Up to ample 3 a midi-clip, a drums block and a send behind a bus were 8 bars long whatever they held, so notes, a drum
/// <c>song</c> and a whole mix after bar 8 were dropped without a word. From ample 4 on such a block is as long as what it holds when that is more than 8 bars
/// (<c>open-length content</c>, the default); <c>open-length ample-legacy-v0.3.2</c> keeps the 8 bars. An instance of a notes component is a midi-clip here.
/// </summary>
public static class OpenLength
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "open-length";

    /// <summary>The word for a block as long as what it holds (the default from ample 4 on).</summary>
    public const string Content = "content";

    /// <summary>The word that keeps the 8 bars of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing is as long as what it holds.</summary>
    public const int FollowsFrom = 4;

    /// <summary>The bars of a block that says no length and holds nothing longer.</summary>
    public const int Default = 8;

    /// <summary>The rule. The bars of a take say it, so no take is named after it.</summary>
    public static readonly SoundWord Word = new(Parameter, Content, Legacy, FollowsFrom,
        new HashSet<string>(StringComparer.Ordinal) { "midi-clip", "drums", "send" }, block => IsOpen(block) && (block.Type == "send" || block.ContentBars > Default))
    {
        NamesTheTake = false,
        DiffersInSong = (block, song) => block.Type != "send" || HearsTheSong(block, song.Blocks),
    };

    /// <summary>Whether a block has neither a placement nor <c>bars</c>.</summary>
    /// <param name="block">The block.</param>
    /// <returns>True when it has none.</returns>
    public static bool IsOpen(BlockNode block)
    {
        ArgumentNullException.ThrowIfNull(block);
        return block.Parts.Count == 0 && !block.Parameters.Any(p => p.Name == "bars");
    }

    /// <summary>Whether one of the inputs of a send is on the time of the song: a bus, a mixer, or an effect behind one. Such a sound lasts as long as the song.</summary>
    /// <param name="send">The send.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>True when one is.</returns>
    public static bool HearsTheSong(BlockNode send, IReadOnlyList<BlockNode> blocks)
    {
        ArgumentNullException.ThrowIfNull(send);
        ArgumentNullException.ThrowIfNull(blocks);
        return send.Froms.Any(f => !f.Disabled && blocks.FirstOrDefault(b => b.Name == f.Block) is { } source && EffectWindow.IsArranged(source, blocks, []));
    }

    /// <summary>The bars of the <c>song</c> line of a drums block (<c>verse*4 fill chorus*8</c>): 0 without one, or when it cannot be read (the build says why).</summary>
    /// <param name="drums">The block.</param>
    /// <returns>The bars.</returns>
    public static int SongLineBars(BlockNode drums)
    {
        ArgumentNullException.ThrowIfNull(drums);
        string text = Comments.WithoutTrailing(drums.Parameters.LastOrDefault(p => p.Name == "song")?.Value ?? string.Empty).Trim().Trim('"');
        long bars = 0;
        foreach (string section in text.Split([' ', '\t', ','], StringSplitOptions.RemoveEmptyEntries))
        {
            int star = section.IndexOf('*', StringComparison.Ordinal), times = 1;
            if (star >= 0 && !int.TryParse(section[(star + 1)..], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out times)) return 0;
            bars += times;
        }

        return bars > 10_000 ? 0 : (int)bars;   // the most a drum song may hold (DrumSong)
    }
}
