using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The page of the mixer: the strips and under them their sends and effects (<see cref="MixerFxRow"/>), shared by <see cref="MixerStripPlan.Share"/>. When the place is too low for both, the
/// page scrolls as a whole; nothing is cut off a strip.
/// </summary>
internal sealed class MixerPage : ScrollViewer
{
    private readonly Parts parts;

    /// <summary>Initializes a new instance of the <see cref="MixerPage"/> class.</summary>
    /// <param name="mixer">The strips.</param>
    /// <param name="effects">The row under them.</param>
    /// <param name="learn">MIDI Learn over the strips.</param>
    public MixerPage(MixerView mixer, MixerFxRow effects, MixerLearn learn)
    {
        Focusable = false;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;   // the strips scroll sideways themselves
        Content = parts = new Parts(new Grid { Children = { mixer, new MixerAccessibility(mixer), learn } }, effects);
        mixer.PageWheel = delta =>
        {
            if (ScrollableHeight <= 0) return false;
            ScrollToVerticalOffset(VerticalOffset - (delta / 120.0 * 48));
            return true;
        };
    }

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size constraint)
    {
        parts.Room = constraint.Height;
        return base.MeasureOverride(constraint);
    }

    private sealed class Parts : Panel
    {
        private readonly UIElement strips, effects;
        private double room, high;

        public Parts(UIElement strips, UIElement effects)
        {
            this.strips = strips;
            this.effects = effects;
            Children.Add(strips);
            Children.Add(effects);
        }

        // the height of the page as it is seen: inside a ScrollViewer a panel is measured without an end
        public double Room
        {
            set
            {
                if (value == room) return;
                room = value;
                InvalidateMeasure();
            }
        }

        protected override Size MeasureOverride(Size availableSize)
        {
            effects.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            (high, double under) = MixerStripPlan.Share(double.IsFinite(room) ? room : 480, effects.DesiredSize.Height, StudioMaterials.On);
            strips.Measure(new Size(availableSize.Width, high));
            return new Size(double.IsFinite(availableSize.Width) ? availableSize.Width : strips.DesiredSize.Width, high + under);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            strips.Arrange(new Rect(0, 0, finalSize.Width, high));
            effects.Arrange(new Rect(0, high, finalSize.Width, Math.Max(0, finalSize.Height - high)));
            return finalSize;
        }
    }
}
