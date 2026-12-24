using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ample.Language;

/// <summary>A block that can go into a new group, with its place on the board (null: it has none).</summary>
/// <param name="Name">The block.</param>
/// <param name="X">The left edge.</param>
/// <param name="Y">The top edge.</param>
public sealed record PlacedBlock(string Name, double? X = null, double? Y = null);

/// <summary>A card that was moved: the card of a group, or inside a group its inputs card (<c>in</c>) or its outputs card (<c>out</c>).</summary>
/// <param name="Group">The group.</param>
/// <param name="Side"><c>in</c>, <c>out</c>, or null for the card of the group itself.</param>
/// <param name="X">The new left edge.</param>
/// <param name="Y">The new top edge.</param>
public sealed record MovedCard(string Group, string? Side, double X, double Y);

/// <summary>The edits of the groups of blocks. Only the lines of the group that changes change (<see cref="ViewGroupLines"/>); what an edit does not know stays in it.</summary>
public static partial class ViewEdits
{
    /// <summary>The longest title of a group.</summary>
    public const int MaxTitle = 60;

    /// <summary>The field of the view block that keeps the collapsed ports of a card.</summary>
    public const string CollapsedPortsField = "collapsedPorts";

    private const string GroupGone = "That group no longer exists.";

    private static IEnumerable<KeyValuePair<string, SongEditRule>> GroupRules =>
    [
        new("view.group", (text, op, _) => Group(text, PlacedOf(op), op.TextOrNull("title"))),
        new("view.ungroup", (text, op, _) => Ungroup(text, op.Text("group"))),
        new("view.rename-group", (text, op, _) => RenameGroup(text, op.Text("group"), op.Text("title"))),
        new("view.expand", (text, op, _) => Expand(text, op.Text("group"), op.Flag("on"))),
        new("view.collapse-ports", (text, op, _) => CollapsePorts(text, op.Text("group"), op.Flag("on"))),
        new("view.place", (text, op, c) => op.Has("blocks") || op.Has("cards")
            ? Place(text, c.Parse, PlacesOf(op), CardsOf(op))
            : throw new SongEditFieldException("blocks", "a list (or give cards)")),
        new("view.regroup", (text, op, _) => Regroup(text, op.Texts("blocks"), op.TextOrNull("group"), op.TextOrNull("title"))),
        new("view.expose-input", (text, op, _) => ExposeInput(text, op.Text("group"), op.Text("block"), op.Text("input"), op.TextOrNull("portType"), op.Flag("on"))),
        new("view.expose-output", (text, op, _) => ExposeOutput(text, op.Text("group"), op.Text("block"), op.Whole("out"), op.TextOrNull("name"), op.TextOrNull("portType"), op.Flag("on"))),
        new("view.port-name", (text, op, _) => PortName(text, op.Text("group"), op.Text("key"), op.TextOrNull("name"))),
        new("view.play-output", (text, op, _) => PlayOutput(text, op.Text("group"), op.Text("key"))),
        new("view.adopt", (text, op, _) => Adopt(text, AdoptedGroups(op), AdoptedSizes(op), op.Has("pins") ? op.Texts("pins") : [])),
    ];

    /// <summary>
    /// Makes a group of blocks that are in no group yet; it shows its contents and its card sits at the middle of its blocks.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="blocks">The chosen blocks that exist, in the order of the song.</param>
    /// <param name="title">The title (see <see cref="RenameGroup"/>), or null for <c>Group N</c>, with the lowest number that is free.</param>
    /// <returns>The result; the new group is chosen.</returns>
    public static SongEditResult Group(string text, IReadOnlyList<PlacedBlock> blocks, string? title = null)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        List<ViewGroup> groups = Read(text);
        HashSet<string> taken = new(groups.SelectMany(g => g.Members), StringComparer.Ordinal);
        List<PlacedBlock> members = [.. blocks.Where(b => !taken.Contains(b.Name)).DistinctBy(b => b.Name)];
        if (members.Count < 2) return SongEditResult.Refuse("Select two or more blocks that are not in a group yet.");
        int n = FreeNumber(groups);
        string named = $"Group {n}";
        if (!string.IsNullOrEmpty(title) && TitleProblem(groups, null, title, out named) is { } problem) return SongEditResult.Refuse(problem);
        ViewGroup made = new($"group-{n}");
        made.Members.AddRange(members.Select(m => m.Name));
        made.Fields["title"] = named;
        made.Fields["expanded"] = true;
        List<PlacedBlock> placed = [.. members.Where(m => m is { X: not null, Y: not null })];
        if (placed.Count > 0)
        {
            made.Fields["x"] = WebRounding.HalfUp((placed.Min(p => p.X!.Value) + placed.Max(p => p.X!.Value)) / 2);
            made.Fields["y"] = WebRounding.HalfUp((placed.Min(p => p.Y!.Value) + placed.Max(p => p.Y!.Value)) / 2);
        }

        groups.Add(made);
        return Written(text, groups, SongSelection.One("group", made.Id));
    }

    /// <summary>Removes a group; its blocks stay where they are.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Ungroup(string text, string group)
    {
        List<ViewGroup> groups = Read(text);
        return groups.RemoveAll(g => g.Id == group) == 0 ? SongEditResult.Refuse(GroupGone) : Written(text, groups, SongSelection.None("group"));
    }

    /// <summary>Gives a group another title: one line, 1 to <see cref="MaxTitle"/> characters without the spaces around it, and not the title of another group.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="title">The title that was typed.</param>
    /// <returns>The result.</returns>
    public static SongEditResult RenameGroup(string text, string group, string title) => TitleProblem(Read(text), group, title, out string clean) is { } problem
        ? SongEditResult.Refuse(problem)
        : Change(text, group, g => g.Fields["title"] = clean);

    /// <summary>Shows or hides the contents of a group on its card.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="on">True to show them.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Expand(string text, string group, bool on) => Change(text, group, g => SetFlag(g, "expanded", on));

    /// <summary>Collapses the ports of the card of a group to one input point and one output point, or shows every port again.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="on">True to collapse them.</param>
    /// <returns>The result.</returns>
    public static SongEditResult CollapsePorts(string text, string group, bool on) => Change(text, group, g => SetFlag(g, CollapsedPortsField, on));

    /// <summary>Moves blocks and cards of groups together, as one edit: a layout line per block, the place of a card in its group in whole points (its blocks keep their places inside it).</summary>
    /// <param name="text">The song.</param>
    /// <param name="parse">Parses the song (asked for only when a block moves).</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="cards">The cards.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Place(
        string text, Func<string, AmpleDocument> parse, IReadOnlyList<(string Block, int X, int Y)> blocks, IReadOnlyList<MovedCard> cards)
    {
        ArgumentNullException.ThrowIfNull(parse);
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentNullException.ThrowIfNull(cards);
        SongEditResult moved = blocks.Count == 0
            ? SongEditResult.Of(text)
            : SongLineEnds.Keep(text, plain => SongEditResult.From(plain, Edits.SetLayouts(parse(text), blocks)));
        if (!moved.Ok || cards.Count == 0) return moved;
        string next = moved.Text!;
        List<ViewGroup> groups = Read(next);
        foreach (MovedCard card in cards)
        {
            if (groups.Find(g => g.Id == card.Group) is not { } group) return SongEditResult.Refuse(GroupGone);
            double x = WebRounding.HalfUp(card.X), y = WebRounding.HalfUp(card.Y);
            if (card.Side is null)
            {
                group.Fields["x"] = x;
                group.Fields["y"] = y;
                continue;
            }

            if (card.Side is not ("in" or "out")) return SongEditResult.Refuse("The card of a group is in or out.");
            JsonObject places = group.Fields.TryGetValue("proxyPos", out JsonNode? had) && had is JsonObject o ? o : [];
            places[card.Side] = new JsonObject { ["x"] = x, ["y"] = y };
            group.Fields["proxyPos"] = places;
        }

        return Written(next, groups);
    }

    /// <summary>
    /// Puts blocks into a group (an existing one, or a new one with a title), or out of every group (both null); a group that keeps fewer than two blocks goes.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="blocks">The blocks.</param>
    /// <param name="group">The id of the group to join, or null.</param>
    /// <param name="title">The title of a new group, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Regroup(string text, IReadOnlyList<string> blocks, string? group, string? title)
    {
        HashSet<string> moved = new(blocks ?? [], StringComparer.Ordinal);
        List<ViewGroup> groups = Read(text);
        ViewGroup? joined = group is null ? null : groups.Find(g => g.Id == group);
        if (group is not null && joined is null) return SongEditResult.Refuse(GroupGone);
        foreach (ViewGroup g in groups.Where(g => g != joined)) g.Members.RemoveAll(moved.Contains);
        if (joined is not null)
        {
            joined.Members.AddRange(moved.Except(joined.Members));
        }
        else if (title is { Length: > 0 })
        {
            if (TitleProblem(groups, null, title, out string clean) is { } problem) return SongEditResult.Refuse(problem);
            ViewGroup made = new($"group-{FreeNumber(groups)}");
            made.Fields["title"] = clean;
            made.Members.AddRange(moved);
            groups.Add(made);
        }

        groups.RemoveAll(g => g.Members.Count < 2);
        return Written(text, groups);
    }

    /// <summary>Makes an input of a block inside a group a line of the group by hand, or takes such a line away.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="block">The block inside.</param>
    /// <param name="input">Its input.</param>
    /// <param name="portType">The type of the input, for a new line.</param>
    /// <param name="on">True to add the line.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ExposeInput(string text, string group, string block, string input, string? portType, bool on) => Change(text, group, g => Expose(
        g,
        "exposedIns",
        e => TextOf(e, "block") == block && TextOf(e, "input") == input,
        on ? new JsonObject { ["block"] = block, ["input"] = input, ["type"] = portType ?? string.Empty } : null));

    /// <summary>Makes an output of a block inside a group a line of the group by hand, or takes such a line away.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="block">The block inside.</param>
    /// <param name="output">The place of the output in the outputs of the block.</param>
    /// <param name="name">The name of the output, for a new line.</param>
    /// <param name="portType">The type of the output, for a new line.</param>
    /// <param name="on">True to add the line.</param>
    /// <returns>The result.</returns>
    public static SongEditResult ExposeOutput(string text, string group, string block, int output, string? name, string? portType, bool on) => Change(text, group, g => Expose(
        g,
        "exposedOuts",
        e => TextOf(e, "block") == block && e["out"] is JsonValue o && o.GetValueKind() == JsonValueKind.Number && ViewLines.ToDouble(o) == output,
        on ? new JsonObject { ["block"] = block, ["out"] = output, ["name"] = name ?? string.Empty, ["type"] = portType ?? string.Empty } : null));

    /// <summary>Names a line of a group (<c>label "kick:0" "Beat"</c>); null or empty gives it its usual name again.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="key">The key of the line.</param>
    /// <param name="name">The name, or null.</param>
    /// <returns>The result.</returns>
    public static SongEditResult PortName(string text, string group, string key, string? name) => Change(text, group, g =>
    {
        string clean = ViewLines.JsTrim(name ?? string.Empty);
        g.Labels ??= new(StringComparer.Ordinal);
        if (clean.Length > 0) g.Labels[key] = clean;
        else g.Labels.Remove(key);
        if (g.Labels.Count == 0) g.Labels = null;
    });

    /// <summary>Chooses the output of a group that its play button plays.</summary>
    /// <param name="text">The song.</param>
    /// <param name="group">The id of the group.</param>
    /// <param name="key">The key of the line.</param>
    /// <returns>The result.</returns>
    public static SongEditResult PlayOutput(string text, string group, string key) => Change(text, group, g => g.Fields["playOut"] = key);

    /// <summary>
    /// Takes over what an editor kept outside the song before the song held its own view (the browser, or the older file of the native Studio). What the song has stays: its
    /// groups, its sizes and its pins are each taken over only when it has none.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="groups">The groups.</param>
    /// <param name="sizes">The sizes by key.</param>
    /// <param name="pins">The pinned blocks.</param>
    /// <returns>The result.</returns>
    public static SongEditResult Adopt(string text, IReadOnlyList<ViewGroup> groups, IReadOnlyDictionary<string, double>? sizes = null, IReadOnlyList<string>? pins = null)
    {
        ArgumentNullException.ThrowIfNull(groups);
        ViewData view = ViewLines.Parse(text);
        return ViewBlockLines.Edit(text, lines =>
        {
            if (view.Groups.Count == 0) ViewGroupLines.Write(lines, [], groups);
            foreach ((string key, double scale) in view.Sizes.Count > 0 || sizes is null ? new Dictionary<string, double>() : sizes)
            {
                if (double.IsFinite(scale) && ViewSizes.Snap(scale) > 0) ViewSizes.Set(lines, key, scale);
            }

            return view.Pins.Count > 0 ? null : SongPins.Set(lines, pins ?? [], on: true);
        });
    }

    /// <summary>Makes an edit of the groups on a song whose groups an older editor kept outside it: they are taken over in the same edit, when the song has none.</summary>
    /// <param name="text">The song.</param>
    /// <param name="older">The groups from outside the song.</param>
    /// <param name="edit">The edit.</param>
    /// <returns>The result (the same text when song and groups are as they were).</returns>
    public static SongEditResult WithOlderGroups(string text, IReadOnlyList<ViewGroup> older, Func<string, SongEditResult> edit)
    {
        ArgumentNullException.ThrowIfNull(edit);
        SongEditResult adopted = Adopt(text, older);
        if (!adopted.Ok) return adopted;
        SongEditResult made = edit(adopted.Text!);
        return made.Ok && ViewBlockLines.SameView(text, made.Text!) ? made with { Text = text } : made;
    }

    /// <summary>Takes a block that was deleted from the song out of its group, for a caller that deletes the lines itself; <see cref="Edits.RemoveBlock"/> does it in its own edit.</summary>
    /// <param name="text">The song, without the block.</param>
    /// <param name="block">The deleted block.</param>
    /// <returns>The song; a group of fewer than two blocks goes.</returns>
    public static string WithoutBlock(string text, string block)
    {
        List<string> lines = [.. SongLineEnds.Plain(text).Split('\n')];
        foreach ((int first, int last, string? line) in ViewGroupLines.Without(lines, block).OrderByDescending(p => p.First))
        {
            lines.RemoveRange(first, last - first + 1);
            if (line is not null) lines.Insert(first, line);
        }

        return SongLineEnds.Like(text, string.Join('\n', lines));
    }

    private static List<ViewGroup> Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. ViewLines.Parse(text).GroupList.Select(g => g.Clone())];
    }

    // the lowest number that neither an id (group-N) nor a title (Group N) has
    private static int FreeNumber(List<ViewGroup> groups)
    {
        int n = 1;
        while (groups.Any(g => g.Id == $"group-{n}" || string.Equals(g.Title, $"Group {n}", StringComparison.OrdinalIgnoreCase))) n++;
        return n;
    }

    // the title a person typed, as it is written, and why it cannot be used (null: it can); a title is never cut
    private static string? TitleProblem(List<ViewGroup> groups, string? own, string title, out string clean)
    {
        string written = clean = string.Concat((title ?? string.Empty).Where(c => !char.IsControl(c))).Trim();
        if (written.Length == 0) return "A group needs a title.";
        if (written.Length > MaxTitle) return $"A title has at most {MaxTitle} characters.";
        if (own is not null && groups.All(g => g.Id != own)) return GroupGone;
        return groups.Any(g => g.Id != own && string.Equals(g.Title, written, StringComparison.OrdinalIgnoreCase)) ? "Another group has that title." : null;
    }

    // a flag is written when it is on, or when the song already has it
    private static void SetFlag(ViewGroup group, string field, bool on)
    {
        if (on || group.Fields.ContainsKey(field)) group.Fields[field] = JsonValue.Create(on);
    }

    private static string? TextOf(JsonObject o, string key) => o[key] is JsonValue v && v.GetValueKind() == JsonValueKind.String ? v.GetValue<string>() : null;

    // the list of the lines made by hand, with a line added (once) or, when there is none to add, taken away
    private static void Expose(ViewGroup group, string field, Func<JsonObject, bool> isIt, JsonObject? added)
    {
        JsonArray list = group.Fields.TryGetValue(field, out JsonNode? had) && had is JsonArray a ? a : [];
        JsonNode[] same = [.. list.OfType<JsonObject>().Where(isIt)];
        if (added is null) foreach (JsonNode n in same) list.Remove(n);
        else if (same.Length == 0) list.Add((JsonNode)added);
        if (list.Count > 0 || group.Fields.ContainsKey(field)) group.Fields[field] = list;
    }

    private static SongEditResult Change(string text, string group, Action<ViewGroup> change)
    {
        List<ViewGroup> groups = Read(text);
        if (groups.Find(g => g.Id == group) is not { } found) return SongEditResult.Refuse(GroupGone);
        change(found);
        return Written(text, groups);
    }

    // the song with these groups: only the lines of a group that changes change
    private static SongEditResult Written(string text, List<ViewGroup> groups, SongSelection? selection = null) => ViewBlockLines.Edit(
        text,
        lines =>
        {
            ViewGroupLines.Write(lines, ViewLines.Parse(text).GroupList, groups);
            return null;
        },
        selection);

    private static List<PlacedBlock> PlacedOf(SongEditOp op) => [.. op.Objects("blocks").Select(b => new PlacedBlock(b.Text("name"), b.NumberOrNull("x"), b.NumberOrNull("y")))];

    private static List<(string Block, int X, int Y)> PlacesOf(SongEditOp op) => [.. op.Objects("blocks").Select(b => (b.Text("name"), b.Whole("x"), b.Whole("y")))];

    private static List<MovedCard> CardsOf(SongEditOp op) =>
        [.. op.Objects("cards").Select(c => new MovedCard(c.Text("group"), c.TextOrNull("side"), c.Number("x"), c.Number("y")))];

    private static List<ViewGroup> AdoptedGroups(SongEditOp op) =>
        [.. (op.Has("groups") ? op.Objects("groups") : throw NoGroups).Select(g => ViewGroup.FromJson(JsonObject.Create(g.Json)) ?? throw NoGroups)];

    private static SongEditFieldException NoGroups => new("groups", "a list of groups with an id and members");

    private static Dictionary<string, double> AdoptedSizes(SongEditOp op) =>
        op.Objects("sizes").GroupBy(s => s.Text("key"), s => s.Number("scale")).ToDictionary(s => s.Key, s => s.Last(), StringComparer.Ordinal);
}
