using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The plain values of knobs a take heard and does not keep as a curve. It stands beside <see cref="KnobTakeWriter"/>, which is shared with another branch (plan/midi/nectar-join.md). Pure.
/// </summary>
public static class KnobValues
{
    /// <summary>Whether a knob is an input of a mixer whose value stands in a list: the song has no <c>gain2</c> of its own.</summary>
    /// <param name="node">The block.</param>
    /// <param name="parameter">The knob: gain2, pan1.</param>
    /// <returns>The input, or null.</returns>
    public static (string Kind, int Input)? ListedInput(BlockNode node, string parameter)
    {
        ArgumentNullException.ThrowIfNull(node);
        return MixChannels.Has(node.Type) && node.Parameters.All(p => p.Name != parameter) ? MixChannels.Of(parameter) : null;
    }

    /// <summary>The list of a mixer with one input changed.</summary>
    /// <param name="node">The mixer.</param>
    /// <param name="input">The input.</param>
    /// <param name="number">Its value.</param>
    /// <returns>The name of the list and its text.</returns>
    public static (string Name, string Value) ListWith(BlockNode node, (string Kind, int Input) input, double number)
    {
        string name = MixChannels.List(input.Kind);
        List<string> items = [.. MixChannels.Items(KnobTakeWriter.ValueOf(node, name))];
        string rest = input.Kind switch { "gain" => "0", "level" => "-12", _ => "c" };
        while (items.Count < input.Input) items.Add(rest);
        items[input.Input - 1] = number.ToString("0.####", CultureInfo.InvariantCulture);
        return (name, "\"" + string.Join(' ', items) + "\"");
    }

    /// <summary>
    /// Writes the last value of knobs that were turned while a take listened, but not in its bars (outside the punch): as plain values, as without a take. A parameter that follows a curve
    /// is left alone, as a knob on it is outside a take.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="context">The language data and the parser.</param>
    /// <param name="turns">What was turned.</param>
    /// <param name="lanes">What the take keeps.</param>
    /// <returns>The song; the same text when nothing has to be written.</returns>
    public static string Beside(string text, SongEditContext context, IReadOnlyList<KnobTurn> turns, IReadOnlyList<KnobLane> lanes)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(turns);
        foreach (IGrouping<(string Block, string Parameter), KnobTurn> knob in turns.GroupBy(t => (t.Block, t.Parameter)).Where(k => lanes.All(l => (l.Block, l.Parameter) != k.Key)))
        {
            AmpleDocument doc = context.Parse(text);
            if (doc.Blocks.FirstOrDefault(b => b.Name == knob.Key.Block) is not { } node) continue;
            KnobTurn last = knob.Last();
            (string name, string value) = ListedInput(node, last.Parameter) is { } input
                ? ListWith(node, input, last.Value) : (last.Parameter, last.Text);
            if (AutomationModel.IsAutomation(CurveCalls.Canonical(KnobTakeWriter.ValueOf(node, name) ?? string.Empty))) continue;
            EditResult set = Edits.SetParameter(doc, node.Name, name, value, context.Spec);
            if (set.Ok) text = Edits.Apply(text, set.Edits);
        }

        return text;
    }
}
