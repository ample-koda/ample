using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <content>
/// The bubble as a person uses it: what Koda looks at as chips that can be let go of, an answer that scrolls and can be selected and copied, buttons that wrap,
/// the question and the main buttons always in reach, a size the person sets with the grip, and a place that stays in the window next to Koda.
/// </content>
public sealed partial class KodaLayer
{
    private readonly WrapPanel looks = new() { Margin = new Thickness(0, 4, 0, 0), Visibility = Visibility.Collapsed };
    private readonly TranslateTransform bubbleShift = new();
    private readonly ScrollViewer scroller = new()
    {
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
        Focusable = false,
    };

    private readonly DispatcherTimer reactTimer = new() { Interval = TimeSpan.FromMilliseconds(700) };
    private readonly Thumb grip = new() { Width = 12, Height = 12, Cursor = Cursors.SizeNWSE, Focusable = true, Background = Brushes.Transparent };
    private readonly StackPanel content = new();
    private readonly StackPanel foot = new();
    private double bubbleWidth = KodaBubblePlace.DefaultWidth;
    private double answerHeight;
    private IInputElement? focusBefore;
    private KodaEmotion? reactThen;
    private int reactStage;

    /// <summary>The person lets go of one thing Koda looks at (the cross on its chip): the key of the thing, or null for all of them (Koda's menu).</summary>
    public event Action<string?>? LetGo;

    /// <summary>The person gave the bubble another size: its width and the height of the answer (0: as high as the window lets it be), to keep.</summary>
    public event Action<double, double>? BubbleSized;

    /// <summary>Gets the names on the chips of what Koda looks at, in order (for a test).</summary>
    internal IReadOnlyList<string> LookChips => [.. looks.Children.OfType<Border>().Select(b => (string)b.Tag)];

    /// <summary>Gets the size of the bubble as the person set it: its width and the height of the answer.</summary>
    internal (double Width, double AnswerHeight) BubbleSize => (bubbleWidth, answerHeight);

    /// <summary>Gets where the bubble is moved to stay in the window.</summary>
    internal (double X, double Y) BubbleShift => (bubbleShift.X, bubbleShift.Y);

    /// <summary>Gets the bubble (for a test that asks where it is).</summary>
    internal FrameworkElement Bubble => bubble;

    /// <summary>Gets the part of the bubble that scrolls.</summary>
    internal ScrollViewer AnswerScroller => scroller;

    // read-only text a person can select and copy, drawn like a line of text
    private static TextBox Readable(Brush colour, double size, Thickness margin, FontWeight? weight = null) => new()
    {
        IsReadOnly = true,
        IsReadOnlyCaretVisible = false,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Foreground = colour,
        FontFamily = UiFont,
        FontSize = size,
        FontWeight = weight ?? FontWeights.Normal,
        TextWrapping = TextWrapping.Wrap,
        Padding = new Thickness(0),
        Margin = margin,
        IsTabStop = false,   // the keyboard goes to the question and the buttons; the mouse selects, Ctrl+C copies
        SelectionBrush = Accent,
    };

    // the same for an answer: its bold, its code and its lists are drawn
    private static MarkdownBox Drawn(Brush colour, double size, Thickness margin) => new()
    {
        IsReadOnly = true,
        IsReadOnlyCaretVisible = false,
        BorderThickness = new Thickness(0),
        Background = Brushes.Transparent,
        Foreground = colour,
        FontFamily = UiFont,
        FontSize = size,
        Padding = new Thickness(0),
        Margin = margin,
        IsTabStop = false,
        SelectionBrush = Accent,
        VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,   // the bubble scrolls
    };

    // the inside of the bubble: the head and the chips on top, the question and the buttons at the bottom, and between them the part that scrolls
    private FrameworkElement LayOutBubble(UIElement head, UIElement first, UIElement titleRow, UIElement question, UIElement buttons)
    {
        AutomationProperties.SetName(answerText, "Koda's answer");
        AutomationProperties.SetName(moreText, "Koda's details");
        AutomationProperties.SetName(titleText, "Koda's title");
        AutomationProperties.SetName(looks, "What Koda looks at");
        AutomationProperties.SetName(scroller, "Koda's answer, scrolling");
        AutomationProperties.SetName(grip, "Resize Koda's bubble");
        grip.ToolTip = "Drag to make the bubble wider or higher (double-click: the usual size; with the keyboard: the arrow keys)";
        grip.Template = GripTemplate();
        grip.DragDelta += (_, e) => ResizeBubble(-e.HorizontalChange, -e.VerticalChange, done: false);
        grip.DragCompleted += (_, _) => BubbleSized?.Invoke(bubbleWidth, answerHeight);
        grip.MouseDoubleClick += (_, _) => SetBubbleSize(0, 0, tell: true);
        grip.KeyDown += (_, e) =>
        {
            (double w, double h) = e.Key switch { Key.Left => (20, 0), Key.Right => (-20, 0), Key.Up => (0, 20), Key.Down => (0, -20), _ => (0.0, 0.0) };
            if (w == 0 && h == 0) return;
            ResizeBubble(w, h, done: true);
            e.Handled = true;
        };

        content.Children.Add(first);
        content.Children.Add(titleRow);
        content.Children.Add(answerText);
        content.Children.Add(moreText);
        scroller.Content = content;
        answerText.TextChanged += (_, _) => scroller.ScrollToHome();   // a new answer is read from its start
        foot.Children.Add(answerButtons);
        foot.Children.Add(question);
        foot.Children.Add(buttons);
        DockPanel top = new() { LastChildFill = true };
        DockPanel.SetDock(grip, Dock.Left);
        grip.VerticalAlignment = VerticalAlignment.Top;
        grip.Margin = new Thickness(-8, -6, 4, 0);
        top.Children.Add(grip);
        top.Children.Add(head);
        DockPanel inner = new() { LastChildFill = true };
        foreach (UIElement above in new UIElement[] { top, looks })
        {
            DockPanel.SetDock(above, Dock.Top);
            inner.Children.Add(above);
        }

        DockPanel.SetDock(foot, Dock.Bottom);
        inner.Children.Add(foot);
        inner.Children.Add(scroller);
        return inner;
    }

    // The panels of a conversation. What can be long (a draft with its files, the choices, a request for permission) scrolls with the answer and is scrolled
    // into view when it comes; the row with Stop stays at the bottom with the main buttons, always in reach.
    private void PlacePanels(FrameworkElement draftRows, FrameworkElement choices, FrameworkElement asking, FrameworkElement conversation)
    {
        foreach (FrameworkElement panel in new[] { draftRows, choices, asking })
        {
            content.Children.Add(panel);
            panel.IsVisibleChanged += (_, _) =>
            {
                if (!panel.IsVisible) return;
                scroller.UpdateLayout();
                scroller.ScrollToEnd();
            };
        }

        foot.Children.Insert(0, conversation);
    }

    private static ControlTemplate GripTemplate()
    {
        FrameworkElementFactory mark = new(typeof(System.Windows.Shapes.Path));
        mark.SetValue(System.Windows.Shapes.Path.DataProperty, Geometry.Parse("M0 10L10 0M0 5L5 0"));
        mark.SetValue(System.Windows.Shapes.Shape.StrokeProperty, MutedBrush);
        mark.SetValue(System.Windows.Shapes.Shape.StrokeThicknessProperty, 1.4);
        FrameworkElementFactory back = new(typeof(Border));
        back.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        back.AppendChild(mark);
        return new ControlTemplate(typeof(Thumb)) { VisualTree = back };
    }

    // The bubble takes no room in the layer: it hangs on a line of no height above Koda, its right edge on Koda's, and grows up and to the left. So the layer
    // is as big as Koda alone and is never cut by the window, wherever the bubble goes.
    private Canvas HoldBubble()
    {
        Canvas holder = new() { Height = 0 };
        Canvas.SetRight(bubble, 0);
        Canvas.SetBottom(bubble, 0);
        holder.Children.Add(bubble);
        return holder;
    }

    private void InitBubble()
    {
        bubble.RenderTransform = bubbleShift;
        bubble.Width = bubbleWidth;
        bubble.SizeChanged += (_, _) => PlaceBubble();
        bubble.IsVisibleChanged += (_, _) => PlaceBubble();
        SizeChanged += (_, _) => PlaceBubble();
        Loaded += (_, _) =>
        {
            if (Parent is FrameworkElement area) area.SizeChanged += (_, _) => PlaceBubble();
            PlaceBubble();
        };
        reactTimer.Tick += (_, _) => ReactStep();
        // a right-click on Koda: its own menu, as on the web (made when it opens, so it says what is true then)
        face.ContextMenu = new ContextMenu();
        face.ContextMenuOpening += (_, e) =>
        {
            if (presence.Place == KodaPlace.Visible) FillMenu(face.ContextMenu);
            else e.Handled = true;   // away or on its way: nothing to choose
        };
        Unloaded += (_, _) => reactTimer.Stop();
    }

    /// <summary>Fills Koda's own menu: ask, what does this do, let go, mute, hide (the web's menu without the model, the size of Koda and the sign-in).</summary>
    /// <param name="menu">The menu to fill.</param>
    internal void FillMenu(ContextMenu menu)
    {
        ArgumentNullException.ThrowIfNull(menu);
        menu.Items.Clear();
        KodaSubject now = SubjectNow();
        Add("Ask Koda…", "Open the bubble and write a question", Open);
        Add("What does this do?", "Koda tells what the documentation and the song say about what it looks at (no assistant needed)", OpenAndExplain);
        if (now.Pointed)
        {
            string what = now.Items.Count == 1 ? $"Let go of {now.Items[0].Name}" : $"Let go of all {now.Items.Count} things";
            Add(what, "Koda no longer looks at what you pointed it at", () => LetGo?.Invoke(null));
        }

        menu.Items.Add(new Separator());
        Add(presence.Muted ? "Unmute" : "Mute", presence.Muted ? "Koda speaks again" : "Koda keeps quiet (a tape over the mouth)", () => SetMuted(!presence.Muted));
        Add("Hide Koda", "Koda sinks into the nearest edge of the window; the note that stays there brings Koda back", HideToEdge);

        void Add(string header, string tip, Action run)
        {
            MenuItem item = new() { Header = header, ToolTip = tip };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
    }

    /// <summary>Puts back the size the person gave the bubble (0 for a width or a height: the usual one).</summary>
    /// <param name="width">The width of the bubble.</param>
    /// <param name="height">The height of the answer.</param>
    public void SetBubbleSize(double width, double height) => SetBubbleSize(width, height, tell: false);

    private void SetBubbleSize(double width, double height, bool tell)
    {
        bubbleWidth = KodaBubblePlace.Width(width);
        answerHeight = KodaBubblePlace.Height(height);
        PlaceBubble();
        if (tell) BubbleSized?.Invoke(width > 0 ? bubbleWidth : 0, answerHeight);
    }

    /// <summary>The grip was dragged: the bubble gets wider and the answer higher by this much (the bubble grows to the left and up, away from Koda).</summary>
    /// <param name="wider">How much wider.</param>
    /// <param name="higher">How much higher.</param>
    /// <param name="done">Whether the size is kept now (the grip was let go).</param>
    internal void ResizeBubble(double wider, double higher, bool done)
    {
        bubbleWidth = KodaBubblePlace.Width(bubbleWidth + wider);
        if (higher != 0) answerHeight = KodaBubblePlace.Height(Math.Max(60, (answerHeight > 0 ? answerHeight : scroller.ActualHeight) + higher));
        PlaceBubble();
        if (done) BubbleSized?.Invoke(bubbleWidth, answerHeight);
    }

    // the bubble stays in the window next to Koda: above it, under it when there is no room above, moved in from the edges, never bigger than the room it has
    private void PlaceBubble()
    {
        if (Parent is not FrameworkElement area || area.ActualWidth <= 0) return;
        scroller.MaxHeight = answerHeight > 0 ? answerHeight : double.PositiveInfinity;
        // the layer is cut to its place in the area, so the bubble is never wider than that place
        double room = Math.Max(KodaBubblePlace.MinWidth, area.ActualWidth - Math.Max(Margin.Left + Margin.Right, 2 * KodaBubblePlace.Edge));
        bubble.Width = Math.Min(bubbleWidth, room);
        if (bubble.Visibility != Visibility.Visible || Pet() is not { } p || bubble.ActualWidth <= 0) return;
        // what must always show: all of the bubble but the part that scrolls, and a few lines of that
        double fixedParts = Math.Max(0, bubble.ActualHeight - scroller.ActualHeight);
        double need = Math.Max(KodaBubblePlace.MinHeight, fixedParts + Math.Min(70, scroller.ExtentHeight));
        double wish = fixedParts + (answerHeight > 0 ? Math.Min(answerHeight, scroller.ExtentHeight) : scroller.ExtentHeight) + 4;
        KodaBubbleSpot spot = KodaBubblePlace.Of(p.Left, p.Top, p.Width, p.Height, p.AreaWidth, p.AreaHeight, bubble.Width, Math.Max(wish, need), need);
        bubble.MaxHeight = spot.MaxHeight;
        if (bubble.Parent is UIElement holder) SetZIndex(holder, spot.Over ? 1 : 0);   // a bubble that lies over Koda is in front of it, so it can be read
        try
        {
            // from where the layout really put it and the size it really has (the numbers alone guess both)
            Rect now = bubble.TransformToAncestor(area).TransformBounds(new Rect(bubble.RenderSize));
            bubbleShift.X = KodaBubblePlace.Sideways(now.Left - bubbleShift.X, now.Width, area.ActualWidth);
            bubbleShift.Y = KodaBubblePlace.Down(spot, now.Top - bubbleShift.Y, now.Height, p.Top, p.Height, area.ActualHeight);
        }
        catch (InvalidOperationException)
        {
            bubbleShift.X = spot.Dx;
            bubbleShift.Y = spot.Dy;
        }
    }

    // what Koda looks at, on top of the bubble: one chip per thing; a thing the person pointed Koda at has a cross that lets go of it
    private void ShowSubject(KodaSubject now)
    {
        looks.Children.Clear();
        if (now.Items.Count == 0)
        {
            subjectText.Text = now.Label;
            looks.Visibility = Visibility.Collapsed;
            return;
        }

        subjectText.Text = (now.File.Length > 0 ? $"In {now.File}, " : string.Empty) + (now.Pointed ? "Koda looks at:" : "Koda looks at what is chosen:");
        foreach (KodaItem item in now.Items)
        {
            TextBlock name = new()
            {
                Text = item.Name,
                Foreground = TextBrush,
                FontFamily = UiFont,
                FontSize = 11.5,
                MaxWidth = 190,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
            };
            StackPanel row = new() { Orientation = Orientation.Horizontal };
            row.Children.Add(name);
            if (now.Pointed && asked is null)
            {
                string key = item.Key;
                Button cross = new()
                {
                    Content = "\u00D7",
                    Padding = new Thickness(4, 0, 4, 1),
                    Margin = new Thickness(4, 0, -4, 0),
                    Background = Brushes.Transparent,
                    Foreground = MutedBrush,
                    BorderThickness = new Thickness(0),
                    FontSize = 12,
                    Cursor = Cursors.Hand,
                    ToolTip = $"Koda lets go of {item.Name}",
                };
                AutomationProperties.SetName(cross, $"Let go of {item.Name}");
                cross.Click += (_, _) => LetGo?.Invoke(key);
                row.Children.Add(cross);
            }

            Border chip = new()
            {
                Child = row,
                Tag = item.Name,
                Background = Field,
                BorderBrush = Accent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1, 7, 2),
                Margin = new Thickness(0, 0, 4, 4),
                ToolTip = item.Says,
            };
            AutomationProperties.SetName(chip, "Koda looks at " + item.Name);
            looks.Children.Add(chip);
        }

        looks.Visibility = Visibility.Visible;
    }

    /// <summary>What Koda looks at changed while the bubble is open (a thing was added or let go of): the chips follow.</summary>
    public void SubjectChanged()
    {
        if (bubble.Visibility == Visibility.Visible && asked is null) ShowSubject(SubjectNow());
    }

    // the keyboard comes back to where it was when the bubble closes (the editor, a field), so Esc never leaves the person nowhere
    private void RememberFocus()
    {
        if (bubble.Visibility == Visibility.Visible) return;
        focusBefore = Keyboard.FocusedElement is DependencyObject held && !IsInBubble(held) ? Keyboard.FocusedElement : null;
    }

    private void GiveFocusBack()
    {
        IInputElement? back = focusBefore;
        focusBefore = null;
        if (!IsKeyboardFocusWithin) return;   // the person is already somewhere else
        if (back is UIElement { IsVisible: true, IsEnabled: true } element) element.Focus();
        else Keyboard.ClearFocus();
    }

    private bool IsInBubble(DependencyObject element)
    {
        for (DependencyObject? o = element; o is not null; o = o is Visual ? VisualTreeHelper.GetParent(o) : LogicalTreeHelper.GetParent(o))
        {
            if (ReferenceEquals(o, this)) return true;
        }

        return false;
    }

    /// <summary>
    /// Koda reacts to being pointed at something, as on the web: the startle ("hah!") and then the asking face while it looks, or a puzzled face when nothing is
    /// there. A Koda that works on a question, or is away, keeps its face.
    /// </summary>
    /// <param name="first">The face it makes at once.</param>
    /// <param name="then">The face it settles into after 0.7 s, or null: back to its mood.</param>
    internal void React(KodaEmotion first, KodaEmotion? then = null)
    {
        if (task is { Active: true } || presence.Place != KodaPlace.Visible || presence.Muted) return;
        face.Emotion = KodaEmotion.Rest;   // a fresh pop each time, also when it was startled already
        face.Emotion = first;
        reactThen = then;
        reactStage = 1;
        reactTimer.Stop();
        reactTimer.Start();
    }

    /// <summary>The next step of a reaction (the timer calls it after 0.7 s, and once more: a test calls it itself).</summary>
    internal void ReactStep()
    {
        if (reactStage == 1 && reactThen is { } then && face.Emotion is KodaEmotion.Surprised or KodaEmotion.Confused or KodaEmotion.Shy)
        {
            face.Emotion = then;
            reactStage = 2;
            return;
        }

        reactTimer.Stop();
        bool reacting = face.Emotion is KodaEmotion.Surprised or KodaEmotion.Confused or KodaEmotion.Asking or KodaEmotion.Shy;
        if (reactStage > 0 && reacting && task is not { Active: true }) face.Emotion = KodaMood.For(task, AssistantBusy?.Invoke() == true);
        reactStage = 0;
    }
}
