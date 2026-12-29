using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The signs on the keys of the app ("▶ Play", "Tools ▾"): the content of a key stays that text, for its name and its tests, and the sign in it is drawn as a shape. As a letter
/// it has another size and height in every font, and in a font without it a hole stays and the word is off the middle of its key. The styles of <see cref="Button"/> and
/// ToggleButton have <see cref="Selector"/>; a text without a sign, or with an underscore for its access key, is drawn as before.
/// </summary>
internal sealed class KeySigns : DataTemplateSelector
{
    /// <summary>The one selector.</summary>
    public static readonly KeySigns Selector = new();

    private static readonly DataTemplate Face = Make();

    // in a box of 10 x 10
    private static readonly Dictionary<char, Geometry> Shapes = new()
    {
        ['▶'] = Of("M2,0.5 L9.5,5 L2,9.5 Z"),
        ['■'] = Of("M1,1 H9 V9 H1 Z"),
        ['●'] = Of("M5,0.8 A4.2,4.2 0 1 1 4.99,0.8 Z"),
        ['▾'] = Of("M1.5,3 H8.5 L5,7.5 Z"),
        ['▸'] = Of("M3,1.5 L7.5,5 L3,8.5 Z"),
    };

    private KeySigns()
    {
    }

    /// <summary>Takes a text apart in the sign before it, the words and the sign after it.</summary>
    /// <param name="text">The text of a key.</param>
    /// <returns>The parts; a sign is null when there is none, and both are when the text is drawn as it is.</returns>
    public static (char? Before, string Words, char? After) Parts(string? text)
    {
        if (string.IsNullOrEmpty(text) || text.Contains('_', StringComparison.Ordinal)) return (null, text ?? string.Empty, null);
        char? before = Shapes.ContainsKey(text[0]) && (text.Length == 1 || text[1] == ' ') ? text[0] : null;
        string rest = before is null ? text : text[1..].TrimStart();
        char? after = rest.Length > 1 && rest[^2] == ' ' && Shapes.ContainsKey(rest[^1]) ? rest[^1] : null;
        return (before, after is null ? rest : rest[..^1].TrimEnd(), after);
    }

    /// <inheritdoc/>
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is string text && Parts(text) is not (null, _, null) ? Face : null;

    private static DataTemplate Make()
    {
        DataTemplate made = new() { VisualTree = new FrameworkElementFactory(typeof(Row)) };
        made.Seal();
        return made;
    }

    private static Geometry Of(string path) => StaticFrozen.Of(Geometry.Parse(path));

    /// <summary>A sign, the words and a sign beside each other; it follows the text of the key.</summary>
    internal sealed class Row : StackPanel
    {
        /// <summary>Initializes a new instance of the <see cref="Row"/> class.</summary>
        public Row()
        {
            Orientation = Orientation.Horizontal;
            DataContextChanged += (_, _) => Fill();
        }

        private void Fill()
        {
            Children.Clear();
            (char? before, string words, char? after) = Parts(DataContext as string);
            if (before is { } first) Children.Add(new Sign(Shapes[first]));
            if (words.Length > 0) Children.Add(new Words { Text = words, Margin = new Thickness(before is null ? 0 : 6, 0, after is null ? 0 : 6, 0), VerticalAlignment = VerticalAlignment.Center });
            if (after is { } last) Children.Add(new Sign(Shapes[last]));
        }
    }

    // the key has the name; a second one inside it would be found beside it
    private sealed class Words : TextBlock
    {
        protected override AutomationPeer? OnCreateAutomationPeer() => null;
    }

    private sealed class Sign : FrameworkElement
    {
        private static readonly DependencyProperty InkProperty = TextElement.ForegroundProperty.AddOwner(
            typeof(Sign), new FrameworkPropertyMetadata(Brushes.White, FrameworkPropertyMetadataOptions.Inherits | FrameworkPropertyMetadataOptions.AffectsRender));

        private readonly Geometry shape;

        public Sign(Geometry shape)
        {
            this.shape = shape;
            Width = Height = 10;
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
        }

        protected override void OnRender(DrawingContext drawingContext) => drawingContext.DrawGeometry((Brush)GetValue(InkProperty), null, shape);
    }
}
