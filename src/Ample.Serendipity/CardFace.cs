using System.Globalization;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A small dial of the face of a card: its label, how far it is turned (0 to 1) and its value as text.</summary>
/// <param name="Label">The label.</param>
/// <param name="Part">How far it is turned.</param>
/// <param name="Value">The value.</param>
public sealed record CardFaceItem(string Label, double Part, string Value)
{
    /// <summary>Gets the property the dial turns (empty: only shown).</summary>
    public string Property { get; init; } = string.Empty;

    /// <summary>Gets the lowest value.</summary>
    public double Min { get; init; }

    /// <summary>Gets the highest value.</summary>
    public double Max { get; init; } = 1;

    /// <summary>Gets the decimals the value is written with.</summary>
    public int Decimals { get; init; }

    /// <summary>Gets whether the range is logarithmic.</summary>
    public bool Log { get; init; }
}

/// <summary>
/// The face of a component's card on the board (plan/native-studio-gaps.md F5, the web's card face of <c>component-ui.js</c>): the first knobs and sliders of its layout as
/// small dials with their values, read from the song; a double click on the card opens the controls window to turn them.
/// </summary>
public static class CardFace
{
    /// <summary>The value of a dial at a part of its turn (0 to 1), as it is written: in its range, on its decimals, logarithmic where the range is.</summary>
    /// <param name="item">The dial.</param>
    /// <param name="part">The part of the turn.</param>
    /// <returns>The value as text.</returns>
    public static string ValueAt(CardFaceItem item, double part)
    {
        ArgumentNullException.ThrowIfNull(item);
        double p = Math.Clamp(double.IsFinite(part) ? part : 0, 0, 1);
        double value = item.Log && item.Min > 0 && item.Max > item.Min ? item.Min * Math.Pow(item.Max / item.Min, p) : item.Min + ((item.Max - item.Min) * p);
        value = Math.Clamp(Math.Round(value, Math.Clamp(item.Decimals, 0, 6)), Math.Min(item.Min, item.Max), Math.Max(item.Min, item.Max));
        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>The most dials a card shows.</summary>
    public const int MaxItems = 4;

    /// <summary>The dials of a block: the knobs and sliders of its component's layout, in order (also inside rows and groups), at most <see cref="MaxItems"/>.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="node">The block.</param>
    /// <param name="template">Its template.</param>
    public static IReadOnlyList<CardFaceItem> Of(AmpleDocument? doc, BlockNode node, TemplateSpec template)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(template);
        if (ComponentLayout.DefinitionOf(doc, node, template) is not { } component) return [];
        IReadOnlyList<ComponentUiNode> layout = ComponentUiReader.Effective(component).Panel;
        if (!ComponentLayout.UsesLayout(layout)) return [];
        Dictionary<string, ComponentProperty> properties = component.Properties.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last(), StringComparer.Ordinal);
        Dictionary<string, string> written = node.Parameters.GroupBy(p => p.Name).ToDictionary(g => g.Key, g => g.Last().Value, StringComparer.Ordinal);
        List<CardFaceItem> items = [];
        void Walk(IReadOnlyList<ComponentUiNode> nodes)
        {
            foreach (ComponentUiNode n in nodes)
            {
                if (items.Count >= MaxItems) return;
                if (n.Kind is "knob" or "slider" && n.Property is { } name && properties.TryGetValue(name, out ComponentProperty? p))
                {
                    (double min, double max, _, int decimals, bool log) = ComponentLayout.RangeOf(p);
                    string text = written.TryGetValue(name, out string? v) ? v : p.Default ?? string.Empty;
                    double value = ComponentLayout.NumberOf(text, min);
                    double part = max > min ? (log && min > 0 && value > 0 ? Math.Log(value / min) / Math.Log(max / min) : (value - min) / (max - min)) : 0;
                    items.Add(new CardFaceItem(n.Label ?? name, Math.Clamp(part, 0, 1), Math.Round(value, decimals).ToString(CultureInfo.InvariantCulture))
                    {
                        Property = name,
                        Min = min,
                        Max = max,
                        Decimals = decimals,
                        Log = log,
                    });
                }

                if (n.Children.Count > 0) Walk(n.Children);
            }
        }

        Walk(layout);
        return items;
    }
}

/// <summary>
/// What a turned dial lets the live chain hear (F5.1): each new value while it turns (the same value again is nothing), and the written value again when the turn
/// is given up (Esc, the mouse taken away). The chain itself limits how often a component instance is expanded (<c>FuseChainHost.PreviewInstance</c>, 24 a second).
/// </summary>
public sealed class DialAudition
{
    private string? start;
    private string? heard;

    /// <summary>A turn starts at the written value.</summary>
    /// <param name="written">The value as the song writes it.</param>
    public void Begin(string written)
    {
        start = written;
        heard = written;
    }

    /// <summary>The dial moved to a value.</summary>
    /// <param name="value">The value as it would be written.</param>
    /// <returns>The value to hear, or null when nothing new is to be heard.</returns>
    public string? Moved(string value)
    {
        if (start is null || value == heard) return null;
        heard = value;
        return value;
    }

    /// <summary>The turn is given up.</summary>
    /// <returns>The written value to hear again, or null when the chain already hears it.</returns>
    public string? Cancelled()
    {
        string? back = start is not null && heard != start ? start : null;
        start = heard = null;
        return back;
    }

    /// <summary>The dial is let go: its value is written (the chain takes it from the text).</summary>
    public void Released() => start = heard = null;
}
