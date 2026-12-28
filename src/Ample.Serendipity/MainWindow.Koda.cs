using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using AvalonDock.Controls;
using AvalonDock.Layout;

namespace Ample.Serendipity;

/// <content>
/// What Koda looks at in the window: the things the person pointed it at (Ctrl and drag from Koda, Ctrl+Shift adds, "Ask Koda about this" in a menu), or else
/// what is chosen in the view. The same list makes the lines of Koda and the question, so a line never goes to a thing the question does not name.
/// </content>
public partial class MainWindow
{
    private readonly List<KodaPick> kodaPicks = [];   // what the person pointed Koda at, until it is let go of

    private IReadOnlyList<KodaPick> kodaLooks = [];   // what the last subject was made of (the picks, or what is chosen)

    /// <summary>What Koda looks at: the things it was pointed at, else the text selected in the Source view, else the chosen blocks, else the file in view.</summary>
    private KodaSubject KodaSubjectNow()
    {
        if (session is not { } open || ActiveDocument is not { } doc) return new KodaSubject(string.Empty, string.Empty, string.Empty);
        KodaFileInView();
        kodaPicks.RemoveAll(p => !p.Lives);
        kodaLooks = kodaPicks.Count > 0 ? [.. kodaPicks] : ActiveSong?.KodaChosen() ?? [];
        string file = open.RelativePath(doc.Path);
        return kodaLooks.Count == 0 ? new KodaSubject(file, string.Empty, string.Empty) : KodaSubject.Of(file, [.. kodaLooks.Select(p => p.Current)], kodaPicks.Count > 0);
    }

    private IStudioDocument? kodaPicksOf;   // the file that was in view when Koda was pointed

    // another file comes in view: what Koda was pointed at in the file before is let go of (a block of that song is not a block of this one); tabs and files stay
    private void KodaFileInView()
    {
        if (kodaPicks.Count == 0 || ReferenceEquals(ActiveDocument, kodaPicksOf)) return;
        kodaPicksOf = ActiveDocument;
        if (kodaPicks.RemoveAll(p => p.Item.Kind is not ("tab" or "file" or "type" or "template")) > 0) KodaHelper.SubjectChanged();
    }

    // the one block Koda was pointed at (its neon follows that block), or null
    private string? KodaPointedBlock() => kodaPicks.Count == 1 && kodaPicks[0].Item is { Kind: "block" or "field" } item ? item.Block : null;

    // the document tab under a point of the window, or null (Koda can look at a whole file: the tab of a song)
    private KodaPick? TabAt(Point inWindow)
    {
        if (InputHitTest(inWindow) is not DependencyObject hit || session is not { } open) return null;
        for (DependencyObject? at = hit; at is not null; at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at))
        {
            if (at is not LayoutDocumentTabItem { Model: LayoutDocument { Content: IStudioDocument doc } } tab) continue;
            return new KodaPick(KodaItems.Tab(open.RelativePath(doc.Path)), tab, () => new Rect(tab.RenderSize))
            {
                Alive = () => ItemOf(doc) is not null,   // until the file is closed
                Choose = () =>
                {
                    if (ItemOf(doc) is { } item) item.IsActive = true;   // the file becomes the one in view
                },
            };
        }

        return null;
    }

    // the person pointed Koda at a point of the window (Ctrl and drag from Koda, as on the web): Koda looks at what is there; Ctrl+Shift adds
    private void KodaAimed(Point inWindow, bool add)
    {
        if ((TabAt(inWindow) ?? KodaTargets.At(this, inWindow, KodaHelper)) is not { } pick)
        {
            KodaHelper.React(KodaEmotion.Confused);
            Status.Text = "Koda finds nothing with a name there. Let go on a block, a wire, a field, a clip, a note, a strip, a file, a tab, a line of code or a button.";
            return;
        }

        KodaPoint(pick, add);
    }

    private string? kodaOver;   // the thing under the line while Koda is aimed (empty: nothing with a name)

    private long kodaOverAt;

    // while the line is dragged Koda reacts at once to what the pointer is over, as on the web (aimReact): something new startles it, nothing puzzles it
    private void KodaOver(Point? at)
    {
        if (at is not { } point)
        {
            kodaOver = null;
            return;
        }

        if (kodaOver is not null && Environment.TickCount64 - kodaOverAt < 50) return;   // the web looks 20 times a second at most too
        kodaOverAt = Environment.TickCount64;
        KodaPick? pick = TabAt(point) ?? KodaTargets.At(this, point, KodaHelper);
        string key = pick?.Item.Key ?? string.Empty;
        if (key == kodaOver) return;
        kodaOver = key;
        if (pick is null) KodaHelper.React(KodaEmotion.Confused);
        else if (kodaPicks.Any(p => p.Item.Key == key)) KodaHelper.React(KodaEmotion.Shy);   // letting go here lets go of it
        else KodaHelper.React(KodaEmotion.Surprised, KodaEmotion.Asking);
        Status.Text = pick is null ? "Nothing with a name here" : pick.Item.Name;
    }

    /// <summary>Koda is pointed at a thing: it looks at it alone, or next to the others; pointed at a thing it looks at already, it lets go of that one (as on the web).</summary>
    /// <param name="pick">The thing.</param>
    /// <param name="add">Whether it comes next to the others.</param>
    internal void KodaPoint(KodaPick pick, bool add)
    {
        ArgumentNullException.ThrowIfNull(pick);
        kodaPicks.RemoveAll(p => !p.Lives);
        if (kodaPicks.FirstOrDefault(p => p.Item.Key == pick.Item.Key) is { } held)
        {
            KodaLetGo(held.Item.Key);
            Status.Text = $"Koda let go of {held.Item.Name}.";
            return;
        }

        if (add && kodaPicks.Count >= KodaItems.Most)
        {
            Status.Text = $"Koda looks at {KodaItems.Most} things at most: let go of one first.";
            return;
        }

        if (!add) kodaPicks.Clear();   // their lines fade: the alive of each asks this list
        kodaPicks.Add(pick);
        kodaPicksOf = ActiveDocument;
        // next to other things a tab is only looked at: going to its file would let go of the blocks of this one
        if (!add || pick.Item.Kind != "tab") pick.Choose?.Invoke();
        KodaLines.LookAlso(() => pick.In(KodaLines), () => kodaPicks.Contains(pick) && pick.Lives);
        KodaHelper.React(KodaEmotion.Surprised, KodaEmotion.Asking);   // the "hah!" of the web
        KodaHelper.SubjectChanged();
        Status.Text = (kodaPicks.Count > 1 ? $"Koda looks at {KodaItems.Name([.. kodaPicks.Select(p => p.Item)])}" : $"Koda looks at {pick.Item.Name}")
            + ". Press Koda to ask about it; point at it again to let go.";
    }

    /// <summary>Gets the things Koda was pointed at (for a test).</summary>
    internal IReadOnlyList<KodaItem> KodaPointed => [.. kodaPicks.Select(p => p.Item)];

    // Koda lets go of one thing (its chip in the bubble, or pointed at again), or of all of them
    private void KodaLetGo(string? key)
    {
        if (key is null) kodaPicks.Clear();
        else kodaPicks.RemoveAll(p => p.Item.Key == key);
        KodaHelper.SubjectChanged();
    }

    /// <summary>Lines from Koda to what Koda looks at, for as long as the bubble is open (the things it was pointed at keep their own lines).</summary>
    private void KodaLookAt(KodaSubject subject)
    {
        if (subject.Items.Count > 0 && subject.Items.Select(i => i.Key).SequenceEqual(kodaLooks.Select(p => p.Item.Key)))
        {
            if (subject.Pointed) return;
            bool first = true;
            foreach (KodaPick pick in kodaLooks)
            {
                KodaPick shown = pick;
                bool Alive() => KodaHelper.BubbleOpen && kodaPicks.Count == 0 && shown.Lives;
                if (first) KodaLines.Look(() => shown.In(KodaLines), Alive);
                else KodaLines.LookAlso(() => shown.In(KodaLines), Alive);
                first = false;
            }

            return;
        }

        SongDocument? song = ActiveSong;
        if (song is null || (subject.Block.Length == 0 && subject.Selection.Length == 0)) return;
        KodaLines.Look(() => song.KodaTarget(subject.Block, subject.Selection.Length > 0, KodaLines), () => KodaHelper.BubbleOpen && ReferenceEquals(ActiveSong, song));
    }

    // every context menu of the Studio gets "Ask Koda about this" for the thing under the pointer, unless the menu has its own
    private void KodaInMenus()
    {
        if (kodaMenusHooked) return;
        kodaMenusHooked = true;
        EventManager.RegisterClassHandler(
            typeof(Window),   // also the piano roll, a synth, the history in windows of their own
            ContextMenuOpeningEvent,
            new ContextMenuEventHandler((sender, e) =>
            {
                if (sender is not Window at || Application.Current?.MainWindow is not MainWindow window) return;
                window.kodaMenuAt = e.OriginalSource as DependencyObject;
                window.kodaMenuPoint = e.CursorLeft >= 0 ? Mouse.GetPosition(at) : null;   // -1: opened with the keyboard
            }),
            handledEventsToo: true);   // a view that opens its own menu still tells where
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((sender, _) =>
        {
            if (sender is ContextMenu menu && Application.Current?.MainWindow is MainWindow window) window.KodaAddToMenu(menu);
        }));
    }

    private static bool kodaMenusHooked;   // the class handler is for the whole program: once

    private DependencyObject? kodaMenuAt;

    private Point? kodaMenuPoint;

    internal const string AskKodaHeader = "Ask Koda about this";

    private static readonly object KodaMenuMark = new();

    private void KodaAddToMenu(ContextMenu menu)
    {
        if (!settings.Assistant.KodaOn || menu.ItemsSource is not null) return;
        // a menu that is opened again: the item of last time was about the thing of last time
        foreach (FrameworkElement mine in menu.Items.OfType<FrameworkElement>().Where(i => ReferenceEquals(i.Tag, KodaMenuMark)).ToList()) menu.Items.Remove(mine);
        if (menu.Items.OfType<MenuItem>().Any(i => i.Header is string h && h.StartsWith("Ask Koda", StringComparison.Ordinal))) return;   // the menu has its own
        // the thing the menu was opened on: the element that was pressed, at the point of the press; with the keyboard, the control the menu belongs to
        DependencyObject? on = kodaMenuAt ?? menu.PlacementTarget;
        Point? pressedAt = kodaMenuPoint;
        (kodaMenuAt, kodaMenuPoint) = (null, null);   // a menu that a button opens next is not about this place
        if (on is null || Window.GetWindow(on) is not { } root || !MayAskFrom(root) || (on is Visual seen && seen.IsDescendantOf(KodaHelper))) return;   // not Koda's own menu
        Point at = pressedAt ?? (on is UIElement control ? control.TranslatePoint(new Point(control.RenderSize.Width / 2, control.RenderSize.Height / 2), root) : default);
        KodaPick? pick = (pressedAt is { } pressed && ReferenceEquals(root, this) ? TabAt(pressed) : null) ?? KodaTargets.From(on, root, at);

        if (pick is null) return;
        KodaPick about = pick;
        MenuItem ask = new() { Header = AskKodaHeader, Tag = KodaMenuMark, ToolTip = $"Koda looks at {about.Item.Name} and tells what it knows about it" };
        ask.Click += (_, _) => AskKodaAbout(about);
        if (menu.Items.Count > 0) menu.Items.Add(new Separator { Tag = KodaMenuMark });
        menu.Items.Add(ask);
    }

    /// <summary>"Ask Koda about this" on a thing: Koda comes, looks at it alone and says what it knows.</summary>
    internal void AskKodaAbout(KodaPick pick)
    {
        if (!settings.Assistant.KodaOn) SetKoda(true);
        if (kodaPicks.All(p => p.Item.Key != pick.Item.Key)) KodaPoint(pick, add: false);
        if (Window.GetWindow(pick.Owner) is { } other && !ReferenceEquals(other, this)) Activate();   // Koda answers in this window
        KodaHelper.OpenAndExplain();
    }

    // while a dialog waits for an answer this window takes no input, so Koda could not be answered or closed
    private bool MayAskFrom(Window root) => ReferenceEquals(root, this) || !System.Windows.Interop.ComponentDispatcher.IsThreadModal;

    // the shortcut: the control with the keyboard; a view that draws its own things has its choice, which Koda looks at anyway
    private void AskKodaAboutFocus()
    {
        if (!settings.Assistant.KodaOn) SetKoda(true);
        if (Keyboard.FocusedElement is UIElement focused && Window.GetWindow(focused) is { } root && MayAskFrom(root) && !focused.IsDescendantOf(KodaHelper)
            && !(ReferenceEquals(root, this) && focused is IKodaTarget or ICSharpCode.AvalonEdit.Editing.TextArea)
            && KodaTargets.From(focused, root, focused.TranslatePoint(new Point(focused.RenderSize.Width / 2, focused.RenderSize.Height / 2), root)) is { } pick)
        {
            AskKodaAbout(pick);
            return;
        }

        KodaHelper.OpenAndExplain();
    }
}
