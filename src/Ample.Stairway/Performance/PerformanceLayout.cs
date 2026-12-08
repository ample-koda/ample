using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Stairway.Performance;

/// <summary>How a lane plays its clips (the web's <c>LANE_MODES</c>).</summary>
public enum LaneMode
{
    /// <summary>A bed that loops until it is switched.</summary>
    Loop,

    /// <summary>An accent that plays once.</summary>
    OneShot,

    /// <summary>A sound that lasts as long as its pad is held.</summary>
    Momentary,
}

/// <summary>What a scene does on a lane.</summary>
public enum SceneIntent
{
    /// <summary>The lane goes on as it is.</summary>
    Keep,

    /// <summary>The lane stops.</summary>
    Stop,

    /// <summary>The lane starts a clip.</summary>
    Start,
}

/// <summary>A clip of a lane: the block whose sound it plays (the web's id: a block, <c>chain:block</c>, or <c>pattern:block:name</c>).</summary>
/// <param name="Id">The id.</param>
/// <param name="Label">What the pad says.</param>
public sealed record PerformanceClip(string Id, string Label)
{
    /// <summary>Gets the block the clip plays (a <c>chain:</c> clip plays its block; a pattern clip has none here), or null.</summary>
    public string? Block => Id.StartsWith("pattern:", StringComparison.Ordinal) ? null
        : Id.StartsWith("chain:", StringComparison.Ordinal) ? Id["chain:".Length..] : Id;
}

/// <summary>A lane of a set.</summary>
/// <param name="Name">The name (unique, any case).</param>
/// <param name="Mode">How it plays.</param>
/// <param name="Clips">Its clips.</param>
/// <param name="Mix">The web's lane mix, kept as it was read (the native Studio does not play it yet), or null.</param>
public sealed record PerformanceLane(string Name, LaneMode Mode, IReadOnlyList<PerformanceClip> Clips, JsonNode? Mix = null);

/// <summary>One entry of a scene.</summary>
/// <param name="Lane">The lane.</param>
/// <param name="Intent">Stop or start (keep has no entry).</param>
/// <param name="Clip">The clip it starts, or null.</param>
public sealed record SceneEntry(string Lane, SceneIntent Intent, string? Clip);

/// <summary>A scene: what every lane does on one bar line.</summary>
/// <param name="Id">The id (<c>scene-N</c>; it stays with the scene).</param>
/// <param name="Name">The name.</param>
/// <param name="Entries">The lanes that stop or start; the others keep.</param>
public sealed record PerformanceScene(string Id, string Name, IReadOnlyList<SceneEntry> Entries);

/// <summary>
/// The set of the Performance workspace (L3): lanes of clips and scenes, in the web's JSON (<c>web/lib/performance-layout.mjs</c>, the key
/// <c>performanceLayout</c> of <c>.ample/ui-state.json</c>), so a set made on the web opens here and back. Every change gives a new layout. The deck of a
/// lane is kept apart (<see cref="Decks"/>): the web copies a lane field by field, so a field it does not know would be lost on its next save.
/// </summary>
public sealed record PerformanceLayout(IReadOnlyList<PerformanceLane> Lanes, IReadOnlyList<PerformanceScene> Scenes)
{
    /// <summary>The most lanes a set has.</summary>
    public const int MaxLanes = 16;

    /// <summary>The most clips a lane holds.</summary>
    public const int MaxClipsPerLane = 16;

    /// <summary>The most characters of a name.</summary>
    public const int MaxName = 32;

    /// <summary>The most scenes a set has.</summary>
    public const int MaxScenes = 16;

    /// <summary>Gets the empty set.</summary>
    public static PerformanceLayout Empty { get; } = new([], []);

    /// <summary>Gets the lanes on deck A or B (native only, its own key in the ui-state), by lane name.</summary>
    public IReadOnlyDictionary<string, char> Decks { get; init; } = new Dictionary<string, char>(StringComparer.Ordinal);

    /// <summary>Gets a lane by name, or null.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The lane.</returns>
    public PerformanceLane? Lane(string name) => Lanes.FirstOrDefault(l => l.Name == name);

    /// <summary>A name as the web cleans it: white space folded to single spaces, trimmed.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The name.</returns>
    public static string Clean(string? text) => string.Join(' ', (text ?? string.Empty).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Adds an empty loop lane; null and why when the name is empty, too long, taken (any case) or the set is full.</summary>
    /// <param name="rawName">The name.</param>
    /// <returns>The new layout and the reason it was refused.</returns>
    public (PerformanceLayout? Layout, string? Reason) AddLane(string? rawName)
    {
        string name = Clean(rawName);
        if (name.Length == 0) return (null, "A lane needs a name.");
        if (name.Length > MaxName) return (null, $"A lane name has at most {MaxName} characters.");
        if (Lanes.Any(l => string.Equals(l.Name, name, StringComparison.OrdinalIgnoreCase))) return (null, $"There is a lane named \"{name}\" already.");
        if (Lanes.Count >= MaxLanes) return (null, $"A performance has at most {MaxLanes} lanes.");
        return (this with { Lanes = [.. Lanes, new PerformanceLane(name, LaneMode.Loop, [])] }, null);
    }

    /// <summary>Sets how a lane plays.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="mode">The mode.</param>
    /// <returns>The new layout, or this one when there is no such lane.</returns>
    public PerformanceLayout WithMode(string lane, LaneMode mode) =>
        this with { Lanes = [.. Lanes.Select(l => l.Name == lane ? l with { Mode = mode } : l)] };

    /// <summary>Puts a lane on deck A or B, or on none (any other character).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="deck">'A', 'B', or anything else for none.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout WithDeck(string lane, char deck)
    {
        Dictionary<string, char> next = new(Decks, StringComparer.Ordinal);
        if (deck is 'A' or 'B' && Lane(lane) is not null) next[lane] = deck;
        else next.Remove(lane);
        return this with { Decks = next };
    }

    /// <summary>Adds a clip to a lane; null and why when the lane is not there, the id is empty, the clip is on the lane already or it is full.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="id">The clip id (a block).</param>
    /// <param name="label">The label (the id when empty).</param>
    /// <returns>The new layout and the reason it was refused.</returns>
    public (PerformanceLayout? Layout, string? Reason) AddClip(string lane, string? id, string? label)
    {
        if (Lane(lane) is not { } found) return (null, $"There is no lane \"{lane}\".");
        string clip = Clean(id);
        if (clip.Length == 0) return (null, "A clip needs a block.");
        string shown = Clean(label) is { Length: > 0 } l ? l : clip;
        if (found.Clips.Any(c => c.Id == clip)) return (null, $"\"{shown}\" is on this lane already.");
        if (found.Clips.Count >= MaxClipsPerLane) return (null, $"A lane holds at most {MaxClipsPerLane} clips.");
        PerformanceLane next = found with { Clips = [.. found.Clips, new PerformanceClip(clip, shown)] };
        return (this with { Lanes = [.. Lanes.Select(x => x.Name == lane ? next : x)] }, null);
    }

    /// <summary>Takes a clip off a lane (and out of the scenes that start it).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="id">The clip.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout RemoveClip(string lane, string id) =>
        (this with { Lanes = [.. Lanes.Select(l => l.Name == lane ? l with { Clips = [.. l.Clips.Where(c => c.Id != id)] } : l)] }).CleanScenes();

    /// <summary>Takes a lane away (and its entries of every scene, and its deck).</summary>
    /// <param name="lane">The lane.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout RemoveLane(string lane) => (this with { Lanes = [.. Lanes.Where(l => l.Name != lane)] }).WithDeck(lane, ' ').CleanScenes();

    /// <summary>Adds a scene without entries; its id is the wanted one when that is a free <c>scene-N</c>, else the first free one.</summary>
    /// <param name="rawName">The name.</param>
    /// <param name="wantedId">The id it had (a set read back), or null.</param>
    /// <returns>The new layout and the reason it was refused.</returns>
    public (PerformanceLayout? Layout, string? Reason) AddScene(string? rawName, string? wantedId = null)
    {
        string name = Clean(rawName);
        if (name.Length == 0) return (null, "A scene needs a name.");
        if (name.Length > MaxName) return (null, $"A scene name has at most {MaxName} characters.");
        if (Scenes.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))) return (null, $"There is a scene named \"{name}\" already.");
        if (Scenes.Count >= MaxScenes) return (null, $"A performance has at most {MaxScenes} scenes.");
        string? id = IsSceneId(wantedId) && Scenes.All(s => s.Id != wantedId) ? wantedId : null;
        for (int n = 1; id is null; n++)
        {
            string candidate = "scene-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (Scenes.All(s => s.Id != candidate)) id = candidate;
        }

        return (this with { Scenes = [.. Scenes, new PerformanceScene(id, name, [])] }, null);
    }

    /// <summary>Takes a scene away.</summary>
    /// <param name="id">The scene.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout RemoveScene(string id) => this with { Scenes = [.. Scenes.Where(s => s.Id != id)] };

    /// <summary>Sets what a scene does on a lane; a lane, scene or clip that is not there leaves the layout as it was.</summary>
    /// <param name="sceneId">The scene.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="intent">Keep, stop or start.</param>
    /// <param name="clip">The clip it starts.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout WithSceneEntry(string sceneId, string lane, SceneIntent intent, string? clip = null)
    {
        if (Lane(lane) is not { } found || Scenes.All(s => s.Id != sceneId)) return this;
        if (intent == SceneIntent.Start && found.Clips.All(c => c.Id != clip)) return this;
        List<PerformanceScene> scenes = [];
        foreach (PerformanceScene s in Scenes)
        {
            if (s.Id != sceneId)
            {
                scenes.Add(s);
                continue;
            }

            List<SceneEntry> entries = [.. s.Entries.Where(e => e.Lane != lane)];
            if (intent != SceneIntent.Keep) entries.Add(new SceneEntry(lane, intent, intent == SceneIntent.Start ? clip : null));
            scenes.Add(s with { Entries = entries });
        }

        return this with { Scenes = scenes };
    }

    /// <summary>Drops the clips whose block is gone from the song; says which (lane, clip).</summary>
    /// <param name="blocks">The blocks of the song.</param>
    /// <returns>The new layout and what was dropped.</returns>
    public (PerformanceLayout Layout, IReadOnlyList<(string Lane, string Clip)> Dropped) Prune(IReadOnlySet<string> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        List<(string, string)> dropped = [];
        List<PerformanceLane> lanes = [];
        foreach (PerformanceLane l in Lanes)
        {
            List<PerformanceClip> kept = [];
            foreach (PerformanceClip c in l.Clips)
            {
                string? block = c.Block ?? (c.Id.Split(':') is [_, var b, ..] ? b : null);
                if (block is not null && blocks.Contains(block)) kept.Add(c);
                else dropped.Add((l.Name, c.Id));
            }

            lanes.Add(l with { Clips = kept });
        }

        return ((this with { Lanes = lanes }).CleanScenes(), dropped);
    }

    /// <summary>Gives a clip another label (the name its pad shows); the set of the web keeps it as the clip label.</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="id">The clip.</param>
    /// <param name="label">The new label (cleaned; an empty or too long one leaves the layout as it was).</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout WithLabel(string lane, string id, string? label)
    {
        string text = Clean(label);
        if (text.Length == 0 || text.Length > MaxName) return this;
        return this with { Lanes = [.. Lanes.Select(l => l.Name != lane ? l : l with { Clips = [.. l.Clips.Select(c => c.Id == id ? c with { Label = text } : c)] })] };
    }

    /// <summary>Moves a clip inside its lane or to another lane (PF7; also while it plays: the clip keeps its id, so a scene that starts it still does).</summary>
    /// <param name="fromLane">The lane it is on.</param>
    /// <param name="id">The clip.</param>
    /// <param name="toLane">The lane it goes to (the same lane: it only changes place).</param>
    /// <param name="index">The place in that lane (0 is first); a number past the end puts it last.</param>
    /// <returns>The new layout and the reason it was refused (the lane is full, or has the clip already).</returns>
    public (PerformanceLayout? Layout, string? Reason) MoveClip(string fromLane, string id, string toLane, int index)
    {
        if (Lane(fromLane) is not { } from || from.Clips.FirstOrDefault(c => c.Id == id) is not { } clip) return (null, $"There is no clip \"{id}\" on \"{fromLane}\".");
        if (Lane(toLane) is not { } to) return (null, $"There is no lane \"{toLane}\".");
        if (fromLane != toLane && to.Clips.Any(c => c.Id == id)) return (null, $"\"{clip.Label}\" is on {toLane} already.");
        if (fromLane != toLane && to.Clips.Count >= MaxClipsPerLane) return (null, $"A lane holds at most {MaxClipsPerLane} clips.");
        List<PerformanceClip> source = [.. from.Clips.Where(c => c.Id != id)];
        List<PerformanceClip> target = fromLane == toLane ? source : [.. to.Clips];
        target.Insert(Math.Clamp(index, 0, target.Count), clip);
        PerformanceLayout moved = this with
        {
            Lanes = [.. Lanes.Select(l => l.Name == fromLane && fromLane != toLane ? l with { Clips = source } : l.Name == toLane ? l with { Clips = target } : l)],
        };
        // a scene that started the clip on the lane it left starts it on the lane it came to
        if (fromLane != toLane)
        {
            moved = moved with
            {
                Scenes = [.. moved.Scenes.Select(s => s with
                {
                    Entries = [.. s.Entries.Select(e => e.Lane == fromLane && e.Intent == SceneIntent.Start && e.Clip == id ? e with { Lane = toLane } : e)
                        .GroupBy(e => e.Lane).Select(g => g.Last())],
                })],
            };
        }

        return (moved.CleanScenes(), null);
    }

    /// <summary>Moves a lane to another place in the set (0 is the first column).</summary>
    /// <param name="lane">The lane.</param>
    /// <param name="index">The place.</param>
    /// <returns>The new layout.</returns>
    public PerformanceLayout MoveLane(string lane, int index)
    {
        if (Lane(lane) is not { } found) return this;
        List<PerformanceLane> rest = [.. Lanes.Where(l => l.Name != lane)];
        rest.Insert(Math.Clamp(index, 0, rest.Count), found);
        return this with { Lanes = rest };
    }

    private static bool IsSceneId(string? id) =>
        id is { Length: > 6 } && id.StartsWith("scene-", StringComparison.Ordinal) && id[6..].All(char.IsAsciiDigit);

    private PerformanceLayout CleanScenes() => this with
    {
        Scenes = [.. Scenes.Select(s => s with
        {
            Entries = [.. s.Entries.Where(e => Lane(e.Lane) is { } l && (e.Intent != SceneIntent.Start || l.Clips.Any(c => c.Id == e.Clip)))],
        })],
    };

    /// <summary>Reads a stored set (the web's object); anything wrong gives the empty set, never an error. Entries that break a rule are left out.</summary>
    /// <param name="node">The <c>performanceLayout</c> value, or null.</param>
    /// <param name="decks">The <c>performanceDecks</c> value (lane name to "A" or "B"), or null.</param>
    /// <returns>The set.</returns>
    public static PerformanceLayout Parse(JsonNode? node, JsonNode? decks = null)
    {
        PerformanceLayout layout = Empty;
        if (node is not JsonObject data || data["lanes"] is not JsonArray lanes) return layout;
        foreach (JsonNode? laneNode in lanes)
        {
            if (laneNode is not JsonObject lane || layout.AddLane(Text(lane["name"])) is not { Layout: { } added }) continue;
            string name = Clean(Text(lane["name"]));
            layout = added.WithMode(name, ModeOf(Text(lane["mode"])));
            if (lane["mix"] is JsonObject mix) layout = layout with { Lanes = [.. layout.Lanes.Select(l => l.Name == name ? l with { Mix = mix.DeepClone() } : l)] };
            if (lane["clips"] is not JsonArray clips) continue;
            foreach (JsonNode? clipNode in clips)
            {
                if (clipNode is JsonObject clip && layout.AddClip(name, Text(clip["id"]), Text(clip["label"])) is { Layout: { } withClip }) layout = withClip;
            }
        }

        foreach (JsonNode? sceneNode in data["scenes"] as JsonArray ?? new JsonArray())
        {
            if (sceneNode is not JsonObject scene || layout.AddScene(Text(scene["name"]), Text(scene["id"])) is not { Layout: { } added }) continue;
            layout = added;
            string id = layout.Scenes[^1].Id;
            foreach (JsonNode? entryNode in scene["lanes"] as JsonArray ?? new JsonArray())
            {
                if (entryNode is not JsonObject entry) continue;
                SceneIntent? intent = Text(entry["intent"]) switch { "keep" => SceneIntent.Keep, "stop" => SceneIntent.Stop, "start" => SceneIntent.Start, _ => null };
                if (intent is { } i) layout = layout.WithSceneEntry(id, Text(entry["lane"]), i, Text(entry["clip"]));
            }
        }

        if (decks is JsonObject map)
        {
            foreach ((string lane, JsonNode? value) in map) layout = layout.WithDeck(lane, Text(value) is "A" ? 'A' : Text(value) is "B" ? 'B' : ' ');
        }

        return layout;
    }

    /// <summary>The set as the web stores it (<c>{ version: 1, lanes, scenes }</c>), with the mix of a lane as it was read.</summary>
    /// <returns>The object.</returns>
    public JsonObject ToJson()
    {
        JsonArray lanes = new();
        foreach (PerformanceLane l in Lanes)
        {
            JsonObject lane = new() { ["name"] = l.Name, ["mode"] = ModeText(l.Mode) };
            if (l.Mix is not null) lane["mix"] = l.Mix.DeepClone();
            JsonArray clips = new();
            foreach (PerformanceClip c in l.Clips) clips.Add(new JsonObject { ["id"] = c.Id, ["label"] = c.Label });
            lane["clips"] = clips;
            lanes.Add(lane);
        }

        JsonArray scenes = new();
        foreach (PerformanceScene s in Scenes)
        {
            JsonArray entries = new();
            foreach (SceneEntry e in s.Entries)
            {
                JsonObject entry = new() { ["lane"] = e.Lane, ["intent"] = e.Intent == SceneIntent.Stop ? "stop" : "start" };
                if (e.Intent == SceneIntent.Start) entry["clip"] = e.Clip;
                entries.Add(entry);
            }

            scenes.Add(new JsonObject { ["id"] = s.Id, ["name"] = s.Name, ["lanes"] = entries });
        }

        return new JsonObject { ["version"] = 1, ["lanes"] = lanes, ["scenes"] = scenes };
    }

    /// <summary>The decks as their own ui-state value (lane name to "A" or "B").</summary>
    /// <returns>The object.</returns>
    public JsonObject DecksJson()
    {
        JsonObject map = new();
        foreach ((string lane, char deck) in Decks.OrderBy(d => d.Key, StringComparer.Ordinal)) map[lane] = deck.ToString();
        return map;
    }

    /// <summary>The lane mode the web writes.</summary>
    /// <param name="mode">The mode.</param>
    /// <returns>The text.</returns>
    public static string ModeText(LaneMode mode) => mode switch { LaneMode.OneShot => "oneshot", LaneMode.Momentary => "momentary", _ => "loop" };

    private static LaneMode ModeOf(string text) => text switch { "oneshot" => LaneMode.OneShot, "momentary" => LaneMode.Momentary, _ => LaneMode.Loop };

    private static string Text(JsonNode? node) =>
        node is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : string.Empty;
}
