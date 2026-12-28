using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>What Koda looks at when it is asked: the block that is selected on the board, or the text that is selected in the source, or just the file.</summary>
/// <param name="File">The file in view, relative to the project (empty when none is open).</param>
/// <param name="Block">The selected block, or empty.</param>
/// <param name="Selection">The selected source text, or empty (capped when the question is made).</param>
public sealed partial record KodaSubject(string File, string Block, string Selection)
{
    /// <summary>The longest piece of selected text that goes along with a question.</summary>
    public const int MaxSelection = 4000;

    /// <summary>Where in the block or the file, when that is said exactly (the rows and channels of a tracker); <see cref="Selection"/> is what stands there. Empty otherwise.</summary>
    public string Place { get; init; } = string.Empty;

    /// <summary>The line that names the subject in the bubble, so it is never a surprise what Koda looks at.</summary>
    public string Label => Items.Count > 0 ? ItemsLabel : Place.Length > 0 ? $"Looking at {Place} in {(Block.Length > 0 ? Block : File)}"
        : Block.Length > 0 ? $"Looking at the block {Block} in {File}"
        : Selection.Length > 0 ? $"Looking at the selected text in {File}"
        : File.Length > 0 ? $"Looking at {File}" : "No song is open";

    /// <summary>The question as it is sent: the person's words, then what they are looking at (a block, a piece of text, or the file).</summary>
    public string Ask(string question)
    {
        string text = question.Trim();
        if (Items.Count > 0) return AskItems(text);
        if (Place.Length > 0)
        {
            text += $"\n\n(The person is looking at {Place} of {(Block.Length > 0 ? $"the tracker block `{Block}` in " : "the tracker file ")}./project/{File}. "
                + "Rows and patterns count from 0, channels from 1. In a text that begins with tracker-cells, row 0 and channel 1 are the first ones of that place:\n"
                + (Selection.Length > MaxSelection ? Selection[..MaxSelection] + "…" : Selection) + "\n)";
        }
        else if (Block.Length > 0) text += $"\n\n(The person is looking at the block `{Block}` in ./project/{File}.)";
        else if (Selection.Length > 0) text += $"\n\n(The person selected this text in ./project/{File}:\n{(Selection.Length > MaxSelection ? Selection[..MaxSelection] + "…" : Selection)}\n)";
        else if (File.Length > 0) text += $"\n\n(The person is looking at ./project/{File}.)";
        return text;
    }
}

/// <summary>Where Koda may stand: the offset from the corner (bottom right) is kept so that Koda stays inside the window, whatever its size became.</summary>
public static class KodaPlacement
{
    /// <summary>The space that always stays between Koda and the edge of the window.</summary>
    public const double Edge = 8;

    /// <summary>Holds an offset (zero is the corner spot; left and up are negative) inside the window.</summary>
    /// <param name="x">The wanted horizontal offset.</param>
    /// <param name="y">The wanted vertical offset.</param>
    /// <param name="windowWidth">The width of the area Koda is in.</param>
    /// <param name="windowHeight">The height of the area Koda is in.</param>
    /// <param name="width">The width of Koda (with the bubble).</param>
    /// <param name="height">The height of Koda (with the bubble).</param>
    /// <param name="marginRight">The margin of the corner spot on the right.</param>
    /// <param name="marginBottom">The margin of the corner spot at the bottom.</param>
    public static (double X, double Y) Clamp(double x, double y, double windowWidth, double windowHeight, double width, double height, double marginRight, double marginBottom)
    {
        double minX = -Math.Max(0, windowWidth - width - marginRight - Edge);
        double minY = -Math.Max(0, windowHeight - height - marginBottom - Edge);
        double maxX = Math.Max(0, marginRight - Edge);
        double maxY = Math.Max(0, marginBottom - Edge);
        return (Math.Clamp(double.IsFinite(x) ? x : 0, minX, maxX), Math.Clamp(double.IsFinite(y) ? y : 0, minY, maxY));
    }
}

/// <summary>
/// Koda in the Studio (plan/pet/README.md, gap R3 first piece): a small helper that speaks only when asked. Click Koda to open the bubble, write a short question about
/// the block or the text in view, and the answer comes back in the bubble (read-only: Koda never changes a file). Esc or Hide closes it. The bubble names what Koda looks at.
/// Koda has its own backend, so it can answer while the assistant works; while the assistant works the face is sleepy and Koda says so. Off by default.
/// </summary>
public sealed partial class KodaLayer : StackPanel
{
    private static readonly Brush Back = Solid(0x25, 0x25, 0x26);
    private static readonly Brush Line = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush TextBrush = Solid(0xF1, 0xF1, 0xF1);
    private static readonly Brush MutedBrush = Solid(0x9D, 0x9D, 0x9D);
    private static readonly Brush Field = Solid(0x33, 0x33, 0x37);
    private static readonly Brush Accent = Solid(0x2B, 0xB5, 0xA0);
    private static readonly Brush ErrorBrush = Solid(0xF4, 0x87, 0x71);
    private static readonly FontFamily UiFont = new("Segoe UI");

    // Koda's own neon colours of the switch (web/styles/koda-layer.css .riskpill, .riskdot, bare metal's bubble)
    private static readonly Brush DraftBrush = Frozen(new SolidColorBrush(KodaLook.DraftColor));
    private static readonly Brush LiveBrush = Frozen(new SolidColorBrush(KodaLook.LiveColor));
    private static readonly Brush BareGradient = Frozen(new LinearGradientBrush(KodaLook.BarePink, KodaLook.BarePurple, 45));
    private static readonly Brush BareBack = Frozen(new LinearGradientBrush(Color.FromArgb(0xF5, 0x2B, 0x0A, 0x26), Color.FromArgb(0xF5, 0x1C, 0x0A, 0x38), 60));

    private readonly KodaView face = new();
    private readonly Border bubble;
    private readonly TextBlock subjectText = new() { Foreground = MutedBrush, FontFamily = UiFont, FontSize = 11.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBox titleText = Readable(TextBrush, 13.5, new Thickness(0, 6, 0, 0), FontWeights.SemiBold);
    private readonly MarkdownBox moreText = Drawn(MutedBrush, 12, new Thickness(0, 0, 0, 6));

    // where an answer comes from: a small "i" next to the button that asks, its text on hover (or on a tap, for touch), never a line in the way
    private readonly TextBlock sourceText = new()
    {
        Text = "\uE946",
        FontFamily = new FontFamily("Segoe MDL2 Assets"),
        FontSize = 12,
        Foreground = MutedBrush,
        Background = Brushes.Transparent,
        Cursor = Cursors.Hand,
        VerticalAlignment = VerticalAlignment.Center,
        Margin = new Thickness(4, 0, 0, 0),
        Padding = new Thickness(2),
        Visibility = Visibility.Collapsed,
    };

    private readonly ToolTip sourceTip = new() { MaxWidth = 260 };
    private readonly Button detailsButton;
    private string said = string.Empty;
    private readonly MarkdownBox answerText = Drawn(TextBrush, 13, new Thickness(0, 6, 0, 6));
    private readonly TextBox question;
    private readonly WrapPanel answerButtons = new();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    private readonly TranslateTransform shift = new();
    private Point? dragFrom;
    private Point dragOrigin;
    private bool dragged;
    private bool aiming;   // Ctrl held, or a second quick tap: a drag is a look, not a move
    private bool adding;   // Ctrl+Shift, or a third quick tap: the look is added to what Koda looks at
    private DateTime lastTap = DateTime.MinValue;
    private Point lastTapAt;
    private int tapChain;

    /// <summary>
    /// The person pointed Koda at something (a drag from Koda with Ctrl held, or after a quick tap, as on the web): the point in the main window where it was let go, and
    /// whether it is added to what Koda already looks at (Ctrl+Shift, or a third quick tap).
    /// </summary>
    public event Action<Point, bool>? Aimed;

    /// <summary>The pointer moves while Koda is aimed (a point in the main window; null when the aim ends): a line follows it, as on the web.</summary>
    public event Action<Point?>? Aiming;

    /// <summary>Whether a press on Koda with these modifiers and this many quick taps in a row aims (true) or moves Koda; and whether an aim adds.</summary>
    /// <param name="modifiers">The modifier keys held.</param>
    /// <param name="chain">The taps in a row, this one included.</param>
    /// <returns>Aim and add.</returns>
    public static (bool Aim, bool Add) AimOf(ModifierKeys modifiers, int chain)
    {
        bool ctrl = modifiers.HasFlag(ModifierKeys.Control);
        return (ctrl || chain >= 2, (ctrl && modifiers.HasFlag(ModifierKeys.Shift)) || chain >= 3);
    }
    private AssistantTask? task;
    private long seen;
    private bool polling;

    // draft / live / bare metal: the pill in the bubble switches it, the dot on Koda shows live, an automatic change keeps its way back
    private readonly Button pill;
    private readonly System.Windows.Shapes.Ellipse pillDot = new() { Width = 7, Height = 7, Margin = new Thickness(0, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock pillText = new() { FontFamily = UiFont, FontSize = 9.5, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly System.Windows.Shapes.Ellipse dot = new()
    {
        Width = 7,
        Height = 7,
        Opacity = 0.7,
        IsHitTestVisible = false,
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Visibility = Visibility.Collapsed,
    };

    private readonly Button undoButton;
    private readonly Button doButton;   // after an answer: what was asked is done
    private string risk = KodaRisk.Safe;
    private string askedRisk = KodaRisk.Safe;
    private LiveChange? liveChange;
    private bool applying;

    public KodaLayer()
    {
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 28, 36);
        Visibility = Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(this, "Koda layer");

        question = new TextBox
        {
            Background = Field,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(6, 4, 6, 4),
            FontFamily = UiFont,
            FontSize = 13,
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            MinHeight = 34,
            MaxHeight = 90,
            ToolTip = "Ask Koda a short question (Enter sends, Shift+Enter is a new line)",
        };
        System.Windows.Automation.AutomationProperties.SetName(question, "Ask Koda");
        question.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && !Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                Follow(SendAsync());
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                CloseBubble();
                e.Handled = true;
            }
        };

        Button ask = Chip("Ask", "Send the question to Koda", () => Follow(SendAsync()), primary: true);
        Button explain = Chip("What does this do?", "Koda tells what the documentation and the song say about it (no assistant needed)", Explain);
        Button doThis = Chip("Do this…", "Koda makes a draft of what you wrote: you see it first and decide (in live mode it is done at once)", AskForDraft);
        detailsButton = Chip(
            "Details",
            "Show or hide the parameters and their documentation",
            () => moreText.Visibility = moreText.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible);
        detailsButton.Visibility = Visibility.Collapsed;
        Button hide = Chip("Hide Koda", "Koda waves and sinks into the nearest edge of the window; the note that stays there brings Koda back", HideToEdge);
        Button mute = Chip("Mute", "Koda keeps quiet (a tape over the mouth); press Koda twice to take it off", () => SetMuted(true));
        undoButton = Chip("Nevermind, and undo", "Put the files back as they were before Koda changed them", UndoLive, primary: true);
        undoButton.Visibility = Visibility.Collapsed;
        answerButtons.Children.Add(undoButton);
        doButton = Chip("Do it", "Koda makes a draft of what you asked: you see it first and decide", DoAsked);
        doButton.Visibility = Visibility.Collapsed;
        answerButtons.Children.Add(doButton);
        answerButtons.Children.Add(Chip("Thanks", "Close the answer", CloseBubble));
        answerButtons.Children.Add(detailsButton);
        answerButtons.Children.Add(Chip("Tell me more", "Ask Koda to say more about the same", () => { if (!Busy && !deciding) Follow(AskAsync(MoreOfIt)); }));
        answerButtons.Visibility = Visibility.Collapsed;
        WrapPanel buttons = new() { Margin = new Thickness(0, 6, 0, 0) };   // what does not fit goes to a second row
        buttons.Children.Add(ask);
        buttons.Children.Add(doThis);
        buttons.Children.Add(hide);
        buttons.Children.Add(mute);
        StackPanel first = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 2) };
        first.Children.Add(explain);
        first.Children.Add(sourceText);
        StackPanel pillContent = new() { Orientation = Orientation.Horizontal };
        pillContent.Children.Add(pillDot);
        pillContent.Children.Add(pillText);
        pill = new Button
        {
            Content = pillContent,
            Padding = new Thickness(4, 0, 4, 0),
            Height = 16,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Cursor = Cursors.Hand,
            ToolTip = KodaRisk.Title,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(6, 0, 0, 0),
        };
        System.Windows.Automation.AutomationProperties.SetAutomationId(pill, "KodaRiskPill");
        System.Windows.Automation.AutomationProperties.SetHelpText(pill, KodaRisk.Title);
        pill.Click += (_, _) => RiskRequested?.Invoke(KodaRisk.Next(risk));   // draft, live, bare metal, draft (the window asks once before live)
        DockPanel head = new() { LastChildFill = true };
        DockPanel.SetDock(pill, Dock.Right);
        head.Children.Add(pill);
        head.Children.Add(subjectText);
        sourceText.ToolTip = sourceTip;
        ToolTipService.SetInitialShowDelay(sourceText, 150);
        ToolTipService.SetShowDuration(sourceText, 20000);
        sourceText.MouseLeftButtonUp += (_, e) => { sourceTip.IsOpen = !sourceTip.IsOpen; e.Handled = true; };   // a click or a tap also shows it
        sourceText.TouchUp += (_, e) => { sourceTip.IsOpen = !sourceTip.IsOpen; e.Handled = true; };
        System.Windows.Automation.AutomationProperties.SetName(sourceText, "Where this answer comes from");
        titleText.Visibility = Visibility.Collapsed;
        moreText.Visibility = Visibility.Collapsed;
        bubble = new Border
        {
            Child = LayOutBubble(head, first, titleText, question, buttons),
            Background = Back,
            BorderBrush = Accent,
            BorderThickness = new Thickness(1.5),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(12, 10, 12, 10),
            Margin = new Thickness(0, 0, 0, 6),
            Visibility = Visibility.Collapsed,
        };
        System.Windows.Automation.AutomationProperties.SetName(bubble, "Koda bubble");
        Children.Add(HoldBubble());
        InitBubble();
        face.HorizontalAlignment = HorizontalAlignment.Right;
        face.Invoked += Pressed;   // R3: the edge and the tape of a muted Koda come first
        InitAsking();
        InitPresence();
        InitVibe();
        face.MouseLeftButtonDown += (_, e) =>
        {
            Point at = e.GetPosition(Application.Current.MainWindow);
            bool quick = (DateTime.UtcNow - lastTap).TotalMilliseconds < 450 && (at - lastTapAt).Length < 48;
            tapChain = quick ? tapChain + 1 : 1;
            (bool aim, adding) = AimOf(Keyboard.Modifiers, tapChain);
            DragStart(at, aim);
            face.CaptureMouse();
        };
        face.MouseMove += (_, e) =>
        {
            if (!face.IsMouseCaptured) return;
            AlsoWhen(Keyboard.Modifiers);
            if (e.LeftButton == MouseButtonState.Pressed) DragTo(e.GetPosition(Application.Current.MainWindow));
            else face.ReleaseMouseCapture();   // the button came up where the Studio did not see it
        };
        face.LostMouseCapture += (_, _) => DragLost();
        face.MouseLeftButtonUp += (_, e) =>
        {
            bool wasDrag = dragged;
            Point? from = dragFrom;
            if (from is null) return;   // the drag was over before the button came up
            AlsoWhen(Keyboard.Modifiers);
            dragFrom = null;   // before the mouse is let go of: this is an end of the drag, not a loss
            face.ReleaseMouseCapture();
            if (wasDrag && aiming)
            {
                tapChain = 0;
                Aiming?.Invoke(null);
                Aimed?.Invoke(e.GetPosition(Application.Current.MainWindow), adding);
                return;
            }

            if (wasDrag) Moved?.Invoke(shift.X, shift.Y);
            else
            {
                lastTap = DateTime.UtcNow;
                lastTapAt = from ?? default;
                face.Press();
            }
        };
        Grid body = new() { HorizontalAlignment = HorizontalAlignment.Right };
        body.Children.Add(aura);   // behind the face
        body.Children.Add(face);
        body.Children.Add(dot);
        Children.Add(body);
        AttachPresence(body);
        PaintRisk();
        timer.Tick += async (_, _) => await PollAsync();
        Unloaded += (_, _) => timer.Stop();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape && bubble.Visibility == Visibility.Visible)
            {
                CloseBubble();
                e.Handled = true;
            }
        };
    }

    /// <summary>The person moved Koda: the new offset from the corner spot (to keep).</summary>
    public event Action<double, double>? Moved;

    /// <summary>Puts Koda at an offset from the corner spot (held inside the window).</summary>
    public void MoveTo(double x, double y)
    {
        FrameworkElement? area = Parent as FrameworkElement;
        (double cx, double cy) = area is { ActualWidth: > 0 }
            ? KodaPlacement.Clamp(x, y, area.ActualWidth, area.ActualHeight, 150, 139, Margin.Right, Margin.Bottom)   // Koda itself: the bubble finds its own place
            : (x, y);
        shift.X = cx;
        shift.Y = cy;
        PlaceBubble();
    }

    /// <summary>Koda looks at something (the bubble opened on it, or a question about it was asked).</summary>
    public event Action<KodaSubject>? LookAt;

    /// <summary>The button goes down on Koda.</summary>
    /// <param name="at">Where, in the main window.</param>
    /// <param name="aim">Whether a drag points Koda at something, instead of moving it.</param>
    internal void DragStart(Point at, bool aim)
    {
        (dragFrom, dragOrigin, dragged, aiming) = (at, new Point(shift.X, shift.Y), false, aim);
    }

    /// <summary>Shift that comes during the aim, or that Windows tells a moment after the press, still adds the thing to what Koda looks at.</summary>
    /// <param name="modifiers">The modifier keys held now.</param>
    internal void AlsoWhen(ModifierKeys modifiers) => adding |= aiming && modifiers.HasFlag(ModifierKeys.Shift);

    /// <summary>Gets whether the aim adds (for a test).</summary>
    internal bool Adds => adding;

    /// <summary>The pointer moves while the button is down on Koda.</summary>
    /// <param name="now">Where it is, in the main window.</param>
    internal void DragTo(Point now)
    {
        if (dragFrom is not { } start || presence.Place != KodaPlace.Visible) return;   // away, Koda is not dragged
        if (!dragged && Math.Abs(now.X - start.X) + Math.Abs(now.Y - start.Y) < 5) return;   // a click is not a drag
        dragged = true;
        if (aiming) Aiming?.Invoke(now);   // a look: Koda stays where it is, a line follows the pointer
        else MoveTo(dragOrigin.X + now.X - start.X, dragOrigin.Y + now.Y - start.Y);
    }

    // another program took the mouse (the screenshot of Windows, a dialog, Alt+Tab): the drag is over and points at nothing
    private void DragLost()
    {
        if (dragFrom is null) return;
        dragFrom = null;
        if (!dragged) return;
        tapChain = 0;
        if (aiming) Aiming?.Invoke(null);
        else Moved?.Invoke(shift.X, shift.Y);
    }

    /// <summary>A new line of the assistant's work while Koda thinks (a tool, a command, a sentence): the window glances at the blocks it names.</summary>
    public event Action<string>? WorkLine;

    /// <summary>Gets whether the bubble is open (Koda keeps looking while it is).</summary>
    public bool BubbleOpen => Visibility == Visibility.Visible && bubble.Visibility == Visibility.Visible;

    /// <summary>Where Koda's head is in the coordinates of another element (the web takes 36 % across and 68 % down of the picture), or null while Koda is not shown.</summary>
    public Point? HeadIn(Visual layer)
    {
        if (Visibility != Visibility.Visible || !face.IsVisible || face.ActualWidth <= 0) return null;
        try
        {
            return face.TransformToVisual(layer).Transform(new Point(face.ActualWidth * 0.36, face.ActualHeight * 0.68));
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Gets or sets what Koda is looking at now (read when the bubble opens and when a question is sent).</summary>
    public Func<KodaSubject>? Subject { get; set; }

    private KodaSubject? asked;

    /// <summary>Gets or sets what Koda can read without an assistant: the parsed song in view and the block types (for the answers from the documentation).</summary>
    public Func<(Ample.Language.AmpleDocument? Song, Ample.Language.SpecData? Spec)>? Knowledge { get; set; }

    /// <summary>Gets or sets the messages the Error List shows for the song in view (Z16).</summary>
    public Func<IReadOnlyList<Ample.Language.Diagnostic>?>? Problems { get; set; }

    /// <summary>Opens the bubble and says at once what the documentation and the song say about what is in view (the "Ask Koda" of a context menu).</summary>
    public void OpenAndExplain()
    {
        if (Visibility != Visibility.Visible) return;
        OpenBubble();
        Explain();
    }

    /// <summary>Opens the bubble on something that another part of the Studio points at (rows of a tracker) and asks a question about it at once.</summary>
    /// <param name="subject">What it is about; it holds until the bubble is closed.</param>
    /// <param name="text">The question.</param>
    /// <param name="changes">Whether it asks for a change: a draft that the person accepts, as Do this… does.</param>
    public void AskAbout(KodaSubject subject, string text, bool changes)
    {
        if (Visibility != Visibility.Visible) return;
        if (Busy || deciding || draft is not null)
        {
            bubble.Visibility = Visibility.Visible;
            ConversationOpened(open: true);
            question.Text = text;   // one question at a time, and a draft is decided first: this one waits in the box
            question.Focus();
            return;
        }

        OpenBubble(subject);
        doNext = changes && Backend is not null;
        Follow(AskAsync(text));
    }

    // what the bubble was opened on, or else what is in view
    private KodaSubject SubjectNow() => asked ?? Subject?.Invoke() ?? new KodaSubject(string.Empty, string.Empty, string.Empty);

    /// <summary>Gets or sets whether the assistant of the window works on something (Koda's face is sleepy then, and its question waits for it).</summary>
    public Func<bool>? AssistantBusy { get; set; }

    /// <summary>Gets the emotion that is shown now.</summary>
    public KodaEmotion Emotion => face.Emotion;

    /// <summary>The person pressed the draft / live pill: the state it asks for (the window decides, asks the acknowledgement once, and calls <see cref="SetRisk"/>).</summary>
    public event Action<string>? RiskRequested;

    /// <summary>A change was taken over: files on the disk changed, and some changes belong in an open editor.</summary>
    public event Action<AssistantAccepted>? Applied;

    /// <summary>Gets or sets what AMPLE knows about the song in view (<see cref="KodaFacts.Text"/>); it goes along with every question.</summary>
    public Func<string>? Facts { get; set; }

    /// <summary>Gets or sets AMPLE's own check of a proposal; it may be called from any thread. Null when it cannot check.</summary>
    public Func<IReadOnlyList<AssistantChange>, KodaCheck?>? Check { get; set; }

    /// <summary>Gets or sets the open files as their editors show them now.</summary>
    public Func<IReadOnlyList<AssistantEditor>>? Editors { get; set; }

    /// <summary>Gets or sets the question which text stays when the person and Koda changed the same lines (true: the proposal).</summary>
    public Func<AssistantConflict, bool>? ChooseText { get; set; }

    /// <summary>A live change was undone: these files are back as they were, and these edits take the open editors back.</summary>
    public event Action<IReadOnlyList<string>, IReadOnlyList<AssistantEdit>>? Reverted;

    /// <summary>Gets or sets the project folder (a live change is captured there before it is taken over, so Undo can bring it back).</summary>
    public Func<string?>? ProjectRoot { get; set; }

    /// <summary>Gets draft, live or bare metal as it holds now.</summary>
    public string Risk => risk;

    /// <summary>Gets whether the dot on Koda is shown (live or bare metal is on).</summary>
    public bool DotShown => dot.Visibility == Visibility.Visible;

    /// <summary>Gets the word on the pill.</summary>
    public string PillLabel => pillText.Text;

    /// <summary>Gets the face (for a picture and a test).</summary>
    public KodaView Face => face;

    /// <summary>Gets whether the pill is offered now (before Koda starts to think; a running or answered question keeps its state).</summary>
    public bool PillShown => pill.Visibility == Visibility.Visible;

    /// <summary>Presses the pill as a click does (for a test).</summary>
    internal void PressPill() => pill.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    /// <summary>Shows draft, live or bare metal: the pill, the dot, the tint of the bubble and Koda's look.</summary>
    public void SetRisk(string value)
    {
        risk = KodaRisk.Normalize(value);
        PaintRisk();
    }

    private void PaintRisk()
    {
        bool liveOn = KodaRisk.IsLive(risk), bareOn = KodaRisk.IsBare(risk);
        pillText.Text = KodaRisk.Label(risk);
        pillText.Foreground = bareOn ? Solid(0xFF, 0x7A, 0xD9) : liveOn ? Solid(0xFF, 0x8F, 0x9C) : Solid(0x7F, 0x8F, 0xC7);
        pillDot.Fill = bareOn ? BareGradient : liveOn ? LiveBrush : DraftBrush;
        dot.Fill = pillDot.Fill;
        dot.Visibility = liveOn ? Visibility.Visible : Visibility.Collapsed;
        System.Windows.Automation.AutomationProperties.SetName(pill, "Koda mode: " + pillText.Text);
        Hint.Now(pill, KodaRisk.HintOf(risk));
        pill.Visibility = task is null ? Visibility.Visible : Visibility.Collapsed;   // the choice counts from the moment Koda starts to think
        bubble.BorderBrush = bareOn ? Solid(0xFF, 0x2D, 0x6F) : Accent;
        bubble.Background = bareOn ? BareBack : Back;
        face.SetRisk(liveOn, bareOn);
    }

    /// <summary>Shows or hides Koda (hidden: nothing is drawn and nothing runs).</summary>
    public void SetShown(bool shown)
    {
        Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        if (!shown)
        {
            timer.Stop();
            bubble.Visibility = Visibility.Collapsed;
        }
        else if (task is { Active: true })
        {
            timer.Start();   // the work went on while Koda was away
        }
    }

    /// <summary>Shows Koda with an open bubble, a subject and an answer, without any question asked (for a picture).</summary>
    public void ShowForPicture(KodaSubject subject, string answer, KodaEmotion emotion)
    {
        Visibility = Visibility.Visible;
        ShowSubject(subject);
        answerText.Text = answer;
        answerButtons.Visibility = Visibility.Visible;
        bubble.Visibility = Visibility.Visible;
        face.Emotion = emotion;
        face.Freeze(2.5);   // a picture: two and a half seconds of the tail's physics, so it hangs as it does live
    }

    /// <summary>Shows what Koda says by itself about a subject, from the documentation and the song, with the details open (for a picture: no model is asked).</summary>
    public void ExplainForPicture(KodaSubject subject)
    {
        Visibility = Visibility.Visible;
        Func<KodaSubject>? keep = Subject;
        Subject = () => subject;
        try
        {
            Explain();
        }
        finally
        {
            Subject = keep;
        }

        if (moreText.Text.Length > 0) moreText.Visibility = Visibility.Visible;
        face.Freeze(2.5);
    }

    /// <summary>
    /// Writes the frames of a film of Koda's motion in draft, live and bare metal into a folder (for a person to look at the motion; a script makes a video of them):
    /// first the three side by side, then one Koda that switches from draft to live, to bare metal and back, with the transformation.
    /// </summary>
    public static void FilmForPicture(string folder, Brush back)
    {
        System.IO.Directory.CreateDirectory(folder);
        const double Fps = 30;
        string[] names = ["Draft", "Live", "Bare metal"];
        KodaView[] three = [new(), new(), new()];
        three[1].SetRisk(true, false);
        three[2].SetRisk(true, true);
        int frame = 0;
        for (int i = 0; i < 4 * Fps; i++)
        {
            double t = i / Fps;
            StackPanel row = new() { Orientation = Orientation.Horizontal, Background = back };
            for (int k = 0; k < 3; k++)
            {
                three[k].Advance(t);
                row.Children.Add(Framed(three[k], names[k]));
            }

            Save(row, System.IO.Path.Combine(folder, $"a-{frame++:D4}.png"));
            foreach (KodaView v in three) Detach(v);
        }

        KodaView one = new();
        (double At, bool Live, bool Bare, string Label)[] steps = [(0, false, false, "Draft"), (1.5, true, false, "Live"), (4.5, true, true, "Bare metal"), (7, false, false, "Draft")];
        double switched = 0;
        frame = 0;
        int step = -1;
        for (int i = 0; i < 9 * Fps; i++)
        {
            double t = i / Fps;
            while (step + 1 < steps.Length && t >= steps[step + 1].At)
            {
                step++;
                bool wasLive = one.Live;
                one.SetRisk(steps[step].Live, steps[step].Bare);
                if (wasLive != steps[step].Live) switched = t;
            }

            one.Advance(t, step >= 1 ? t - switched : double.PositiveInfinity);
            Border box = new() { Background = back, Child = Framed(one, steps[step].Label) };
            Save(box, System.IO.Path.Combine(folder, $"b-{frame++:D4}.png"));
            Detach(one);
        }

        static FrameworkElement Framed(KodaView view, string label)
        {
            StackPanel cell = new() { Margin = new Thickness(18, 14, 18, 10), Width = 190 };
            cell.Children.Add(new Border { Child = view, Height = 170, Padding = new Thickness(20, 10, 20, 0) });
            cell.Children.Add(new TextBlock { Text = label, Foreground = TextBrush, FontFamily = UiFont, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center });
            return cell;
        }

        static void Detach(KodaView view)
        {
            if (view.Parent is Border b) b.Child = null;
        }

        static void Save(FrameworkElement element, string path)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            element.Arrange(new Rect(element.DesiredSize));
            element.UpdateLayout();
            RenderTargetBitmap bitmap = new((int)Math.Ceiling(element.ActualWidth / 2) * 2, (int)Math.Ceiling(element.ActualHeight / 2) * 2, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(element);
            PngBitmapEncoder png = new();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            using System.IO.FileStream file = System.IO.File.Create(path);
            png.Save(file);
        }
    }

    /// <summary>A row with every emotion of Koda and its name, drawn on its own (for a picture).</summary>
    public static FrameworkElement EmotionStripForPicture()
    {
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14) };
        foreach (KodaEmotion emotion in Enum.GetValues<KodaEmotion>())
        {
            StackPanel one = new() { Margin = new Thickness(8, 0, 8, 0) };
            KodaView koda = new() { Emotion = emotion, IsHitTestVisible = false };
            koda.Freeze(2.5);
            one.Children.Add(koda);
            one.Children.Add(new TextBlock { Text = emotion.ToString(), Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center });
            row.Children.Add(one);
        }

        return new Border { Child = row, Background = Back };
    }

    /// <summary>Opens the bubble on what is in view now (an ask from a context menu).</summary>
    public void Open()
    {
        if (Visibility == Visibility.Visible) OpenBubble();
    }

    internal void ToggleBubble()
    {
        if (bubble.Visibility == Visibility.Visible) CloseBubble();
        else OpenBubble();
    }

    private void OpenBubble(KodaSubject? about = null)
    {
        BackToAnswer();   // asked while away: Koda comes back first
        asked = about;
        KodaSubject now = SubjectNow();
        RememberFocus();
        ShowSubject(now);
        bubble.Visibility = Visibility.Visible;
        ConversationOpened(open: true);
        face.Emotion = KodaMood.For(task, AssistantBusy?.Invoke() == true);
        LookAt?.Invoke(now);
        question.Focus();
    }

    private void CloseBubble()
    {
        asked = null;
        bubble.Visibility = Visibility.Collapsed;
        GiveFocusBack();
        if (!Busy && draft is null) ClearAnswer();   // work in progress and a draft that waits are still there when it opens again
        ConversationOpened(open: false);
    }

    /// <summary>What Koda says by itself, from the documentation of the block types and the state of the song; nothing is asked of a model.</summary>
    private void Explain()
    {
        BackToAnswer();
        KodaSubject now = SubjectNow();
        (Ample.Language.AmpleDocument? song, Ample.Language.SpecData? spec) = Knowledge?.Invoke() ?? (null, null);
        ShowSubject(now);
        bubble.Visibility = Visibility.Visible;
        if (KodaExplain.Local(now, song, spec, Problems?.Invoke()) is not { } local)
        {
            string hint = Backend is null ? "I can only say more about a block or the song; select one, or ask the assistant." : "That needs a real answer: ask me a question below.";
            Show(string.Empty, hint, string.Empty, fromDocs: false);
            face.Emotion = KodaEmotion.Confused;
            return;
        }

        if (FuseChainHost.Shared is { Plan: { } fusePlan } fuse && now.Block.Length > 0)
        {
            string sentence = KodaExplain.FuseSentence(
                fuse.States.TryGetValue(now.Block, out FuseKind kind) ? kind : null, fusePlan.Why, fuse.LookAheadMs, fuse.Measuring.GetValueOrDefault(now.Block));
            if (sentence.Length > 0) local = local with { Text = local.Text + " " + sentence };
        }

        said = (local.Title + "\n" + local.Text + "\n" + local.More).Trim();
        // the chips say already what it is: a title that only says it again is left out
        bool again = now.Items.Count == 1 && now.Items[0].Name.Contains(local.Title, StringComparison.OrdinalIgnoreCase);
        Show(again ? string.Empty : local.Title, local.Text, local.More, fromDocs: true);
        face.Emotion = KodaEmotion.Happy;
    }

    private void Show(string title, string text, string more, bool fromDocs)
    {
        NoteAnswer();   // R3: at the edge Koda peeks out instead of opening
        titleText.Text = title;
        titleText.Visibility = title.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        answerText.Foreground = TextBrush;
        answerText.Text = text;
        answerText.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;   // a question that was cleared had hidden it
        moreText.Text = more;
        moreText.Visibility = Visibility.Collapsed;
        detailsButton.Visibility = more.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        doButton.Visibility = Visibility.Collapsed;
        sourceTip.Content = fromDocs ? "This comes from the AMPLE documentation and the song itself: no assistant was asked." : string.Empty;
        sourceTip.IsOpen = false;
        System.Windows.Automation.AutomationProperties.SetHelpText(sourceText, sourceTip.Content as string ?? string.Empty);
        sourceText.Visibility = fromDocs ? Visibility.Visible : Visibility.Collapsed;
        answerButtons.Visibility = Visibility.Visible;
    }

    private static async System.Threading.Tasks.Task EndAsync(IAssistantBackend backend, string id)
    {
        try
        {
            await backend.RejectAsync(id, CancellationToken.None);
        }
        catch (AssistantException)
        {
            // it is gone already
        }
    }

    private void UpdatePill() => pill.Visibility = task is null ? Visibility.Visible : Visibility.Collapsed;

    // live and bare metal: the proposal is taken over at once through the same accept as the Accept button (the project's paths, a file changed meanwhile is refused),
    // and the bubble says what changed with a way back (the web's autoApply: "Done at once", "Nevermind, and undo")
    private async System.Threading.Tasks.Task ApplyLiveAsync(AssistantTask ready)
    {
        if (Backend is not { } backend || ProjectRoot?.Invoke() is not { Length: > 0 } root)
        {
            answerText.Text = "The change is ready, but there is no project to put it in.";
            answerButtons.Visibility = Visibility.Visible;
            return;
        }

        int mine = era;
        applying = true;
        try
        {
            IReadOnlyList<AssistantEditor> open = Editors?.Invoke() ?? [];
            (AssistantAccepted done, LiveChange change) = await System.Threading.Tasks.Task.Run(() => LiveApply.AcceptAllAsync(backend, ready, root, CancellationToken.None, open));
            if (mine != era) return;   // another project is open now: its editors have nothing to do with this
            liveChange = change.Count > 0 ? change : null;
            if (done.Count > 0) Applied?.Invoke(done);
            // what is taken over ends the conversation there: the next question begins a new one that knows what was said
            AssistantTask after = await System.Threading.Tasks.Task.Run(() => backend.GetAsync(ready.Id, long.MaxValue, CancellationToken.None));
            if (mine != era) return;
            task = after;
            string note = (ready.Answer.Length > 0 ? ready.Answer : ready.Summary).Trim();
            bool all = done.Count == ready.Changes.Count;
            Show("Done at once", string.Join(" ", new[] { note, liveChange is null ? done.Message : "Koda changed it directly.", all ? string.Empty : done.Message }
                .Where(s => s.Length > 0)), string.Empty, fromDocs: false);
            undoButton.Visibility = liveChange is null ? Visibility.Collapsed : Visibility.Visible;
            face.Emotion = liveChange is null ? KodaEmotion.Confused : KodaEmotion.Happy;
        }
        catch (AssistantException exception)
        {
            if (mine == era) Fail(exception.Message);
        }
        finally
        {
            if (mine == era) applying = false;
        }
    }

    private void UndoLive()
    {
        if (liveChange is not { } change) return;
        liveChange = null;
        (IReadOnlyList<string> restored, IReadOnlyList<string> skipped) = change.Undo();
        if (restored.Count + change.Edits.Count > 0) Reverted?.Invoke(restored, change.Back());
        Show("Undone", LiveApply.UndoMessage([.. restored, .. change.Edits.Select(e => e.Path)], skipped), string.Empty, fromDocs: false);
        undoButton.Visibility = Visibility.Collapsed;
        face.Emotion = skipped.Count == 0 ? KodaEmotion.Rest : KodaEmotion.Confused;
    }

    private static Button Chip(string label, string tip, Action run, bool primary = false)
    {
        Button button = new()
        {
            Content = label,
            Padding = new Thickness(10, 3, 10, 3),
            Margin = new Thickness(0, 0, 4, 4),
            Foreground = TextBrush,
            Background = primary ? Solid(0x1F, 0x8F, 0x7F) : Field,
            BorderThickness = new Thickness(0),
            FontFamily = UiFont,
            FontSize = 12,
            Cursor = Cursors.Hand,
            ToolTip = tip,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
