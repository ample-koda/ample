using System.Text.Json.Nodes;

namespace Ample.Stairway.Performance;

/// <summary>A layout preset of a deck: the name on the button and the plan it makes for a song.</summary>
/// <param name="Name">The name.</param>
/// <param name="Built">Whether it comes with AMPLE (false: the person saved it).</param>
public sealed record DeckPreset(string Name, bool Built);

/// <summary>
/// The layout presets of a deck (PF9): <c>Quick start</c> (a lane per role, five lanes), <c>DJ minimal</c> (drums, bass and the rest in one lane) and the person's own, saved from a set and
/// applied to another song (a lane keeps the clips whose blocks the other song has). One place for the three, so the deck buttons and the tests read the same.
/// </summary>
public static class DeckPresets
{
    /// <summary>The name of the Quick start preset.</summary>
    public const string QuickName = "Quick start (5 lanes)";

    /// <summary>The name of the DJ minimal preset.</summary>
    public const string MinimalName = "DJ minimal (drums · bass · rest)";

    /// <summary>The key of the saved presets in the project ui-state.</summary>
    public const string StoreKey = "performancePresets";

    /// <summary>The most presets a person saves.</summary>
    public const int MaxSaved = 8;

    /// <summary>The presets on offer: the two that come with AMPLE, then the person's own.</summary>
    /// <param name="saved">The names of the saved presets.</param>
    /// <returns>The presets.</returns>
    public static IReadOnlyList<DeckPreset> All(IEnumerable<string> saved) => [new(QuickName, true), new(MinimalName, true), .. saved.Take(MaxSaved).Select(n => new DeckPreset(n, false))];

    /// <summary>Makes the plan of a preset for a song.</summary>
    /// <param name="preset">The name of the preset.</param>
    /// <param name="blocks">The blocks of the song.</param>
    /// <param name="saved">The set of a saved preset, or null for one of the two that come with AMPLE.</param>
    /// <param name="shuffle">The shuffle number of Quick start.</param>
    /// <returns>The plan.</returns>
    public static QuickPlan Apply(string preset, IReadOnlyList<QuickBlock> blocks, PerformanceLayout? saved = null, int shuffle = 0)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        QuickPlan quick = QuickStart.Make(blocks, shuffle);
        if (saved is not null) return FromSaved(saved, blocks, quick);
        return preset == MinimalName ? Minimal(quick, blocks) : quick;
    }

    // drums and bass keep their lanes; lead, pads and fx are one lane, "Rest" (the first of each, so at most three clips)
    private static QuickPlan Minimal(QuickPlan quick, IReadOnlyList<QuickBlock> blocks)
    {
        PerformanceLayout layout = PerformanceLayout.Empty;
        PerformanceStyle style = PerformanceStyle.Empty;
        foreach (PerformanceRole role in new[] { PerformanceRole.Drums, PerformanceRole.Bass })
        {
            string lane = PerformanceRoles.NameOf(role);
            if (quick.Layout.Lane(lane) is not { } source || source.Clips.Count == 0) continue;
            layout = layout.AddLane(lane).Layout ?? layout;
            layout = layout.WithMode(lane, LaneMode.Loop).WithDeck(lane, 'A');
            foreach (PerformanceClip clip in source.Clips)
            {
                layout = layout.AddClip(lane, clip.Id, clip.Label).Layout ?? layout;
                style = style.WithPad(lane, clip.Id, quick.Style.Of(lane, clip.Id));
            }

            style = style.WithLane(lane, quick.Style.Lanes.GetValueOrDefault(lane));
        }

        const string Rest = "Rest";
        foreach (PerformanceRole role in new[] { PerformanceRole.Lead, PerformanceRole.Pads, PerformanceRole.Fx })
        {
            if (quick.Layout.Lane(PerformanceRoles.NameOf(role)) is not { Clips.Count: > 0 } source) continue;
            if (layout.Lane(Rest) is null) layout = (layout.AddLane(Rest).Layout ?? layout).WithMode(Rest, LaneMode.Loop).WithDeck(Rest, 'B');
            PerformanceClip clip = source.Clips[0];
            layout = layout.AddClip(Rest, clip.Id, clip.Label).Layout ?? layout;
            style = style.WithPad(Rest, clip.Id, quick.Style.Of(source.Name, clip.Id) with
            {
                Tint = "#" + PerformanceRoles.ColorOf(role).ToString("X6",
                System.Globalization.CultureInfo.InvariantCulture)
            });
        }

        style = style.WithLane(Rest, "#B14CFF");
        layout = QuickStart.WithScenes(layout, quick.Sections);
        Dictionary<PerformanceRole, IReadOnlyList<string>> roles = [];
        foreach ((PerformanceRole role, IReadOnlyList<string> names) in quick.Roles) roles[role] = names;
        return new QuickPlan(layout, style, roles, quick.Sections, blocks.Count);
    }

    // a saved set on another song: only the clips whose blocks that song has, a lane that has none left is dropped
    private static QuickPlan FromSaved(PerformanceLayout saved, IReadOnlyList<QuickBlock> blocks, QuickPlan quick)
    {
        HashSet<string> names = [.. blocks.Select(b => b.Name)];
        (PerformanceLayout pruned, _) = saved.Prune(names);
        PerformanceLayout layout = pruned;
        foreach (PerformanceLane lane in pruned.Lanes.Where(l => l.Clips.Count == 0)) layout = layout.RemoveLane(lane.Name);
        if (layout.Lanes.Count == 0) return quick;   // nothing of it fits this song: Quick start instead
        return quick with { Layout = layout, Style = PerformanceStyle.Empty };
    }

    /// <summary>
    /// What a cued song starts with when it comes in: the entries of its first scene, or, for a song that places no blocks on bars (so it has no scenes), the first clip of every lane. A song
    /// that came in with nothing to start was silent (the second song of a DJ change made no sound for that reason).
    /// </summary>
    /// <param name="layout">The set of the cued song.</param>
    /// <returns>The entries to launch on its first bar.</returns>
    public static IReadOnlyList<SceneEntry> OpeningEntries(PerformanceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Scenes.FirstOrDefault() is { Entries.Count: > 0 } first) return first.Entries;
        return [.. layout.Lanes.Where(l => l.Clips.Count > 0).Select(l => new SceneEntry(l.Name, SceneIntent.Start, l.Clips[0].Id))];
    }

    /// <summary>
    /// The scene that is the DROP of a set: the scene named drop, or else the one after the first that starts the most clips more than the scene before it (the biggest jump in energy). Null when the
    /// set has nothing after its opening.
    /// </summary>
    /// <param name="layout">The set of the cued song.</param>
    /// <returns>The entries of that scene, or null.</returns>
    public static IReadOnlyList<SceneEntry>? DropEntries(PerformanceLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Scenes.Count < 2) return null;
        if (layout.Scenes.Skip(1).FirstOrDefault(s => s.Name.Contains("drop", StringComparison.OrdinalIgnoreCase) && s.Entries.Count > 0) is { } named) return named.Entries;
        PerformanceScene? best = null;
        int jump = 0;
        for (int i = 1; i < layout.Scenes.Count; i++)
        {
            int gain = Starts(layout.Scenes[i]) - Starts(layout.Scenes[i - 1]);
            if (gain > jump)
            {
                jump = gain;
                best = layout.Scenes[i];
            }
        }

        return best?.Entries;
    }

    private static int Starts(PerformanceScene scene) => scene.Entries.Count(e => e.Intent == SceneIntent.Start);

    /// <summary>Reads the saved presets of a project: a name and the set of each.</summary>
    /// <param name="node">The value of <see cref="StoreKey"/>, or null.</param>
    /// <returns>The presets by name.</returns>
    public static IReadOnlyDictionary<string, PerformanceLayout> Parse(JsonNode? node)
    {
        Dictionary<string, PerformanceLayout> saved = new(StringComparer.Ordinal);
        if (node is not JsonObject data) return saved;
        foreach ((string name, JsonNode? value) in data)
        {
            string clean = PerformanceLayout.Clean(name);
            if (clean.Length is 0 or > PerformanceLayout.MaxName || saved.Count >= MaxSaved || clean == QuickName || clean == MinimalName) continue;
            PerformanceLayout layout = PerformanceLayout.Parse(value);
            if (layout.Lanes.Count > 0) saved[clean] = layout;
        }

        return saved;
    }

    /// <summary>The saved presets as they are stored.</summary>
    /// <param name="saved">The presets by name.</param>
    /// <returns>The object.</returns>
    public static JsonObject ToJson(IReadOnlyDictionary<string, PerformanceLayout> saved)
    {
        JsonObject data = new();
        foreach ((string name, PerformanceLayout layout) in saved.OrderBy(p => p.Key, StringComparer.Ordinal)) data[name] = layout.ToJson();
        return data;
    }

    /// <summary>Adds (or replaces) a saved preset; refused with the reason when the name is not usable or there are too many.</summary>
    /// <param name="saved">The presets now.</param>
    /// <param name="name">The name.</param>
    /// <param name="layout">The set to keep.</param>
    /// <returns>The new presets, or null and why not.</returns>
    public static (IReadOnlyDictionary<string, PerformanceLayout>? Saved, string? Reason) With(IReadOnlyDictionary<string, PerformanceLayout> saved, string? name, PerformanceLayout layout)
    {
        string clean = PerformanceLayout.Clean(name);
        if (clean.Length == 0) return (null, "A preset needs a name.");
        if (clean.Length > PerformanceLayout.MaxName) return (null, $"A preset name has at most {PerformanceLayout.MaxName} characters.");
        if (clean == QuickName || clean == MinimalName) return (null, "That name is one of the presets that come with AMPLE.");
        if (layout.Lanes.Count == 0) return (null, "The set has no lanes to keep.");
        Dictionary<string, PerformanceLayout> next = new(saved, StringComparer.Ordinal);
        if (!next.ContainsKey(clean) && next.Count >= MaxSaved) return (null, $"At most {MaxSaved} presets are kept: replace one.");
        next[clean] = layout;
        return (next, null);
    }
}
