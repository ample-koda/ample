using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A place a knob stood at in a take: the shape of <c>Take.Knobs</c>.</summary>
/// <param name="Beat">Quarter notes from the start of the song, inside the loop when the take has one.</param>
/// <param name="Value">What it showed.</param>
/// <param name="Lap">The lap of the loop, from 0.</param>
public readonly record struct KnobPoint(double Beat, double Value, int Lap);

/// <summary>One knob of a take.</summary>
/// <param name="Block">The block.</param>
/// <param name="Parameter">The parameter.</param>
/// <param name="Points">Where it stood, in the order it was turned.</param>
public sealed record KnobLane(string Block, string Parameter, IReadOnlyList<KnobPoint> Points)
{
    /// <summary>Gets where the knob stood before its first point when the song does not have that value any more (Capture), or null: then the song says it.</summary>
    public double? From { get; init; }
}

/// <summary>What a take wrote on a parameter, so that keeping it again begins from what was there before.</summary>
/// <param name="Block">The block.</param>
/// <param name="Parameter">The parameter.</param>
/// <param name="Before">The value before the take as it was written, or null when the song did not write one.</param>
/// <param name="Written">What the take wrote.</param>
public sealed record WrittenCurve(string Block, string Parameter, string? Before, string Written);

/// <summary>A song with the knobs of a take in it.</summary>
/// <param name="Text">The new text; the same one when nothing changed.</param>
/// <param name="Curves">What was written, for the next time this take is kept.</param>
/// <param name="Kept">What was written, in words.</param>
/// <param name="Remarks">What was not kept, and why.</param>
public sealed record KnobsWritten(string Text, IReadOnlyList<WrittenCurve> Curves, IReadOnlyList<string> Kept, IReadOnlyList<string> Remarks);

/// <summary>
/// Writes the knobs of a take into a song, one curve each (issue 68, plan/nectar/handover/knob-curves.md). Pure: it works on the text the notes of the take left, inside the same change, so a take
/// is one step of Undo. The web does the same in <c>web/lib/knob-take-writer.mjs</c>.
/// </summary>
public static class KnobTakeWriter
{
    /// <summary>Puts the turns of a tape in lanes, each with its place and its lap: what a take does when it ends.</summary>
    /// <param name="turns">What <see cref="KnobTape.Close"/> gave.</param>
    /// <param name="beatOf">The beat of a moment, growing over the laps, as the notes of the take get it (latency and earlier laps taken off).</param>
    /// <param name="first">The first beat that counts: the start of the take, or the punch in.</param>
    /// <param name="last">The beat after the last one that counts: the end, or the punch out.</param>
    /// <param name="loopFrom">The start of the loop.</param>
    /// <param name="loopTo">Its end; no loop when it is not after the start.</param>
    /// <returns>The lanes, in the order the knobs were first turned.</returns>
    public static IReadOnlyList<KnobLane> Lanes(IReadOnlyList<KnobTurn> turns, Func<long, double> beatOf, double first, double last, double loopFrom = 0, double loopTo = 0)
    {
        ArgumentNullException.ThrowIfNull(turns);
        ArgumentNullException.ThrowIfNull(beatOf);
        List<KnobLane> lanes = [];
        foreach (IGrouping<(string Block, string Parameter), KnobTurn> knob in turns.GroupBy(t => (t.Block, t.Parameter)))
        {
            List<KnobPoint> points = [];
            double? from = null;
            foreach (KnobTurn turn in knob)
            {
                double beat = beatOf(turn.Ticks);
                if (beat < first || beat >= last) continue;
                double length = loopTo - loopFrom;
                int lap = length > 0 && beat >= loopTo ? (int)Math.Floor(((beat - loopFrom) / length) + 1e-9) : 0;
                if (points.Count == 0) from = turn.From;
                points.Add(new KnobPoint(beat - (lap * length), turn.Value, lap));
            }

            if (points.Count > 0) lanes.Add(new KnobLane(knob.Key.Block, knob.Key.Parameter, points) { From = from });
        }

        return lanes;
    }

    /// <summary>Writes the knobs of a take.</summary>
    /// <param name="text">The song, with the notes of the take in it.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="lanes">The knobs, already cut to the bars and the lap that are kept. More laps: the last one a knob was turned in counts.</param>
    /// <param name="before">What this take wrote before: that is put back first. A value somebody changed since then stays, and its knob is left out.</param>
    /// <returns>The new text and what happened.</returns>
    public static KnobsWritten Into(string text, SongEditContext context, IReadOnlyList<KnobLane> lanes, IReadOnlyList<WrittenCurve>? before = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(lanes);
        List<WrittenCurve> written = [];
        List<string> kept = [], remarks = [];
        HashSet<string> left = new(StringComparer.Ordinal);
        string next = text;
        foreach (WrittenCurve old in before ?? [])
        {
            AmpleDocument doc = context.Parse(next);
            if (doc.Blocks.FirstOrDefault(b => b.Name == old.Block) is not { } node) continue;
            if (ValueOf(node, old.Parameter) != old.Written)
            {
                left.Add(old.Block + "." + old.Parameter);
                written.Add(old);
                remarks.Add($"{old.Parameter} of {old.Block} was changed after this take: it stays as it is.");
                continue;
            }

            EditResult back = old.Before is { } value ? Edits.SetParameter(doc, old.Block, old.Parameter, value, context.Spec) : Edits.RemoveParameter(doc, old.Block, old.Parameter);
            if (back.Ok) next = Edits.Apply(next, back.Edits);
        }

        foreach (KnobLane lane in lanes.Where(l => l.Points.Count > 0 && !left.Contains(l.Block + "." + l.Parameter)))
        {
            AmpleDocument doc = context.Parse(next);
            if (doc.Blocks.FirstOrDefault(b => b.Name == lane.Block) is not { } node)
            {
                remarks.Add($"This song has no {lane.Block}: the moves of {lane.Parameter} are not in it.");
                continue;
            }

            string? had = ValueOf(node, lane.Parameter);
            (string? value, string? remark, int points) = Curve(doc, context.Spec, node, lane, had);
            if (remark is not null) remarks.Add(remark);
            if (value is null) continue;
            EditResult set = Edits.SetParameter(doc, lane.Block, lane.Parameter, value, context.Spec);
            if (!set.Ok)
            {
                remarks.Add($"{lane.Parameter} of {lane.Block} was not kept: {set.Error}");
                continue;
            }

            next = Edits.Apply(next, set.Edits);
            written.Add(new WrittenCurve(lane.Block, lane.Parameter, had, value));
            if (points > 0) kept.Add($"{lane.Parameter} of {lane.Block} ({points} {(points == 1 ? "point" : "points")})");
        }

        return new KnobsWritten(next, written, kept, remarks);
    }

    // the value a knob leaves: a curve, or its last value with the reason; no value when it must not be touched
    private static (string? Value, string? Remark, int Points) Curve(AmpleDocument doc, SpecData spec, BlockNode node, KnobLane lane, string? had)
    {
        string of = $"{lane.Parameter} of {lane.Block}";
        TemplateSpec? template = BlockTemplates.Of(doc, node, doc.Spec ?? spec);
        string? unit = template?.ParameterSpecs.GetValueOrDefault(lane.Parameter)?.Unit ?? CurveTargets.Find(template, lane.Parameter)?.Unit;
        double end = lane.Points[^1].Value;
        string last = end.ToString("0.####", CultureInfo.InvariantCulture) + (string.IsNullOrEmpty(unit) ? string.Empty : " " + unit);
        Dictionary<string, string> values = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        if (AutomationModel.RangeOf(node.Type, lane.Parameter, values, template) is not { } range) return (last, $"{lane.Parameter} cannot follow a curve: its last value was kept.", 0);
        string? curve = had is null ? null : CurveCalls.Canonical(had);
        IReadOnlyList<AutoPoint>? points = AutomationModel.Parse(curve, range.Decimals);
        if (points is null && AutomationModel.IsAutomation(curve)) return (null, $"{of} follows a shape that is written in the source: its moves were not kept.", 0);
        if (node.Froms.Any(f => !f.Disabled && f.Input == lane.Parameter)) return (last, $"{of} is steered by another block: its last value was kept.", 0);

        // a curve counts bars from the start of its block; what was turned after a placed block has ended is not heard. A clip that the Playlist laid inside its bar is heard later
        // than its own time (CurveBars.Late): the move is written where it was heard
        int origin = CurveBars.Origin(doc, node), lap = lane.Points[^1].Lap;
        double late = CurveBars.Late(doc, node);
        double heard = node.Parts.Count > 0 ? CurveBars.Length(doc, node) + 1 + ClipWindow.Hidden(node) : double.PositiveInfinity;
        double reached = double.NegativeInfinity;
        List<KnobMove> moves = [];
        foreach (KnobPoint p in lane.Points.Where(p => p.Lap == lap))
        {
            // the clock of a take can go back by a hair; a step back would read as another lap
            reached = Math.Max(reached, SongPlaces.BarsOfQuarters(doc.Project, p.Beat) - origin + 1 - late);
            if (reached <= heard) moves.Add(new KnobMove(reached, p.Value));
        }

        if (moves.Count == 0) return (null, $"{lane.Block} does not play there: the moves of {lane.Parameter} were not kept.", 0);
        IReadOnlyList<AutoPoint> movement = KnobCurve.Movement(moves, range);
        IReadOnlyList<AutoPoint> all = KnobCurve.Spliced(points, movement, range);
        // the song has the last value already: what was heard before the first turn is written in front of it
        if (points is null && lane.From is { } stood && all[0].Bar > 1) all = [new AutoPoint(1, AutomationModel.Rounded(stood, range), "hold"), .. all];
        (string? made, string? error) = CurveEdits.TextOf(doc, spec, lane.Block, lane.Parameter, [.. all.Select(p => new CurvePoint(p.Bar, p.Value, p.Shape))]);
        return made is null ? (null, $"{of} was not kept: {error}", 0) : (made, null, movement.Count);
    }

    internal static string? ValueOf(BlockNode node, string parameter) => CurveTargets.Written(node, parameter)?.Trim();
}
