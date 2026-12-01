using System.Globalization;
using Ample.Language;

namespace Ample.Stairway;

/// <summary>A small dial of the face of a card: its label, how far it is turned (0 to 1) and its value as text.</summary>
/// <param name="Label">The label.</param>
/// <param name="Part">How far it is turned.</param>
/// <param name="Value">The value.</param>
public sealed record CardFaceItem(string Label, double Part, string Value);

/// <summary>
/// The face of a component's card on the board (plan/native-studio-gaps.md F5, the web's card face of <c>component-ui.js</c>): the first knobs and sliders of its layout as
/// small dials with their values, read from the song; a double click on the card opens the controls window to turn them.
/// </summary>
public static class CardFace
{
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
                    items.Add(new CardFaceItem(n.Label ?? name, Math.Clamp(part, 0, 1), Math.Round(value, decimals).ToString(CultureInfo.InvariantCulture)));
                }

                if (n.Children.Count > 0) Walk(n.Children);
            }
        }

        Walk(layout);
        return items;
    }
}
