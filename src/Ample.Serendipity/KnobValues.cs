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
    public static (string Name, string Value) ListWith(BlockNode node, (string Kind, int Input) input, double number) =>
        ListWith(node, input.Kind, new Dictionary<int, double> { [input.Input] = number });

    /// <summary>The list of a mixer with some of its inputs changed.</summary>
    /// <param name="node">The mixer.</param>
    /// <param name="kind">The kind of the list: gain, pan, level.</param>
    /// <param name="numbers">The values, by input.</param>
    /// <returns>The name of the list and its text.</returns>
    public static (string Name, string Value) ListWith(BlockNode node, string kind, IReadOnlyDictionary<int, double> numbers)
    {
        ArgumentNullException.ThrowIfNull(numbers);
        string name = MixChannels.List(kind);
        List<string> items = [.. MixChannels.Items(KnobTakeWriter.ValueOf(node, name))];
        string rest = kind switch { "gain" => "0", "level" => "-12", _ => "c" };
        foreach ((int input, double number) in numbers)
        {
            while (items.Count < input) items.Add(rest);
            items[input - 1] = number.ToString("0.####", CultureInfo.InvariantCulture);
        }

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

/// <summary>The inputs of mixers a take is heard with (Play take). They share a list, so each step has the other inputs where they stand.</summary>
internal sealed class HeardInputs
{
    private readonly Dictionary<(string Block, string Kind), Dictionary<int, double>> turned = [];

    /// <summary>Turns an input, or lets it go.</summary>
    /// <param name="node">The mixer as the song has it.</param>
    /// <param name="input">The input.</param>
    /// <param name="value">Its value, or null: that of the song again.</param>
    /// <returns>The list and its text; no text when no input of it is turned any more.</returns>
    public (string Name, string? Value) Hear(BlockNode node, (string Kind, int Input) input, double? value)
    {
        (string, string) key = (node.Name, input.Kind);
        if (!turned.TryGetValue(key, out Dictionary<int, double>? inputs)) turned[key] = inputs = [];
        if (value is { } number) inputs[input.Input] = number;
        else inputs.Remove(input.Input);
        return inputs.Count == 0 ? (MixChannels.List(input.Kind), null) : KnobValues.ListWith(node, input.Kind, inputs);
    }

    /// <summary>Forgets every input: another take is heard.</summary>
    public void Clear() => turned.Clear();
}
