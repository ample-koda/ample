using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The sections of a guitar in their order, as clips in the colour of the block: as wide as their bars, with the strokes they play. It is there only when the song has sections.</summary>
internal sealed class StrumSections : Panel
{
    private const double Least = 64;
    private double room = 760;
    private bool low;

    // a low panel shows the names alone: the room goes to the steps
    private double Tall => low ? 18 : 36;

    /// <summary>Raised when a section is clicked: the pattern it plays.</summary>
    public event Action<string>? Chosen;

    /// <summary>Shows sections.</summary>
    /// <param name="model">What the editor shows.</param>
    /// <param name="colour">The colour of the block.</param>
    /// <param name="menuOf">The menu of a section, or null for a song that cannot be changed.</param>
    public void Show(StrumModel model, Color? colour, Func<int, ContextMenu>? menuOf)
    {
        ArgumentNullException.ThrowIfNull(model);
        Children.Clear();
        foreach ((int index, PatternSection section, int start) in DrumPatternSet.Ranges(model.Sections))
        {
            string text = section.Name == DrumPatternSet.Main ? model.Main : model.Patterns.FirstOrDefault(p => p.Name == section.Name)?.Grid ?? string.Empty;
            string bars = section.Bars == 1 ? "1 bar" : section.Bars.ToString(CultureInfo.InvariantCulture) + " bars";
            string word = StepEditors.Word(section.Name);
            SectionClip clip = new()
            {
                Section = section,
                Text = word + " · " + bars,
                Strokes = StepPatterns.ParseStrum(text, model.Width).Bars,
                Colour = colour,
                IsChosen = section.Name == model.Current,
                ToolTip = $"Bar {start}: {word}, {bars}. Click to show its pattern; right-click for its bars, its place and more.",
                ContextMenu = menuOf?.Invoke(index),
            };
            AutomationProperties.SetName(clip, $"Section {index + 1}: {word}, {bars}");
            clip.Click += (_, _) => Chosen?.Invoke(section.Name);
            Children.Add(clip);
        }

        Visibility = Children.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        InvalidateMeasure();
    }

    /// <summary>Gives the sections their width.</summary>
    /// <param name="width">The width.</param>
    /// <param name="flat">Whether there is room for the names alone.</param>
    public void Fit(double width, bool flat)
    {
        if (width <= 0 || (flat == low && Math.Abs(width - room) < 0.5)) return;
        (room, low) = (width, flat);
        InvalidateMeasure();
    }

    /// <summary>The widths of sections: by their bars, each wide enough to read, and together the room as long as it goes.</summary>
    /// <param name="bars">The bars of each.</param>
    /// <param name="room">The room.</param>
    internal static IReadOnlyList<double> Widths(IReadOnlyList<int> bars, double room)
    {
        ArgumentNullException.ThrowIfNull(bars);
        double[] widths = new double[bars.Count];
        double left = room - 8 - (2 * (bars.Count - 1)), all = bars.Sum(b => (double)b);
        // the short ones first: what they take more than their share, the long ones give
        foreach (int i in Enumerable.Range(0, bars.Count).OrderBy(i => bars[i]))
        {
            widths[i] = Math.Max(Least, Math.Floor(left * bars[i] / all));
            left -= widths[i];
            all -= bars[i];
        }

        return widths;
    }

    private IReadOnlyList<double> WidthsNow() => Widths([.. Children.OfType<SectionClip>().Select(c => c.Section.Bars)], room);

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        if (Children.Count == 0) return default;
        IReadOnlyList<double> widths = WidthsNow();
        for (int i = 0; i < widths.Count; i++) Children[i].Measure(new Size(widths[i], Tall));
        return new Size(8 + widths.Sum() + (2 * (widths.Count - 1)), Tall + 8);
    }

    /// <inheritdoc/>
    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 4;
        IReadOnlyList<double> widths = WidthsNow();
        for (int i = 0; i < widths.Count; i++)
        {
            Children[i].Arrange(new Rect(x, 4, widths[i], Tall));
            x += widths[i] + 2;
        }

        return finalSize;
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext dc)
    {
        ArgumentNullException.ThrowIfNull(dc);
        Rect r = new(0, 0, ActualWidth, ActualHeight);
        if (StudioMaterials.On) StudioMaterials.Well(dc, r);
    }

    /// <summary>One section.</summary>
    internal sealed class SectionClip : Button
    {
        private const double HeadHeight = 17;

        /// <summary>Initializes a new instance of the <see cref="SectionClip"/> class.</summary>
        public SectionClip()
        {
            OverridesDefaultStyle = true;
            Template = null;
            FocusVisualStyle = null;
            Cursor = Cursors.Hand;
        }

        /// <summary>Gets the section.</summary>
        public required PatternSection Section { get; init; }

        /// <summary>Gets the name and the bars.</summary>
        public required string Text { get; init; }

        /// <summary>Gets the bars of its pattern.</summary>
        public required IReadOnlyList<string> Strokes { get; init; }

        /// <summary>Gets the colour of the block, or null outside AMPLE Metal.</summary>
        public Color? Colour { get; init; }

        /// <summary>Gets whether the steps below are those of its pattern.</summary>
        public bool IsChosen { get; init; }

        /// <inheritdoc/>
        protected override Size MeasureOverride(Size constraint) => constraint;

        /// <inheritdoc/>
        protected override void OnIsKeyboardFocusedChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnIsKeyboardFocusedChanged(e);
            InvalidateVisual();
        }

        /// <inheritdoc/>
        protected override void OnRender(DrawingContext drawingContext)
        {
            ArgumentNullException.ThrowIfNull(drawingContext);
            DrawingContext dc = drawingContext;
            Rect r = new(0.5, 0.5, Math.Max(0, ActualWidth - 1), Math.Max(0, ActualHeight - 1));
            if (r.Width < 8 || r.Height < HeadHeight) return;
            bool metal = StudioMaterials.On;
            Color own = StrumLook.Of(Colour);
            Brush marks = metal ? StudioMaterials.Solid(StudioMaterials.Mix(own, Colors.White, 0.45)) : StrumLook.Dim;
            if (metal)
            {
                dc.DrawRoundedRectangle(StudioMaterials.ClipBody(own), null, r, 3, 3);
                dc.DrawRoundedRectangle(StudioMaterials.HeadFace(own), null, new Rect(r.X, r.Y, r.Width, HeadHeight), 3, 3);
            }
            else
            {
                dc.DrawRoundedRectangle(IsChosen ? StrumLook.ChosenBack : StrumLook.WellBack, null, r, 3, 3);
            }

            Typeface face = new(TextElement.GetFontFamily(this), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
            Brush ink = metal ? StudioMaterials.DarkInkBrush : StrumLook.Ink;
            double pixels = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            FormattedText name = new(Text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, 11, ink, pixels)
            {
                MaxTextWidth = Math.Max(1, r.Width - 12),
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            dc.DrawText(name, new Point(r.X + 6, r.Y + 1));
            Marks(dc, r, marks);
            Pen edge = metal ? IsChosen ? StudioMaterials.ChosenClip : StudioMaterials.Edge : IsChosen ? StrumLook.Now : StrumLook.Rim;
            dc.DrawRoundedRectangle(null, edge, r, 3, 3);
            if (IsKeyboardFocused) dc.DrawRoundedRectangle(null, StrumLook.Focus, new Rect(r.X + 2.5, r.Y + 2.5, r.Width - 5, r.Height - 5), 2, 2);
        }

        // the strokes of the section, a soft one lower; a section of very many bars has no room for each and shows none
        private void Marks(DrawingContext dc, Rect r, Brush ink)
        {
            if (Strokes.Count == 0 || r.Height < HeadHeight + 8) return;
            int width = Strokes[0].Length, all = Section.Bars * width;
            double step = (r.Width - 8) / all, middle = r.Y + HeadHeight + ((r.Height - HeadHeight) / 2);
            if (step < 1.5) return;
            for (int i = 0; i < all; i++)
            {
                char c = Strokes[i / width % Strokes.Count][i % width];
                double high = c switch { 'D' or 'U' => 7, 'd' or 'u' => 4, _ => 0 };
                if (high > 0) dc.DrawRectangle(ink, null, new Rect(r.X + 4 + (i * step), middle - (high / 2), Math.Max(1, step * 0.6), high));
            }
        }
    }
}
