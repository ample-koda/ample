using System.Globalization;
using System.Text.RegularExpressions;

namespace Ample.Language;

/// <summary>
/// The sends of a mixer lane: a send block between the sound of the lane and its mixer input (<c>through</c> goes on to the mixer, <c>send</c> to a shared bus), and the bus
/// with its reverb or delay (mix 100%) on a free input of the mixer, made on the first send of that kind.
/// </summary>
public static partial class SendEdits
{
    /// <summary>The level of a send that is off, in dB.</summary>
    public const int OffDb = -60;

    internal const int MostInputs = MixChannels.Most;

    /// <summary>Gets the edits of this family by type.</summary>
    internal static IEnumerable<KeyValuePair<string, SongEditRule>> Rules { get; } =
    [
        new("send.level", (text, op, ctx) => Level(text, ctx, op.Text("mixer"), op.Whole("lane"), op.Text("kind"), op.Number("level"))),
    ];

    /// <summary>The send of a lane to a bus that ends in an effect of a kind, with its level (the first of its levels).</summary>
    /// <param name="document">The song.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="kind">reverb or delay.</param>
    /// <returns>The send block and its level in dB, or null when the lane has none.</returns>
    public static (string Send, double Level)? Of(AmpleDocument document, MixerLane lane, string kind)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(lane);
        foreach (string send in lane.Sends)
        {
            if (KindOf(document, send) != kind) continue;
            string first = LevelText(document, send);
            first = MixChannels.FirstOfCurve(first) ?? first;
            return (send, double.TryParse(LeadingNumber().Match(first).Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? Math.Clamp(v, OffDb, 0) : -12);
        }

        return null;
    }

    /// <summary>The level of the first input of a send as the song has it: its own <c>level1</c>, a number or a curve, else its item of <c>levels</c>.</summary>
    /// <param name="document">The song.</param>
    /// <param name="send">The send block.</param>
    /// <returns>The text.</returns>
    public static string LevelText(AmpleDocument document, string send)
    {
        ArgumentNullException.ThrowIfNull(document);
        BlockNode? node = document.Blocks.FirstOrDefault(b => b.Name == send);
        return MixChannels.Text(name => node?.Parameters.LastOrDefault(p => p.Name == name)?.Value, "level", 1);
    }

    /// <summary>Sets how much of a lane goes to the shared reverb or delay: a send that is there gets the level, a first send is made with its bus and effect.</summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="mixer">The mixer.</param>
    /// <param name="lane">The lane, 0 for audio1.</param>
    /// <param name="kind">reverb or delay.</param>
    /// <param name="level">The level in dB, 0 at most; -60 is off.</param>
    /// <returns>The result (the same text for a send that is off and not there).</returns>
    public static SongEditResult Level(string text, SongEditContext context, string mixer, int lane, string kind, double level)
    {
        EditSteps steps = new(text, context);
        if (MixerLane.Of(steps.Doc, steps.Spec, mixer, lane) is not { } at) return SongEditResult.Refuse($"Input {lane + 1} of {mixer} has no sound.");
        double db = Math.Clamp(level, OffDb, 0);
        string written = db.ToString("0.###", CultureInfo.InvariantCulture);
        if (Of(steps.Doc, at, kind) is { } there)
        {
            string? own = steps.Doc.Blocks.First(b => b.Name == there.Send).Parameters.LastOrDefault(p => p.Name == "level1")?.Value;
            if (own is not null)
            {
                // the send has a level1 of its own: that one counts
                if (MixChannels.FirstOfCurve(own) is not null) return SongEditResult.Refuse($"The level of {there.Send} follows a curve: change the curve, or remove it first.");
                if (ControlExpression.LooksLike(own.Trim().Trim('"'))) return SongEditResult.Refuse($"A control moves the level of {there.Send}: change that control, or write a level in the song.");
                steps.Do(d => Edits.SetParameter(d, there.Send, "level1", written + " dB"));
                return steps.Result();
            }

            List<string> levels = Items(steps.Doc.Blocks.First(b => b.Name == there.Send), "levels");
            if (levels.Count == 0) levels = ["-12", "-12", "-12", "-12"];
            levels[0] = written;
            steps.Do(d => Edits.SetParameter(d, there.Send, "levels", Quoted(levels)));
            return steps.Result();
        }

        if (db <= OffDb) return SongEditResult.Of(text);   // no send yet and none wanted
        if (kind is not ("reverb" or "delay") || !steps.Spec.Templates.ContainsKey(kind)) return SongEditResult.Refuse("A send goes to a reverb or a delay.");
        HashSet<string> names = [.. steps.Doc.Blocks.Select(b => b.Name)];
        BlockNode? shared = steps.Doc.Blocks.FirstOrDefault(b => b.Type == "bus" && steps.Doc.Blocks.Any(x => x.Type == kind && x.Froms.Any(f => f.Block == b.Name)));
        string bus = shared?.Name ?? Free(names, kind + "-bus");
        if (shared is null)
        {
            int slot = FreeInput(steps.Doc.Blocks.First(b => b.Name == mixer));
            if (slot >= MostInputs) return SongEditResult.Refuse($"The mixer has no free input for the return of the bus ({MostInputs} at most).");
            string effect = Free(names, kind + "-return");
            Grow(steps, mixer, slot + 1);
            steps.Do(d => Edits.AddBlock(d, steps.Spec, "bus", bus));
            steps.Do(d => Edits.AddBlock(d, steps.Spec, kind, effect));
            steps.Do(d => Edits.SetParameter(d, effect, "mix", "100%"));
            steps.Do(d => Edits.Connect(d, steps.Spec, bus, "audio", effect, "audio"));
            steps.Do(d => Edits.Connect(d, steps.Spec, effect, "audio", mixer, Input(slot)));
            if (steps.Error is not null) return steps.Result();
        }

        int busSlot = FreeInput(steps.Doc.Blocks.First(b => b.Name == bus));
        if (busSlot >= MostInputs) return SongEditResult.Refuse($"The bus has no free input ({MostInputs} at most).");
        Grow(steps, bus, busSlot + 1);
        string send = Free(names, $"{at.Source}-send-{kind}");
        FromLine into = steps.Doc.Blocks.First(b => b.Name == mixer).Froms.First(f => !f.Disabled && f.RawInput == at.Input);
        steps.Do(d => Edits.AddBlock(d, steps.Spec, "send", send));
        steps.Do(d => Edits.SetParameter(d, send, "levels", Quoted([written, "-60", "-60", "-60"])));
        steps.Do(d => Edits.Disconnect(d, mixer, into.Input));
        steps.Do(d => Edits.Connect(d, steps.Spec, into.Block, into.RawOutput, send, "audio1"));
        steps.Do(d => Edits.Connect(d, steps.Spec, send, "through", mixer, at.Input));
        steps.Do(d => Edits.Connect(d, steps.Spec, send, "send", bus, Input(busSlot)));
        return steps.Result();
    }

    /// <summary>The first input of a mixer or bus that no cable goes to, 0 for audio1.</summary>
    /// <param name="node">The mixer or bus.</param>
    /// <returns>The input; it may be one more than the mixer has.</returns>
    internal static int FreeInput(BlockNode node)
    {
        HashSet<int> used = [.. node.Froms.Select(f => PortNames.LaneOf(f.Input)).Where(i => i >= 0)];
        int k = 0;
        while (used.Contains(k)) k++;
        return k;
    }

    /// <summary>
    /// Gives a mixer or bus as many inputs as asked: <c>inputs</c>, and its lists (gains and pan, mutes and solos when written) one item for each. One that has enough stays as it is.
    /// </summary>
    /// <param name="steps">The edit.</param>
    /// <param name="block">The mixer or bus.</param>
    /// <param name="count">How many inputs it needs.</param>
    internal static void Grow(EditSteps steps, string block, int count)
    {
        if (steps.Error is not null) return;
        if (count <= Inputs(steps.Doc.Blocks.First(b => b.Name == block))) return;
        steps.Do(d => Edits.SetParameter(d, block, "inputs", count.ToString(CultureInfo.InvariantCulture)));
        foreach ((string name, string fill) in new[] { ("gains", "0"), ("pan", "c"), ("mutes", "off"), ("solos", "off") })
        {
            steps.Do(d =>
            {
                BlockNode node = d.Blocks.First(b => b.Name == block);
                if (name is "mutes" or "solos" && node.Parameters.All(p => p.Name != name)) return EditResult.Of();
                List<string> items = Items(node, name);
                if (items.Count >= count) return EditResult.Of();
                while (items.Count < count) items.Add(fill);
                return Edits.SetParameter(d, block, name, Quoted(items));
            });
        }
    }

    /// <summary>What a mixer or bus says about one of its inputs in a list.</summary>
    /// <param name="node">The mixer or bus.</param>
    /// <param name="list">gains, pan or mutes.</param>
    /// <param name="slot">The input, 0 for audio1.</param>
    /// <returns>The item, or null when the list does not say.</returns>
    internal static string? Item(BlockNode node, string list, int slot) => Items(node, list).ElementAtOrDefault(slot);

    /// <summary>Writes one item of a list of a mixer or bus; the items before it that are not written get the value they have now.</summary>
    /// <param name="steps">The edit.</param>
    /// <param name="block">The mixer or bus.</param>
    /// <param name="list">gains, pan or mutes.</param>
    /// <param name="slot">The input, 0 for audio1.</param>
    /// <param name="value">What to write; null is the usual value.</param>
    internal static void SetItem(EditSteps steps, string block, string list, int slot, string? value)
    {
        if (steps.Error is not null) return;
        string usual = list switch { "gains" => "0", "pan" => "c", _ => "off" };
        List<string> items = Items(steps.Doc.Blocks.First(b => b.Name == block), list);
        string wanted = value ?? usual;
        if ((items.ElementAtOrDefault(slot) ?? usual) == wanted) return;
        while (items.Count <= slot) items.Add(usual);
        items[slot] = wanted;
        steps.Do(d => Edits.SetParameter(d, block, list, Quoted(items)));
    }

    /// <summary>The name of an input of a mixer as a song writes it.</summary>
    /// <param name="slot">The input, 0 for audio1.</param>
    /// <returns>The name.</returns>
    internal static string Input(int slot) => "audio" + (slot + 1).ToString(CultureInfo.InvariantCulture);

    private static int Inputs(BlockNode node) =>
        int.TryParse(Items(node, "inputs").FirstOrDefault() ?? "4", NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 2, MostInputs) : 4;

    // the items of a list setting, without its quotes
    internal static List<string> Items(BlockNode node, string name) =>
        [.. (node.Parameters.LastOrDefault(p => p.Name == name)?.Value ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    internal static string Quoted(IEnumerable<string> items) => "\"" + string.Join(' ', items) + "\"";

    private static string Free(HashSet<string> names, string root)
    {
        string name = root;
        for (int k = 2; names.Contains(name); k++) name = $"{root}-{k}";
        names.Add(name);
        return name;
    }

    // the kind of a send: the type of the effect its bus plays into
    internal static string? KindOf(AmpleDocument doc, string send)
    {
        string? bus = doc.Blocks.FirstOrDefault(b => b.Type == "bus" && b.Froms.Any(f => f.Block == send && f.RawOutput == "send"))?.Name;
        return bus is null ? null : doc.Blocks.FirstOrDefault(b => b.Froms.Any(f => f.Block == bus))?.Type;
    }

    // the number that a level begins with: -7.5 dB without its space is -7.5 as well
    [GeneratedRegex(@"^[+-]?(\d+(\.\d*)?|\.\d+)([eE][+-]?\d+)?", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking)]
    private static partial Regex LeadingNumber();
}
