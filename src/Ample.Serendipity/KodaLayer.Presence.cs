using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// R3: muted Koda and Koda at the edge, as on the web (<c>app/koda.js</c> <c>muteKoda</c>, <c>tapeTap</c>, the presence of <c>lib/koda-presence.mjs</c>).
/// Muted: a tape over the mouth and a mute mark; the first press only asks (wide eyes, the corner of the tape lifts and settles), a second press within 4.2 s
/// peels the tape off and unmutes ("I can speak again."). An answer to a question asked by hand still shows. Hidden: Koda waves and sinks into the nearest
/// edge of the window and a small round note stays there; a press on it brings Koda back with a jump; an answer that comes meanwhile makes Koda look out of
/// the edge, and it shows when Koda is back. The numbers are those of the web (<see cref="KodaEdge"/>). Both are kept in the settings.
/// </summary>
public sealed partial class KodaLayer
{
    /// <summary>How long the way to the edge takes (the web's koda-hide).</summary>
    public const double SlideSeconds = KodaEdge.HideSeconds;

    private readonly TranslateTransform slideShift = new();
    private readonly ScaleTransform slideScale = new();
    private readonly DispatcherTimer slide = new(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(16) };
    private KodaPresence presence = KodaPresence.Initial(false, false);
    private KodaSide side = KodaSide.Right;
    private bool sideKnown;   // false after a restart: the nearest edge is taken once the window has a size
    private bool leaving;   // Koda is turned off: after the way to the edge nothing stays
    private bool peekRuns;   // the short way from out of sight to looking out of the edge
    private KodaSlide slideNow = KodaSlide.None, slideWas = KodaSlide.None;
    private (double X, double Y) goneNow;
    private DateTime slideStart;
    private DateTime tapeAskedAt = DateTime.MinValue;
    private DispatcherTimer? tapeTimer;
    private Button? tab;

    /// <summary>The clock of the way to the edge and back (a test sets its own).</summary>
    internal Func<DateTime> SlideClock { get; set; } = () => DateTime.UtcNow;

    /// <summary>Whether the animations of Windows are off, so Koda only fades (a test sets its own).</summary>
    internal Func<bool> ReducedMotion { get; set; } = () => !SystemParameters.ClientAreaAnimation;

    /// <summary>Gets the edge Koda went to (or goes to).</summary>
    public KodaSide Side => side;

    /// <summary>Gets where the picture of Koda is drawn now on its way to the edge or back (for a test).</summary>
    internal KodaSlide SlideNow => slideNow;

    /// <summary>Gets whether the way to the edge or back runs.</summary>
    internal bool Sliding => slide.IsEnabled;

    /// <summary>Gets the note that stays at the edge (for a test).</summary>
    internal Button EdgeTab => tab ??= MakeTab();

    /// <summary>Raised when Koda is muted (true) or speaks again (false), to keep it.</summary>
    public event Action<bool>? MuteChanged;

    /// <summary>Raised when Koda goes to the edge (true) or comes back (false), to keep it.</summary>
    public event Action<bool>? EdgeChanged;

    /// <summary>Gets whether Koda is muted.</summary>
    public bool Muted => presence.Muted;

    /// <summary>Gets whether Koda is at the edge (or on the way to it).</summary>
    public bool AtEdge => presence.AtEdge;

    /// <summary>Gets the presence (for the tests and the window).</summary>
    public KodaPresence Presence => presence;

    /// <summary>Puts back what was kept: hidden at the edge or not, muted or not (no animation, no question).</summary>
    /// <param name="atEdge">At the edge.</param>
    /// <param name="muted">Muted.</param>
    public void Restore(bool atEdge, bool muted)
    {
        slide.Stop();
        leaving = false;
        peekRuns = false;
        presence = KodaPresence.Initial(atEdge, muted);
        sideKnown = false;
        face.Muted = muted;
        Settle();
    }

    /// <summary>Mutes Koda or lets it speak again (the menu, or the tape peeled off).</summary>
    /// <param name="on">Muted.</param>
    public void SetMuted(bool on)
    {
        if (presence.Muted == on) return;
        presence = presence with { Muted = on };
        face.Muted = on;
        if (on)
        {
            CloseBubble();
            face.Emotion = KodaEmotion.Rest;
        }

        MuteChanged?.Invoke(on);
    }

    /// <summary>Koda waves and sinks into the nearest edge of the window (the bubble closes first); a small note stays there.</summary>
    public void HideToEdge()
    {
        if (presence.AtEdge || leaving) return;
        CloseBubble();
        TakeSide();
        presence = presence.Hide();
        face.Emotion = KodaEmotion.Happy;   // the wave (the web sets happy while it hides)
        StartSlide();
        EdgeChanged?.Invoke(true);
    }

    /// <summary>Brings Koda back from the edge with a jump; what waited is shown when Koda is there.</summary>
    public void ComeBack()
    {
        if (!presence.AtEdge) return;
        leaving = false;
        presence = presence.Show();
        ShowFace(true);
        face.Emotion = KodaEmotion.Jumping;
        StartSlide();
        EdgeChanged?.Invoke(false);
    }

    /// <summary>
    /// Turns Koda on or off as a person does (the View menu): off, Koda waves and sinks into the nearest edge and nothing stays; on, Koda jumps in from the
    /// nearest edge (or comes back from the edge it was hidden at). <see cref="SetShown"/> stays the switch without a movement (a restart, a picture).
    /// </summary>
    /// <param name="shown">On.</param>
    public void SetShownAnimated(bool shown)
    {
        if (shown)
        {
            bool was = Visibility == Visibility.Visible && !leaving;
            leaving = false;
            SetShown(true);
            UpdateLayout();
            if (presence.AtEdge) ComeBack();
            else if (!was || presence.Place == KodaPlace.Hiding)
            {
                TakeSide();
                presence = presence with { Place = KodaPlace.Appearing };
                ShowFace(true);
                face.Emotion = KodaEmotion.Jumping;
                StartSlide();
            }

            return;
        }

        if (Visibility != Visibility.Visible || leaving) return;
        if (presence.Place != KodaPlace.Visible)
        {
            // already away (the note, or looking out of the edge): off at once, and what was kept stays kept
            slide.Stop();
            SetShown(false);
            Settle();
            return;
        }

        CloseBubble();
        TakeSide();
        leaving = true;
        presence = presence.Hide();
        face.Emotion = KodaEmotion.Happy;
        StartSlide();
    }

    // a press on Koda: back from the edge, the tape of a muted Koda, or the bubble
    private void Pressed()
    {
        if (presence.AtEdge)
        {
            ComeBack();
            return;
        }

        if (presence.Muted && bubble.Visibility != Visibility.Visible)
        {
            PressTape();
            return;
        }

        ToggleBubble();
    }

    private void PressTape()
    {
        tapeTimer?.Stop();
        if (KodaTape.PressPeels((DateTime.UtcNow - tapeAskedAt).TotalSeconds))
        {
            tapeAskedAt = DateTime.MinValue;
            face.PeelTape();
            tapeTimer = After(KodaTape.PeelSeconds, () =>
            {
                SetMuted(false);
                face.Emotion = KodaEmotion.Happy;
                bubble.Visibility = Visibility.Visible;
                Show("Back", "I can speak again.", string.Empty, fromDocs: false);
                After(1.6, () => { if (face.Emotion == KodaEmotion.Happy) face.Emotion = KodaEmotion.Rest; });
            });
            return;
        }

        tapeAskedAt = DateTime.UtcNow;
        face.AskTape();
        face.Emotion = KodaEmotion.Asking;   // the question whether the tape may come off
        tapeTimer = After(KodaTape.AskWindowSeconds, () =>
        {
            if (face.Emotion == KodaEmotion.Asking && bubble.Visibility != Visibility.Visible) face.Emotion = KodaEmotion.Rest;
        });
    }

    // an answer is shown: a hidden Koda looks out of its edge instead, and the answer shows when Koda is back
    private void NoteAnswer()
    {
        if (!presence.AtEdge || leaving) return;
        bool was = presence.Place == KodaPlace.Hidden;
        presence = presence.Ready();
        if (!was) return;   // on its way to the edge: it looks out when it is there
        StartPeek();
    }

    // what Koda does when it is asked something while it is away: it comes back first (a bubble next to a Koda out of sight is no use)
    private void BackToAnswer()
    {
        if (presence.AtEdge) ComeBack();
    }

    private void TakeSide()
    {
        if (Pet() is not { } pet) return;
        side = KodaEdge.Nearest(pet.Left, pet.Top, pet.Width, pet.Height, pet.AreaWidth, pet.AreaHeight);
        sideKnown = true;
    }

    // Koda's picture in the area it lives in, without the movement of the way to the edge; null before the first layout
    private (double Left, double Top, double Width, double Height, double AreaWidth, double AreaHeight)? Pet()
    {
        if (face.Parent is not FrameworkElement body || Parent is not FrameworkElement area || area.ActualWidth <= 0 || body.ActualWidth <= 0) return null;
        try
        {
            Vector offset = VisualTreeHelper.GetOffset(body);
            Rect r = TransformToAncestor(area).TransformBounds(new Rect(offset.X, offset.Y, body.ActualWidth, body.ActualHeight));
            return (r.Left, r.Top, r.Width, r.Height, area.ActualWidth, area.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private (double X, double Y) Gone(bool peek = false)
    {
        if (Pet() is not { } p) return goneNow;
        if (!sideKnown) TakeSide();
        return peek ? KodaEdge.Peek(side, p.Left, p.Top, p.Width, p.Height, p.AreaWidth, p.AreaHeight)
            : KodaEdge.Gone(side, p.Left, p.Top, p.Width, p.Height, p.AreaWidth, p.AreaHeight);
    }

    private void StartSlide()
    {
        peekRuns = false;
        slideWas = slideNow;
        goneNow = Gone();
        slideStart = SlideClock();
        slide.Start();
        SlideStep();
    }

    private void StartPeek()
    {
        ShowFace(true);
        slideWas = new KodaSlide(goneNow.X, goneNow.Y);
        goneNow = Gone();
        peekRuns = true;
        slideStart = SlideClock();
        slide.Start();
        SlideStep();
    }

    /// <summary>One frame of the way to the edge or back, at the time of <see cref="SlideClock"/> (the timer, and a test).</summary>
    internal void SlideStep()
    {
        double seconds = (SlideClock() - slideStart).TotalSeconds;
        bool still = ReducedMotion();
        if (peekRuns)
        {
            double f = still ? 1 : seconds / KodaEdge.PeekSeconds;
            Draw(KodaEdge.PeekOut(f, (slideWas.Tx, slideWas.Ty), Gone(peek: true), still));
            if (f < 1) return;
            peekRuns = false;
            slide.Stop();
            return;
        }

        if (presence.Place == KodaPlace.Hiding)
        {
            double f = seconds / (still ? KodaEdge.FadeSeconds : KodaEdge.HideSeconds);
            Draw(KodaEdge.From(KodaEdge.Hide(f, goneNow, still), KodaEdge.Hide(0, goneNow, still), slideWas, f));
            if (f < 1) return;
            slide.Stop();
            face.Emotion = KodaEmotion.Rest;
            if (leaving)
            {
                leaving = false;
                presence = presence with { Place = KodaPlace.Visible };
                SetShown(false);
                Settle();
                return;
            }

            presence = presence.Hid();
            Settle();
            if (presence.Place == KodaPlace.Peeking) StartPeek();
            return;
        }

        if (presence.Place == KodaPlace.Appearing)
        {
            double length = still ? KodaEdge.FadeSeconds : KodaEdge.AppearSeconds;
            double f = seconds / length;
            Draw(KodaEdge.From(KodaEdge.Appear(f, goneNow, still), KodaEdge.Appear(0, goneNow, still), slideWas, f));
            if (seconds < (still ? KodaEdge.FadeSeconds : KodaEdge.AppearHoldSeconds)) return;
            slide.Stop();
            bool waited = presence.Pending;
            presence = presence.Appeared().Seen();
            Settle();
            face.Emotion = KodaMood.For(task, AssistantBusy?.Invoke() == true);
            if (waited) bubble.Visibility = Visibility.Visible;   // what came while Koda was away shows now
            return;
        }

        slide.Stop();
    }

    // where Koda stands when nothing moves: on screen, the note at the edge, or looking out of it
    private void Settle()
    {
        if (slide.IsEnabled) return;
        switch (presence.Place)
        {
            case KodaPlace.Hidden:
                goneNow = Gone();
                if (Pet() is { } p)
                {
                    (double left, double top) = KodaEdge.Tab(side, p.Left, p.Top, p.AreaWidth, p.AreaHeight);
                    Draw(new KodaSlide(left - p.Left, top - p.Top));
                }

                ShowFace(false);
                break;
            case KodaPlace.Peeking:
                goneNow = Gone();
                (double x, double y) = Gone(peek: true);
                Draw(new KodaSlide(x, y));
                ShowFace(true);
                break;
            default:
                Draw(KodaSlide.None);
                ShowFace(true);
                break;
        }
    }

    private void Draw(KodaSlide at)
    {
        slideNow = at;
        face.Carried();
        slideShift.X = at.Tx;
        slideShift.Y = at.Ty;
        slideScale.ScaleX = at.Sx;
        slideScale.ScaleY = at.Sy;
        if (face.Parent is UIElement body) body.Opacity = at.Opacity;
    }

    // hidden, the picture of Koda is not drawn and nothing of it runs; the round note takes its place
    private void ShowFace(bool shown)
    {
        face.Visibility = shown ? Visibility.Visible : Visibility.Hidden;
        aura.Visibility = face.Visibility;
        EdgeTab.Visibility = shown ? Visibility.Collapsed : Visibility.Visible;
        dot.Visibility = shown && KodaRisk.IsLive(risk) ? Visibility.Visible : Visibility.Collapsed;
    }

    private Button MakeTab()
    {
        FrameworkElementFactory round = new(typeof(Border));
        round.SetValue(Border.CornerRadiusProperty, new CornerRadius(KodaEdge.TabSize / 2));
        round.SetValue(Border.BorderThicknessProperty, new Thickness(1.5));
        round.SetValue(Border.BorderBrushProperty, Accent);
        round.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(BackgroundProperty));
        FrameworkElementFactory note = new(typeof(ContentPresenter));
        note.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        note.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        round.AppendChild(note);
        Button button = new()
        {
            Content = "\u266A",
            Width = KodaEdge.TabSize,
            Height = KodaEdge.TabSize,
            Foreground = Accent,
            Background = Solid(0x10, 0x13, 0x2B),
            FontFamily = UiFont,
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Visibility = Visibility.Collapsed,
            ToolTip = "Koda is here: press to bring Koda back (drag along the edge to move the note, pull it out to put Koda there)",
            Template = new ControlTemplate(typeof(Button)) { VisualTree = round },
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Bring Koda back");
        button.Click += (_, _) =>
        {
            if (!tabDragged) ComeBack();
            tabDragged = false;
        };
        WireTabDrag(button);
        return button;
    }

    // the picture of Koda (the web's .float) moves and scales around its middle; the note sits at its top left corner
    private void AttachPresence(Grid body)
    {
        body.RenderTransformOrigin = new Point(0.5, 0.5);
        body.RenderTransform = new TransformGroup { Children = { slideScale, slideShift } };
        body.Children.Add(EdgeTab);
    }

    private bool tabDragged;

    // the note at the edge: drag it along the edge to move it, pull it far enough from the edge and Koda comes out where it is let go (the web's wireTabDrag)
    private void WireTabDrag(Button button)
    {
        Point? from = null;
        bool moved = false;
        button.PreviewMouseLeftButtonDown += (_, e) =>
        {
            from = Parent is IInputElement area ? e.GetPosition(area) : null;
            moved = false;
        };
        button.PreviewMouseMove += (_, e) =>
        {
            if (from is not { } start || e.LeftButton != MouseButtonState.Pressed || Parent is not FrameworkElement area) return;
            Point now = e.GetPosition(area);
            if (!moved && (now - start).Length < 6) return;
            moved = true;
            tabDragged = true;
            TabDraggedTo(now.X, now.Y, false);
        };
        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            bool was = moved;
            from = null;
            moved = false;
            if (!was || Parent is not FrameworkElement area) return;
            Point now = e.GetPosition(area);
            TabDraggedTo(now.X, now.Y, true);
        };
    }

    /// <summary>The note at the edge is dragged to a point of the area (and let go there): along the edge it moves, pulled out far enough Koda comes out there.</summary>
    internal void TabDraggedTo(double x, double y, bool letGo)
    {
        if (presence.Place != KodaPlace.Hidden || Pet() is not { } p) return;
        (double away, double along) = KodaEdge.TabDrag(side, x, y, p.AreaWidth, p.AreaHeight);
        bool sideways = side is KodaSide.Left or KodaSide.Right;
        if (letGo && away >= KodaEdge.Pull)
        {
            MoveTo(shift.X + (x - (p.Width / 2) - p.Left), shift.Y + (y - (p.Height / 2) - p.Top));
            Moved?.Invoke(shift.X, shift.Y);
            ComeBack();
            return;
        }

        double half = KodaEdge.TabSize / 2;
        if (sideways) MoveTo(shift.X, shift.Y + (along - half - KodaEdge.TabDown - p.Top));
        else MoveTo(shift.X + (along - half - KodaEdge.TabAcross - p.Left), shift.Y);
        EdgeTab.RenderTransform = letGo || away < KodaEdge.Pull ? Transform.Identity : new ScaleTransform(1.25, 1.25, half, half);   // it would come out
        UpdateLayout();
        Settle();
        if (letGo) Moved?.Invoke(shift.X, shift.Y);
    }

    private void InitPresence()
    {
        slide.Tick += (_, _) => SlideStep();
        Unloaded += (_, _) => slide.Stop();
        SizeChanged += (_, _) => Settle();
        Loaded += (_, _) =>
        {
            if (Parent is FrameworkElement area)
            {
                area.SizeChanged -= AreaResized;
                area.SizeChanged += AreaResized;
            }

            Settle();
        };
        RenderTransform = shift;
    }

    /// <summary>An answer landed while Koda is away: Koda looks out of its edge (the poll of a task calls this).</summary>
    internal void AnswerWaits() => NoteAnswer();

    // the window got another size: the note and a Koda that looks out stay at their edge
    private void AreaResized(object sender, SizeChangedEventArgs e) => Settle();

    private static DispatcherTimer After(double seconds, Action run)
    {
        DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            run();
        };
        timer.Start();
        return timer;
    }
}
