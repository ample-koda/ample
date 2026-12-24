using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity;

/// <summary>The value of a control that MIDI Learn can turn (<see cref="KnobLearn.Attach(FrameworkElement, LearnTarget, LearnValue)"/>). A place is 0 to 1.</summary>
/// <param name="Get">Gives the place now; right after <paramref name="Set"/> it is the new one.</param>
/// <param name="Set">Moves it: shown and heard at once, written nowhere.</param>
/// <param name="Land">Writes what was set, as one step of Undo; nothing when nothing changed.</param>
public sealed record LearnValue(Func<double> Get, Action<double> Set, Action Land)
{
    /// <summary>Gets what gives the reason it cannot be changed now, or null.</summary>
    public Func<string?>? Refused { get; init; }

    /// <summary>Gets a value indicating whether it is on or off: a button switches it, and every change is written at once.</summary>
    public bool IsSwitch { get; init; }

    /// <summary>Gets what gives the value with its unit, for the list of mappings.</summary>
    public Func<string>? Text { get; init; }

    /// <summary>Gets the values the places stand for (<see cref="ParameterRange.ValueOf"/>), or null when they are not known.</summary>
    public ParameterRange? Range { get; init; }
}

/// <summary>A control on the screen that can be learned. The control holds it, so it goes with the control.</summary>
/// <param name="element">The control.</param>
/// <param name="target">What it turns.</param>
internal abstract class LearnSpot(FrameworkElement element, LearnTarget target)
{
    private static readonly DependencyProperty SpotProperty = DependencyProperty.RegisterAttached("Spot", typeof(LearnSpot), typeof(LearnSpot));

    /// <summary>Gets the control.</summary>
    public FrameworkElement Element { get; } = element;

    /// <summary>Gets or sets what it turns.</summary>
    public LearnTarget Target { get; set; } = target;

    /// <summary>Gets a value indicating whether it can be turned now.</summary>
    public virtual bool IsThere => Element.IsEnabled;

    /// <summary>Gets a value indicating whether it is on or off.</summary>
    public virtual bool IsSwitch => false;

    /// <summary>Gets the values its places stand for, or null.</summary>
    public abstract ParameterRange? Range { get; }

    /// <summary>Gets the place, 0 to 1.</summary>
    public abstract double Place { get; }

    /// <summary>Gets the value, when <see cref="Range"/> is known.</summary>
    public abstract double Value { get; }

    /// <summary>Gets the value with its unit, or null.</summary>
    public abstract string? Text { get; }

    /// <summary>The spot of a control, or null.</summary>
    /// <param name="control">The control.</param>
    /// <returns>The spot.</returns>
    public static LearnSpot? Of(DependencyObject control) => (LearnSpot?)control.GetValue(SpotProperty);

    /// <summary>Gives the control its spot.</summary>
    public void Keep() => Element.SetValue(SpotProperty, this);

    /// <summary>A MIDI control turns it.</summary>
    /// <param name="place">0 to 1.</param>
    /// <returns>False when it was refused.</returns>
    public abstract bool Drive(double place);

    /// <summary>Writes what was turned and still waits.</summary>
    public abstract void Land();

    /// <summary>Shows where learning is and whether it is mapped.</summary>
    /// <param name="learning">A word while it is learned, or null.</param>
    /// <param name="mapped">Whether a control is mapped to it.</param>
    /// <param name="about">The words for its tooltip.</param>
    public abstract void Show(string? learning, bool mapped, string about);
}

/// <summary>A knob of a block panel; it has its own mouse, key and dot.</summary>
internal sealed class KnobSpot : LearnSpot
{
    private readonly Knob knob;

    /// <summary>Initializes a new instance of the <see cref="KnobSpot"/> class.</summary>
    /// <param name="knob">The knob.</param>
    /// <param name="target">Its parameter.</param>
    public KnobSpot(Knob knob, LearnTarget target)
        : base(knob, target)
    {
        this.knob = knob;
        Range = new ParameterRange(knob.Min, knob.Max, knob.Unit, knob.Decimals, knob.Log);
    }

    /// <inheritdoc/>
    public override ParameterRange? Range { get; }

    /// <inheritdoc/>
    public override double Place => EffectMath.Normalize(knob.Value, knob.Min, knob.Max, knob.Log);

    /// <inheritdoc/>
    public override double Value => knob.Value;

    /// <inheritdoc/>
    public override string? Text => knob.Text;

    /// <inheritdoc/>
    public override bool Drive(double place)
    {
        knob.Drive(place);
        return true;
    }

    /// <inheritdoc/>
    public override void Land() => knob.Land();

    /// <inheritdoc/>
    public override void Show(string? learning, bool mapped, string about)
    {
        (knob.LearnState, knob.IsMapped) = (learning, mapped);
        if (knob.PlainTip is { } tip) knob.ToolTip = tip + "; " + about;
    }
}

/// <summary>Any other control: it gets the menu, Shift and a right click, the L key, the dot and the words in its tooltip.</summary>
internal sealed class ControlSpot : LearnSpot
{
    private const int SayAgainMs = 2000;

    private readonly DispatcherTimer rest;
    private LearnValue value;
    private ContextMenu? menu;
    private LearnMark? mark;
    private string plainTip = string.Empty;
    private string? ownTip;   // the tooltip as it was made here
    private bool gone;   // taken off the screen: a view that was made again leaves its old controls behind
    private (string Why, long At)? refused;

    /// <summary>Initializes a new instance of the <see cref="ControlSpot"/> class.</summary>
    /// <param name="element">The control.</param>
    /// <param name="target">What it turns.</param>
    /// <param name="value">Its value.</param>
    public ControlSpot(FrameworkElement element, LearnTarget target, LearnValue value)
        : base(element, target)
    {
        this.value = value;
        rest = new DispatcherTimer(DispatcherPriority.Background, element.Dispatcher) { Interval = TimeSpan.FromMilliseconds(450) };
        rest.Tick += (_, _) => Land();
        element.PreviewMouseRightButtonUp += (_, e) =>
        {
            if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) return;
            KnobLearn.Ask(Target);
            e.Handled = true;
        };
        element.PreviewMouseLeftButtonDown += (_, e) => e.Handled |= Picked();
        element.KeyDown += (_, e) =>
        {
            if (e.Handled || e.OriginalSource is TextBoxBase || !KnobLearn.IsLearnKey(e.Key, Keyboard.Modifiers)) return;
            KnobLearn.Ask(Target);
            e.Handled = true;
        };
        element.Loaded += (_, _) =>
        {
            gone = false;
            KnobLearn.Paint(this);
        };
        element.Unloaded += (_, _) =>
        {
            gone = true;
            Land();
            if (mark is not null) (VisualTreeHelper.GetParent(mark) as AdornerLayer)?.Remove(mark);
            mark = null;
        };
        Use(target, value);
    }

    /// <inheritdoc/>
    public override bool IsThere => !gone && Element.IsEnabled;

    /// <inheritdoc/>
    public override bool IsSwitch => value.IsSwitch;

    /// <inheritdoc/>
    public override ParameterRange? Range => value.Range;

    /// <inheritdoc/>
    public override double Place => value.Get() is var place && double.IsFinite(place) ? Math.Clamp(place, 0, 1) : 0;

    /// <inheritdoc/>
    public override double Value => value.Range?.ValueOf(Place) ?? Place;

    /// <inheritdoc/>
    public override string? Text => value.Text?.Invoke() ?? value.Range?.TextOf(Place);

    /// <summary>The control turns something else from now on, or has another menu or tooltip.</summary>
    /// <param name="target">What it turns.</param>
    /// <param name="to">Its value.</param>
    public void Use(LearnTarget target, LearnValue to)
    {
        Land();   // what was turned belongs to the value of before
        (Target, value) = (target, to);
        if (Element.ToolTip as string != ownTip || ownTip is null) plainTip = Element.ToolTip as string ?? string.Empty;
        if (Element.ContextMenu is { } has && ReferenceEquals(has, menu)) return;
        menu = Element.ContextMenu ??= new ContextMenu();
        LearnMenu.Into(menu, () => Target);
    }

    /// <summary>A click while a control is picked (MIDI Mappings, MIDI Learn).</summary>
    /// <returns>True when it was one.</returns>
    public bool Picked()
    {
        if (!KnobLearn.Picking) return false;
        KnobLearn.Learn(Target);
        return true;
    }

    /// <inheritdoc/>
    public override bool Drive(double place)
    {
        if (value.Refused?.Invoke() is { } why)
        {
            long now = KnobLearn.Now();
            if (refused is not { } said || said.Why != why || now - said.At >= SayAgainMs) KnobLearn.Tell(why);
            refused = (why, now);   // a knob sends a hundred values a second: the reason is said once
            return false;
        }

        refused = null;
        double to = double.IsFinite(place) ? Math.Clamp(place, 0, 1) : 0;
        if (value.IsSwitch)
        {
            bool on = to >= 0.5;
            if (on == Place >= 0.5) return true;
            value.Set(on ? 1 : 0);
            value.Land();
            return true;
        }

        value.Set(to);
        rest.Stop();
        rest.Start();   // one change when the control rests
        return true;
    }

    /// <inheritdoc/>
    public override void Land()
    {
        if (!rest.IsEnabled) return;
        rest.Stop();
        value.Land();
    }

    /// <inheritdoc/>
    public override void Show(string? learning, bool mapped, string about)
    {
        if (Element.ToolTip as string is { } tip && tip != ownTip) plainTip = tip;   // the view gave it another one meanwhile
        ownTip = plainTip.Length > 0 ? plainTip + "; " + about : char.ToUpperInvariant(about[0]) + about[1..];
        Element.ToolTip = ownTip;
        AutomationProperties.SetHelpText(Element, mapped ? "Mapped" : string.Empty);
        if (mark is null && (mapped || learning is not null) && AdornerLayer.GetAdornerLayer(Element) is { } layer) layer.Add(mark = new LearnMark(Element));
        mark?.Show(learning is not null, mapped);
    }

    /// <summary>The dot of a mapped control, and a line around the one that is learned.</summary>
    private sealed class LearnMark : Adorner
    {
        private bool learning;
        private bool mapped;

        public LearnMark(UIElement on)
            : base(on) => IsHitTestVisible = false;

        public void Show(bool isLearning, bool isMapped)
        {
            if ((learning, mapped) == (isLearning, isMapped)) return;
            (learning, mapped) = (isLearning, isMapped);
            InvalidateVisual();
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            Size size = AdornedElement.RenderSize;
            Brush accent = NeonParts.Brush(this, "Accent");
            if (learning && size is { Width: > 2, Height: > 2 }) drawingContext.DrawRectangle(null, new Pen(accent, 2), new Rect(1, 1, size.Width - 2, size.Height - 2));
            if (mapped) drawingContext.DrawEllipse(accent, null, new Point(Math.Max(3, size.Width - 4), 4), 2.5, 2.5);
        }
    }
}
