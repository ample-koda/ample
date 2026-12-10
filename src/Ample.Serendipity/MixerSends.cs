using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The sends of a mixer lane (plan/native-studio-gaps.md E4, the web's <c>sendOps</c> and <c>sendKnobs</c> in <c>web/app/mixer-view.js</c>, spec
/// <c>gui-4-mixer-sends</c>): a send block between the lane's sound and its mixer input (<c>through</c> goes on to the mixer, <c>send</c> to a shared bus),
/// and the bus with its reverb or delay (mix 100%) on a free input of the mixer, made on the first send of that kind. Everything is written in the song with the
/// blocks the language has, as one change.
/// </summary>
public static class MixerSends
{
    /// <summary>The level of a send that is off.</summary>
    public const int OffDb = -60;

    /// <summary>The kinds of send a lane offers: the effect type, its short and its long label.</summary>
    public static readonly IReadOnlyList<(string Kind, string Short, string Long)> Kinds = [("reverb", "Rev", "Reverb"), ("delay", "Dly", "Delay")];

    /// <summary>The send of a lane to a bus that ends in an effect of a kind, with its level (the first of its levels), or null.</summary>
    public static (string Send, int Level)? SendOf(AmpleDocument document, MixerLane lane, string kind)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(lane);
        foreach (string send in lane.Sends)
        {
            if (KindOf(document, send) != kind) continue;
            string levels = document.Blocks.First(b => b.Name == send).Parameters.LastOrDefault(p => p.Name == "levels")?.Value ?? "-12";
            string first = levels.Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "-12";
            int level = int.TryParse(first, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int v) ? Math.Clamp(v, OffDb, 0) : -12;
            return (send, level);
        }

        return null;
    }

    /// <summary>The song text with the send level of a lane set: an existing send gets its level, a first send is made with its bus and effect.</summary>
    /// <param name="document">The parsed song.</param>
    /// <param name="spec">The spec.</param>
    /// <param name="text">The song text.</param>
    /// <param name="lane">The lane.</param>
    /// <param name="kind">reverb or delay.</param>
    /// <param name="level">The level in dB (-60 is off).</param>
    /// <param name="parse">Parses a song text.</param>
    public static (string? Text, string? Error) SetLevel(AmpleDocument document, SpecData spec, string text, MixerLane lane, string kind, int level, Func<string, AmpleDocument> parse)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(lane);
        ArgumentNullException.ThrowIfNull(parse);
        int db = Math.Clamp(level, OffDb, 0);
        string next = text;
        AmpleDocument model = document;
        string? failed = null;
        bool Step(Func<AmpleDocument, EditResult> edit)
        {
            EditResult r = edit(model);
            if (!r.Ok) { failed = r.Error; return false; }
            next = Edits.Apply(next, r.Edits);
            model = parse(next);
            return true;
        }

        if (SendOf(document, lane, kind) is { } existing)
        {
            BlockNode sendBlock = document.Blocks.First(b => b.Name == existing.Send);
            List<string> levels = [.. (sendBlock.Parameters.LastOrDefault(p => p.Name == "levels")?.Value ?? "-12 -12 -12 -12").Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries)];
            if (levels.Count == 0) levels.Add("-12");
            levels[0] = db.ToString(CultureInfo.InvariantCulture);
            return Step(d => Edits.SetParameter(d, existing.Send, "levels", "\"" + string.Join(' ', levels) + "\"")) ? (next, null) : (null, failed);
        }

        if (db <= OffDb) return (text, null);   // no send yet and none wanted
        if (!spec.Templates.ContainsKey(kind) || !spec.Templates.ContainsKey("send") || !spec.Templates.ContainsKey("bus")) return (null, $"This song cannot make {Grammar.A(kind)} send.");
        HashSet<string> names = [.. document.Blocks.Select(b => b.Name)];
        string? bus = document.Blocks.FirstOrDefault(b => b.Type == "bus" && document.Blocks.Any(x => x.Type == kind && x.Froms.Any(f => f.Block == b.Name)))?.Name;
        if (bus is null)
        {
            bus = Free(names, kind + "-bus");
            string fx = Free(names, kind + "-return");
            BlockNode mixer = document.Blocks.First(b => b.Name == lane.Mixer);
            int slot = FreeInput(mixer);
            if (slot >= 16) return (null, "The mixer has no free input for the return of the bus (16 at most).");
            if (!Grow(lane.Mixer, slot + 1, Step)) return (null, failed);
            if (!Step(d => Edits.AddBlock(d, spec, "bus", bus)) || !Step(d => Edits.AddBlock(d, spec, kind, fx)) || !Step(d => Edits.SetParameter(d, fx, "mix", "100%"))) return (null, failed);
            string returnInput = "audio" + (slot + 1).ToString(CultureInfo.InvariantCulture);
            if (!Step(d => Edits.Connect(d, spec, bus, "audio", fx, "audio")) || !Step(d => Edits.Connect(d, spec, fx, "audio", lane.Mixer, returnInput))) return (null, failed);
        }

        int busSlot = FreeInput(model.Blocks.First(b => b.Name == bus));
        if (busSlot >= 16) return (null, "The bus has no free input (16 at most).");
        if (!Grow(bus, busSlot + 1, Step)) return (null, failed);
        string sendName = Free(names, $"{lane.Source}-send-{kind}");
        FromLine into = model.Blocks.First(b => b.Name == lane.Mixer).Froms.First(f => !f.Disabled && f.RawInput == lane.Input);
        string from = into.Block, output = into.RawOutput;
        string busInput = "audio" + (busSlot + 1).ToString(CultureInfo.InvariantCulture);
        string levelsText = string.Create(CultureInfo.InvariantCulture, $"\"{db} {OffDb} {OffDb} {OffDb}\"");
        bool ok = Step(d => Edits.AddBlock(d, spec, "send", sendName))
            && Step(d => Edits.SetParameter(d, sendName, "levels", levelsText))
            && Step(d => Edits.Disconnect(d, lane.Mixer, d.Blocks.First(b => b.Name == lane.Mixer).Froms.First(f => !f.Disabled && f.RawInput == lane.Input).Input))
            && Step(d => Edits.Connect(d, spec, from, output, sendName, "audio1"))
            && Step(d => Edits.Connect(d, spec, sendName, "through", lane.Mixer, lane.Input))
            && Step(d => Edits.Connect(d, spec, sendName, "send", bus, busInput));
        return ok ? (next, null) : (null, failed);
    }

    // a bus or mixer with fewer inputs than a lane needs gets more: inputs, and its gains and pan (mutes and solos when written) one item longer each
    private static bool Grow(string block, int count, Func<Func<AmpleDocument, EditResult>, bool> step)
    {
        bool ok = true;
        ok &= step(d =>
        {
            BlockNode node = d.Blocks.First(b => b.Name == block);
            return count <= Inputs(node) ? new EditResult([], null) : Edits.SetParameter(d, block, "inputs", count.ToString(CultureInfo.InvariantCulture));
        });
        foreach ((string name, string fill) in new[] { ("gains", "0"), ("pan", "c"), ("mutes", "off"), ("solos", "off") })
        {
            ok = ok && step(d =>
            {
                BlockNode node = d.Blocks.First(b => b.Name == block);
                string? written = node.Parameters.LastOrDefault(p => p.Name == name)?.Value;
                if (written is null && name is "mutes" or "solos") return new EditResult([], null);
                List<string> items = [.. (written ?? string.Empty).Trim().Trim('"').Split(' ', StringSplitOptions.RemoveEmptyEntries)];
                if (items.Count >= count) return new EditResult([], null);
                while (items.Count < count) items.Add(fill);
                return Edits.SetParameter(d, block, name, "\"" + string.Join(' ', items) + "\"");
            });
        }

        return ok;
    }

    private static int Inputs(BlockNode node)
    {
        string text = (node.Parameters.LastOrDefault(p => p.Name == "inputs")?.Value ?? "4").Trim().Trim('"');
        return int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 2, 16) : 4;
    }

    private static int FreeInput(BlockNode node)
    {
        HashSet<int> used = [.. node.Froms.Select(f => LaneLevels.LaneOf(f.Input)).Where(i => i >= 0)];
        int k = 0;
        while (used.Contains(k)) k++;
        return k;
    }

    private static string Free(HashSet<string> names, string root)
    {
        string name = root;
        for (int k = 2; names.Contains(name); k++) name = $"{root}-{k}";
        names.Add(name);
        return name;
    }

    // the kind of a send: the type of the effect its bus plays into
    private static string? KindOf(AmpleDocument doc, string send)
    {
        string? bus = doc.Blocks.FirstOrDefault(b => b.Type == "bus" && b.Froms.Any(f => f.Block == send && f.RawOutput == "send"))?.Name;
        return bus is null ? null : doc.Blocks.FirstOrDefault(b => b.Froms.Any(f => f.Block == bus))?.Type;
    }
}
