using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The plate with turned knobs over the values of a block in AMPLE Metal: the first six values with a range, those the song writes first. A knob is the slider of the same row in another
/// form: it moves that slider, so it is heard, written and undone in the same way.
/// </summary>
public sealed partial class PropertiesPanel
{
    private const double MostTurned = 70_000;   // a wider range (the ticks of a clip) cannot be set by turning
    private readonly List<Turn> turns = [];
    private Grid? rowsTable;

    // the view ends under a whole row: what is left of the next one stays empty
    private void ShowWholeRows(Border frame)
    {
        double spare = 0;
        if (rowsTable is { IsVisible: true } table && ReferenceEquals(VisualTreeHelper.GetParent(table) is null ? null : scroller.Content, (table.Parent as StackPanel) ?? (object)table))
        {
            double full = Math.Max(0, frame.ActualHeight - 2), bottom = scroller.VerticalOffset + full, at = table.TranslatePoint(default, (UIElement)scroller.Content).Y;
            if (bottom < scroller.ExtentHeight - 0.5)
            {
                foreach (RowDefinition row in table.RowDefinitions)
                {
                    if (at + row.ActualHeight > bottom + 0.5)
                    {
                        spare = bottom - at;
                        break;
                    }

                    at += row.ActualHeight;
                }
            }

            if (spare is < 0 or > 26) spare = 0;   // a tall row (a panel, the steps) is shown as far as it goes
        }

        if (Math.Abs(scroller.Margin.Bottom - spare) > 0.5) scroller.Margin = new Thickness(0, 0, 0, spare);
    }

    private Color knobColour = StudioMaterials.Pink;

    private sealed record Turn(string Name, bool Written, Slider Slider, Action Commit, Func<double, string?> Moved, string Block, Func<double, string> Text, string Range, Action<KnobControl> Learn);

    // the plate, or null when the block has no value with a range
    private Border? KnobPlate()
    {
        if (!StudioMaterials.On || turns.Count == 0) return null;
        List<Turn> shown = [.. turns.OrderBy(t => !t.Written).Take(StudioSizes.PropertyKnobs)];
        shown = [.. turns.Where(shown.Contains)];   // in the order of the rows
        UniformGrid knobs = new() { Columns = Math.Min(3, shown.Count), Margin = new Thickness(8, 12, 8, 10) };
        foreach (Turn turn in shown)
        {
            knobs.Children.Add(KnobOf(turn));
            turn.Slider.Visibility = Visibility.Collapsed;   // the knob is the slider of that row; the number stays to be typed
        }

        Grid face = new();
        face.Children.Add(new Screws());
        face.Children.Add(knobs);
        return new Border
        {
            Margin = new Thickness(4, 4, 4, 4),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = StudioMaterials.Edge.Brush,
            Background = StudioMaterials.StripFace(null),
            Child = face,
        };
    }

    private StackPanel KnobOf(Turn turn)
    {
        Slider slider = turn.Slider;
        double Place() => slider.Maximum > slider.Minimum ? (slider.Value - slider.Minimum) / (slider.Maximum - slider.Minimum) : 0;
        double ValueAt(double place) => slider.Minimum + (place * (slider.Maximum - slider.Minimum));
        KnobControl knob = new() { Width = 62, Height = 62, Accent = knobColour, Position = Place(), ToolTip = $"{turn.Name}: {turn.Range}", HorizontalAlignment = HorizontalAlignment.Center };
        AutomationProperties.SetName(knob, turn.Name);
        turn.Learn(knob);   // the slider is out of sight, and MIDI Learn with it (SongLearn.For, in the row)
        TextBlock value = new() { Text = turn.Text(slider.Value), Foreground = StudioMaterials.CyanBrush, FontFamily = new FontFamily("Consolas"), FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        knob.Moving += place =>
        {
            slider.Value = ValueAt(place);
            if (turn.Moved(slider.Value) is { } now) FuseChainHost.Preview(turn.Block, turn.Name, now);   // heard while it turns
        };
        knob.Returned += () => KnobTape.Back(turn.Block, turn.Name);
        knob.Committed += place =>
        {
            slider.Value = ValueAt(place);
            turn.Commit();
        };
        slider.ValueChanged += (_, _) =>
        {
            knob.Position = Place();   // a knob that is held keeps its own place
            value.Text = turn.Text(slider.Value);
        };
        TextBlock name = new() { Text = turn.Name, Foreground = StudioMaterials.DimInkBrush, FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = turn.Name };
        Border display = new() { Background = StudioMaterials.DisplayBack, CornerRadius = new CornerRadius(3), Padding = new Thickness(6, 1, 6, 2), HorizontalAlignment = HorizontalAlignment.Center, Child = value };
        return new StackPanel { Margin = new Thickness(1, 0, 1, 8), Children = { name, knob, display } };
    }

    // the two screws in the upper corners
    private sealed class Screws : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext)
        {
            StudioMaterials.Screw(drawingContext, new Point(9, 9));
            StudioMaterials.Screw(drawingContext, new Point(Math.Max(9, ActualWidth - 9), 9));
        }
    }
}
