using System.Globalization;

namespace Ample.Stairway.Performance;

/// <summary>A block of the song as Quick start sees it (PF5): its name and type, where it is placed, and the range of its notes when they are known.</summary>
/// <param name="Name">The block name.</param>
/// <param name="Type">The block type.</param>
/// <param name="Parts">The bars it is placed on (first bar, length in bars).</param>
/// <param name="Lowest">The lowest MIDI note, or null.</param>
/// <param name="Highest">The highest MIDI note, or null.</param>
public sealed record QuickBlock(string Name, string Type, IReadOnlyList<(int At, int Length)> Parts, int? Lowest = null, int? Highest = null);

/// <summary>A stretch of the song the set offers as a scene.</summary>
/// <param name="Name">Its name.</param>
/// <param name="FirstBar">Its first bar (1-based).</param>
/// <param name="LastBar">Its last bar.</param>
/// <param name="Blocks">The blocks that play in it.</param>
public sealed record QuickSection(string Name, int FirstBar, int LastBar, IReadOnlyList<string> Blocks);

/// <summary>What Quick start made: the set, its look, the picks per role and the sections.</summary>
/// <param name="Layout">The set (lanes with their clips, decks, scenes).</param>
/// <param name="Style">The look: the colour of every lane and an icon per pad from its role.</param>
/// <param name="Roles">The blocks picked per role.</param>
/// <param name="Sections">The sections the scenes come from.</param>
/// <param name="BlockCount">How many blocks the song has.</param>
public sealed record QuickPlan(
    PerformanceLayout Layout, PerformanceStyle Style, IReadOnlyDictionary<PerformanceRole, IReadOnlyList<string>> Roles, IReadOnlyList<QuickSection> Sections, int BlockCount);

/// <summary>
/// Quick start (PF5): reads the blocks of a song and makes a playable set at once: a lane per role with the blocks picked for it, decks (drums and bass on A, the rest on B so the
/// crossfader works), a scene per section of the song, the colours and the icons of the roles. Pure: the song file is never changed; the set is new. Shuffle picks other blocks.
/// </summary>
public static class QuickStart
{
    /// <summary>The most pads picked for a role (the mockup shows four for the drums, three for the others).</summary>
    public const int PerRole = 4;

    /// <summary>The most scenes made from the sections.</summary>
    public const int MaxSections = 8;

    /// <summary>Reads the song and makes the set.</summary>
    /// <param name="blocks">The blocks of the song, in the order of the song.</param>
    /// <param name="shuffle">0 for the first pick; another number picks other blocks of a role that has more than it shows.</param>
    /// <returns>The plan.</returns>
    public static QuickPlan Make(IReadOnlyList<QuickBlock> blocks, int shuffle = 0)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        Dictionary<PerformanceRole, List<QuickBlock>> byRole = [];
        foreach (QuickBlock b in blocks)
        {
            if (PerformanceRoles.Guess(b.Name, b.Type, b.Lowest, b.Highest) is not { } role) continue;
            if (!byRole.TryGetValue(role, out List<QuickBlock>? list)) byRole[role] = list = [];
            list.Add(b);
        }

        Dictionary<PerformanceRole, IReadOnlyList<string>> picked = [];
        foreach ((PerformanceRole role, List<QuickBlock> list) in byRole)
        {
            // the blocks that are placed in the song first (they are the ones the music uses), then the others; a shuffle turns the list round
            List<QuickBlock> ordered = [.. list.OrderByDescending(b => b.Parts.Count > 0 ? 1 : 0)];
            int turn = ordered.Count > PerRole ? Math.Abs(shuffle) % ordered.Count : 0;
            picked[role] = [.. ordered.Skip(turn).Concat(ordered.Take(turn)).Take(PerRole).Select(b => b.Name)];
        }

        PerformanceLayout layout = PerformanceLayout.Empty;
        PerformanceStyle style = PerformanceStyle.Empty;
        foreach (PerformanceRole role in PerformanceRoles.All)
        {
            if (!picked.TryGetValue(role, out IReadOnlyList<string>? names) || names.Count == 0) continue;
            string lane = PerformanceRoles.NameOf(role);
            layout = layout.AddLane(lane).Layout ?? layout;
            layout = layout.WithMode(lane, role == PerformanceRole.Fx ? LaneMode.OneShot : LaneMode.Loop).WithDeck(lane, PerformanceRoles.DeckOf(role));
            foreach (string block in names)
            {
                layout = layout.AddClip(lane, block, Humanize(block)).Layout ?? layout;
                style = style.WithPad(lane, block, new PadStyle(Icon: PerformanceRoles.IconOf(role)));
            }

            style = style.WithLane(lane, "#" + PerformanceRoles.ColorOf(role).ToString("X6", CultureInfo.InvariantCulture));
        }

        IReadOnlyList<QuickSection> sections = Sections(blocks, picked);
        layout = WithScenes(layout, sections);
        return new QuickPlan(layout, style, picked, sections, blocks.Count);
    }

    /// <summary>Adds a scene per section to a set: each lane starts the first of its clips that plays in the section, or stops when none does.</summary>
    /// <param name="layout">The set (its lanes and clips).</param>
    /// <param name="sections">The sections.</param>
    /// <returns>The set with the scenes.</returns>
    public static PerformanceLayout WithScenes(PerformanceLayout layout, IReadOnlyList<QuickSection> sections)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(sections);
        foreach (QuickSection section in sections)
        {
            (PerformanceLayout? withScene, _) = layout.AddScene(section.Name);
            if (withScene is null) break;
            layout = withScene;
            string id = layout.Scenes[^1].Id;
            foreach (PerformanceLane lane in layout.Lanes)
            {
                string? clip = lane.Clips.FirstOrDefault(c => section.Blocks.Contains(c.Id, StringComparer.Ordinal))?.Id;
                layout = clip is null ? layout.WithSceneEntry(id, lane.Name, SceneIntent.Stop) : layout.WithSceneEntry(id, lane.Name, SceneIntent.Start, clip);
            }
        }

        return layout;
    }

    // a block's parts start where its first note sounds (a part that ends before it is left out)
    private static QuickBlock Trimmed(QuickBlock block, Func<string, int?>? firstNote)
    {
        if (firstNote?.Invoke(block.Name) is not { } first) return block;
        List<(int At, int Length)> parts = [];
        foreach ((int at, int length) in block.Parts)
        {
            int last = at + Math.Max(1, length) - 1;
            if (last < first) continue;
            int from = Math.Max(at, first);
            parts.Add((from, last - from + 1));
        }

        return block with { Parts = parts };
    }

    /// <summary>A block name as a pad caption: hyphens and underscores become spaces and the first letter is a capital (<c>kick-loop</c> gives <c>Kick loop</c>).</summary>
    /// <param name="block">The block name.</param>
    /// <returns>The caption (at most <see cref="PerformanceLayout.MaxName"/> characters).</returns>
    public static string Humanize(string block)
    {
        string text = PerformanceLayout.Clean((block ?? string.Empty).Replace('-', ' ').Replace('_', ' ').Replace('/', ' '));
        if (text.Length == 0) return block ?? string.Empty;
        text = char.ToUpperInvariant(text[0]) + text[1..];
        return text.Length > PerformanceLayout.MaxName ? text[..PerformanceLayout.MaxName] : text;
    }

    /// <summary>The sections of the song: the stretches between the bars where a placed block starts or ends, neighbours that play the same blocks joined, at most <see cref="MaxSections"/>.</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="picked">The blocks that are on the set (only these decide a section).</param>
    /// <returns>The sections in order, named Intro, parts, Outro.</returns>
    public static IReadOnlyList<QuickSection> Sections(IReadOnlyList<QuickBlock> blocks, IReadOnlyDictionary<PerformanceRole, IReadOnlyList<string>> picked) => Sections(blocks, picked, null);

    /// <summary>
    /// The sections of the song with the first note of each block taken into account: a block that is placed from bar 1 for 300 bars but whose notes begin at bar 17 is part of the song
    /// from bar 17.
    /// </summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="picked">The blocks that are on the set.</param>
    /// <param name="firstNote">The bar the first note of a block sounds on, or null when it is not known.</param>
    /// <returns>The sections in order.</returns>
    public static IReadOnlyList<QuickSection> Sections(
        IReadOnlyList<QuickBlock> blocks, IReadOnlyDictionary<PerformanceRole, IReadOnlyList<string>> picked, Func<string, int?>? firstNote)
    {
        HashSet<string> on = [.. picked.Values.SelectMany(v => v)];
        List<QuickBlock> placed = [.. blocks.Where(b => on.Contains(b.Name) && b.Parts.Count > 0).Select(b => Trimmed(b, firstNote))
            .Where(b => b.Parts.Count > 0)];
        if (placed.Count == 0) return [];
        SortedSet<int> edges = [];
        foreach ((int at, int length) in placed.SelectMany(b => b.Parts))
        {
            edges.Add(Math.Max(1, at));
            edges.Add(Math.Max(1, at) + Math.Max(1, length));
        }

        List<int> marks = [.. edges];
        List<QuickSection> raw = [];
        for (int i = 0; i + 1 < marks.Count; i++)
        {
            int from = marks[i], to = marks[i + 1] - 1;
            string[] playing = [.. placed.Where(b => b.Parts.Any(p => p.At <= to && p.At + Math.Max(1, p.Length) - 1 >= from)).Select(b => b.Name).Order(StringComparer.Ordinal)];
            if (playing.Length == 0) continue;
            if (raw.Count > 0 && raw[^1].Blocks.SequenceEqual(playing) && raw[^1].LastBar + 1 == from) raw[^1] = raw[^1] with { LastBar = to };
            else raw.Add(new QuickSection(string.Empty, from, to, playing));
        }

        while (raw.Count > MaxSections)
        {
            // the shortest section joins its shorter neighbour: it keeps the blocks of both
            int shortest = Enumerable.Range(0, raw.Count).OrderBy(i => raw[i].LastBar - raw[i].FirstBar).First();
            int with = shortest == 0 ? 1 : shortest == raw.Count - 1 ? shortest - 1
                : raw[shortest - 1].LastBar - raw[shortest - 1].FirstBar <= raw[shortest + 1].LastBar - raw[shortest + 1].FirstBar ? shortest - 1 : shortest + 1;
            int a = Math.Min(shortest, with), b = Math.Max(shortest, with);
            raw[a] = new QuickSection(string.Empty, raw[a].FirstBar, raw[b].LastBar, [.. raw[a].Blocks.Union(raw[b].Blocks).Order(StringComparer.Ordinal)]);
            raw.RemoveAt(b);
        }

        List<QuickSection> named = [];
        for (int i = 0; i < raw.Count; i++)
        {
            string name = i == 0 ? "Intro" : i == raw.Count - 1 && raw.Count > 2 ? "Outro" : "Part " + (i + 1).ToString(CultureInfo.InvariantCulture);
            named.Add(raw[i] with { Name = name });
        }

        return named;
    }
}
