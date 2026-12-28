using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Media;

namespace Ample.Serendipity.Startup;

/// <summary>A picture of the start that is drawn from the state of now, and that says in words what it shows.</summary>
/// <param name="ink">What it draws with.</param>
internal abstract class StartPicture(StartInk ink) : FrameworkElement
{
    /// <summary>Gets or sets the time in milliseconds of the picture.</summary>
    internal double Now { get; set; }

    /// <summary>Gets what it draws with.</summary>
    protected StartInk Ink { get; } = ink;

    /// <summary>Gets the pixels per unit, for text.</summary>
    protected double Dpi => VisualTreeHelper.GetDpi(this).PixelsPerDip;

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(FrameworkElement owner) : FrameworkElementAutomationPeer(owner)
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Image;

        protected override string GetClassNameCore() => "StartPicture";
    }
}

/// <summary>The word AMPLE: a letter for each step, and Koda when it is its turn.</summary>
/// <param name="ink">What it draws with.</param>
/// <param name="flow">The start.</param>
internal sealed class WordPicture(StartInk ink, StartFlow flow) : StartPicture(ink)
{
    private const double Wide = 600, High = 270, Above = 92;

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = Math.Min(1, availableSize.Width / Wide);
        return new Size(Wide * scale, High * scale);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        double scale = ActualWidth / Wide;
        bool koda = flow.Look == StartLook.Koda;
        drawingContext.PushTransform(new MatrixTransform(scale, 0, 0, scale, 20 * scale, (koda ? Above : 50) * scale));
        double Part(int i)
        {
            if (flow.LetterFrom(i) is not { } from || Now < from) return 0;
            return flow.Still || koda ? 1 : StartInk.Ease((Now - from) / StartFlow.DrawMs);
        }

        double Lift(int i) => !koda || flow.Still || flow.LetterFrom(i) is not { } from ? 0 : Math.Sin(Math.Clamp((Now - from) / 220, 0, 1) * Math.PI) * 7;
        Ink.Word(drawingContext, Part, Math.Min(flow.Step, 4), Lift, note: !koda && Part(4) > 0);
        if (koda) Hopper(drawingContext);
        drawingContext.Pop();
    }

    private void Hopper(DrawingContext dc)
    {
        double from = flow.LetterFrom(0) ?? Now;
        KodaPlace at = KodaPath.OnLetters(Now, from, [.. Enumerable.Range(0, 5).Select(flow.LetterFrom)], flow.Still);
        double squash = 0;
        bool wink = false;
        if (!flow.Still && !at.Hops)
        {
            if (!at.Home && at.Waits > 450) squash = Math.Abs(Math.Sin((at.Waits - 450) / 200)) * 0.8;   // it taps while a step takes long
            else if (at.Waits < KodaPath.LandMs) squash = 0.8;
            wink = !at.Home && at.Waits > 1400 && at.Waits % 2600 < 350;
        }

        Ink.Koda(dc, at.X, at.Y, 1.08, squash, wink);
    }
}

/// <summary>The word in a corner, whole.</summary>
/// <param name="ink">What it draws with.</param>
internal sealed class SmallWord(StartInk ink) : StartPicture(ink)
{
    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize) => new(130, 40);

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        drawingContext.PushTransform(new ScaleTransform(130.0 / 560, 130.0 / 560));
        Ink.Word(drawingContext, _ => 1, -1, null, note: true);
        drawingContext.Pop();
    }
}

/// <summary>How far a project is, in one of four looks. All four read the same steps.</summary>
/// <param name="ink">What it draws with.</param>
/// <param name="look">The look.</param>
/// <param name="load">Gives the load.</param>
/// <param name="still">Whether nothing moves.</param>
internal sealed class LoadPicture(StartInk ink, LoadLook look, Func<LoadProgress> load, bool still) : StartPicture(ink)
{
    private const double EaseMs = 300;
    private static readonly double[] Heights = [88, 72, 56, 64, 40];

    /// <summary>Gets or sets when the load began: Koda stands on the first key from there.</summary>
    internal double From { get; set; }

    /// <summary>Gets a value indicating whether it moves while nothing happens (Koda who taps).</summary>
    internal bool AlwaysMoves => look == LoadLook.Keys && !still;

    private Size Field => look switch
    {
        LoadLook.Blocks => new(580, 150),
        LoadLook.Notes => new(580, 140),
        LoadLook.Keys => new(520, 176),
        _ => new(320, 160),
    };

    /// <inheritdoc/>
    protected override Size MeasureOverride(Size availableSize)
    {
        double scale = Math.Min(1, availableSize.Width / Field.Width);
        return new Size(Field.Width * scale, Field.Height * scale);
    }

    /// <inheritdoc/>
    protected override void OnRender(DrawingContext drawingContext)
    {
        double scale = ActualWidth / Field.Width;
        drawingContext.PushTransform(new ScaleTransform(scale, scale));
        Action<DrawingContext, LoadProgress> draw = look switch
        {
            LoadLook.Blocks => Blocks,
            LoadLook.Notes => Notes,
            LoadLook.Keys => Keys,
            _ => List,
        };
        draw(drawingContext, load());
        drawingContext.Pop();
    }

    // how much of the mark of a step is there
    private double Part(LoadProgress at, int step) => at.EndOf(step) is not { } end ? 0 : still ? 1 : StartInk.Ease((Now - end) / EaseMs);

    private void Blocks(DrawingContext dc, LoadProgress at)
    {
        for (int i = 0; i < StepNames.Load.Length; i++)
        {
            double x = 4 + (i * 118), y = i % 2 == 0 ? 14 : 66, next = i % 2 == 0 ? 66 : 14, part = Part(at, i);
            Brush rim = part > 0 ? Ink.StepFills[i] : Ink.Line;
            if (i < 4 && part > 0)
            {
                Geometry cable = StartInk.Frozen(string.Create(System.Globalization.CultureInfo.InvariantCulture,
                    $"M{x + 100} {y + 34}C{x + 112} {y + 34} {x + 106} {next + 34} {x + 118} {next + 34}"));
                StartInk.Trace(dc, cable, StartInk.LengthOf(cable), Ink.StepFills[i], 4, part);
            }

            dc.DrawRoundedRectangle(Ink.Panel, new Pen(rim, i == at.At ? 2.5 : 1.5), new Rect(x, y, 100, 68), 6, 6);
            dc.DrawLine(new Pen(rim, 5), new Point(x + 2, y + 3), new Point(x + 98, y + 3));
            string[] words = StepNames.Load[i].Split(' ');
            Brush text = i <= at.At ? Ink.Text : Ink.Muted;
            dc.DrawText(StartInk.Said(words[0], 16, text, Dpi), new Point(x + 12, y + 14));
            dc.DrawText(StartInk.Said(words[1], 16, text, Dpi), new Point(x + 12, y + 35));
        }
    }

    private void Notes(DrawingContext dc, LoadProgress at)
    {
        Pen line = new(Ink.Line, 2);
        for (int y = 40; y <= 104; y += 16) dc.DrawLine(line, new Point(6, y), new Point(574, y));
        for (int i = 0; i < StepNames.Load.Length; i++)
        {
            double part = Part(at, i), x = 70 + (i * 108), y = Heights[i] - (part > 0 ? (1 - part) * 30 : 0);
            if (part <= 0 && i != at.At) continue;
            bool whole = part > 0;
            Pen? rim = whole ? null : new Pen(Ink.Text, 2.5);
            dc.PushOpacity(whole ? part : 1);
            dc.PushTransform(new RotateTransform(-20, x, y));
            dc.DrawEllipse(whole ? Ink.StepFills[i] : null, rim, new Point(x, y), 13, 9.5);
            dc.Pop();
            Pen stem = whole ? StartInk.Round(Ink.StepFills[i], 5) : new Pen(Ink.Text, 2.5);
            dc.DrawLine(stem, new Point(x + 11, y - 4), new Point(x + 11, y - 40));
            if (whole)
            {
                StreamGeometry flag = new();
                using (StreamGeometryContext to = flag.Open())
                {
                    to.BeginFigure(new Point(x + 11, y - 40), false, false);
                    to.QuadraticBezierTo(new Point(x + 25, y - 35), new Point(x + 27, y - 20), true, true);
                }

                dc.DrawGeometry(null, stem, flag);
            }

            dc.Pop();
        }
    }

    private void Keys(DrawingContext dc, LoadProgress at)
    {
        KodaPlace koda = KodaPath.OnKeys(Now, From, [.. Enumerable.Range(0, 5).Select(at.EndOf)]);
        int stands = koda.Hops ? -1 : (int)koda.X;
        SolidColorBrush white = new(Color.FromRgb(0xE8, 0xE3, 0xEE)), black = new(Color.FromRgb(0x17, 0x12, 0x1C)), under = new(Color.FromArgb(0x33, 0, 0, 0));
        static double X(double key) => 60 + (key * 100);
        for (int i = 0; i < StepNames.Load.Length; i++)
        {
            double down = i == stands ? 5 : 0;
            dc.DrawRoundedRectangle(at.EndOf(i) is not null ? Ink.StepFills[i] : white, null, new Rect(X(i) - 47, 84 + down, 94, 86 - down), 5, 5);
            dc.DrawRoundedRectangle(under, null, new Rect(X(i) - 47, 158, 94, 12), 5, 5);
        }

        foreach (int i in new[] { 0, 1, 3 }) dc.DrawRoundedRectangle(black, null, new Rect(X(i) + 31, 84, 38, 44), 3, 3);
        double taps = !koda.Hops && koda.Waits > 450 ? Math.Abs(Math.Sin((koda.Waits - 450) / 200)) * 0.8 : 0;
        Ink.Koda(dc, X(koda.X), (stands >= 0 ? 90 : 85) + koda.Y, 1, taps, false);
    }

    private void List(DrawingContext dc, LoadProgress at)
    {
        Pen tick = StartInk.Round(new SolidColorBrush(Color.FromRgb(0x5F, 0xD0, 0x8A)), 2.4), ring = new(Ink.Text, 2);
        for (int i = 0; i < StepNames.Load.Length; i++)
        {
            double y = 2 + (i * 31);
            if (i < at.At)
            {
                dc.DrawLine(tick, new Point(4, y + 14), new Point(8, y + 18));
                dc.DrawLine(tick, new Point(8, y + 18), new Point(17, y + 8));
            }
            else if (i == at.At)
            {
                dc.DrawEllipse(null, ring, new Point(10, y + 13), 4.5, 4.5);
            }

            dc.DrawText(StartInk.Said(at.TextOf(i), 18, i <= at.At ? Ink.Text : Ink.Muted, Dpi, bold: i == at.At), new Point(32, y));
        }
    }
}
