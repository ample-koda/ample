using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>The kind of a short notice: it sets the colour of the edge, the icon and the word a screen reader hears first (<see cref="ToastLook"/>).</summary>
public enum ToastKind
{
    /// <summary>A finished action (saved, copied, built): a green check.</summary>
    Info,

    /// <summary>Something went wrong or was refused: a red cross.</summary>
    Error,

    /// <summary>It was done, but something needs a look: an amber warning sign.</summary>
    Warning,
}

/// <summary>How each kind of notice looks (Z15): its own colour and icon, the colours of the Error List, so success and failure never look the same.</summary>
public static class ToastLook
{
    /// <summary>The colour of the edge and the icon, the icon (Segoe MDL2 Assets) and the word a screen reader hears first.</summary>
    /// <param name="kind">The kind.</param>
    public static (Color Edge, string Glyph, string Spoken) Of(ToastKind kind) => kind switch
    {
        ToastKind.Error => (Color.FromRgb(0xF4, 0x87, 0x71), Icon(0xE783), "Problem: "),   // the error red of the Error List, ErrorBadge
        ToastKind.Warning => (Color.FromRgb(0xCC, 0xA7, 0x00), Icon(0xE7BA), "Warning: "),   // the warning amber of the Error List, Warning
        _ => (Color.FromRgb(0x89, 0xD1, 0x85), Icon(0xE73E), string.Empty),   // a success green, CheckMark
    };

    // a character of Segoe MDL2 Assets (a private-use code point, written as a number so the source shows it)
    private static string Icon(int code) => ((char)code).ToString();

    /// <summary>The height kept free at the bottom of the document area: the view tabs of a song (Blocks, Source, ...) stay visible under the notices.</summary>
    public const double BelowTabs = 40;

    /// <summary>
    /// The margin that puts the notices in the bottom right corner of the document area (Z15), above its view tabs, instead of over the Properties panel; null when
    /// the area is not there or too small (then the corner of the window is used).
    /// </summary>
    /// <param name="area">The document area, in the coordinates of the notices' parent.</param>
    /// <param name="parent">The size of the notices' parent.</param>
    public static Thickness? Margin(Rect area, Size parent)
    {
        if (area.IsEmpty || area.Width < 200 || area.Height < 120) return null;
        double right = Math.Max(0, parent.Width - area.Right) + 14;
        double bottom = Math.Max(0, parent.Height - area.Bottom) + BelowTabs;
        return new Thickness(0, 0, right, bottom);
    }

    /// <summary>The margin of a notice with a button: at the same height as the others, from the left edge of the document area to its right edge at most.</summary>
    /// <param name="area">The document area, in the coordinates of the notice's parent.</param>
    /// <param name="parent">The size of the notice's parent.</param>
    /// <returns>The margin, or null when the area is not there or too small.</returns>
    public static Thickness? WideMargin(Rect area, Size parent) =>
        Margin(area, parent) is { } corner ? corner with { Left = Math.Max(0, area.Left) + 14 } : null;
}

/// <summary>
/// The list rules of the short notices (O1), without any window: at most <see cref="MaxShown"/> are kept (the oldest goes first), the same text twice in a row
/// refreshes the notice that is there instead of stacking, and a notice that is older than <see cref="Lifetime"/> is expired.
/// </summary>
public sealed class ToastList
{
    /// <summary>The most notices on screen at once.</summary>
    public const int MaxShown = 3;

    /// <summary>How long a notice stays before it fades.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(4);

    private readonly List<(long Id, string Text, ToastKind Kind, DateTime At)> items = [];
    private long lastId;

    /// <summary>The notices on screen now, oldest first; each has its own id, so two notices with the same text are never mixed up.</summary>
    public IReadOnlyList<(long Id, string Text, ToastKind Kind, DateTime At)> Items => items;

    /// <summary>The id of the newest notice (the one <see cref="Add"/> made or refreshed), or 0 when there is none.</summary>
    public long NewestId => items.Count > 0 ? items[^1].Id : 0;

    /// <summary>Adds a notice.</summary>
    /// <param name="text">The text.</param>
    /// <param name="kind">The kind.</param>
    /// <param name="now">The time now.</param>
    /// <returns>The notices that were taken off to make room (the oldest ones) and whether the text only refreshed the newest one.</returns>
    public (IReadOnlyList<string> Dropped, bool Refreshed) Add(string text, ToastKind kind, DateTime now)
    {
        if (items.Count > 0 && items[^1].Text == text && items[^1].Kind == kind)
        {
            items[^1] = (items[^1].Id, text, kind, now);
            return ([], true);
        }

        items.Add((++lastId, text, kind, now));
        List<string> dropped = [];
        while (items.Count > MaxShown)
        {
            dropped.Add(items[0].Text);
            items.RemoveAt(0);
        }

        return (dropped, false);
    }

    /// <summary>
    /// Takes off the notice with this id (it faded on screen). A notice that was already dropped to make room is not there any more, and then nothing is taken
    /// off: matching by text took a later notice with the same text instead, so the list and the screen drifted apart and more than three were shown.
    /// </summary>
    /// <param name="id">The id (<see cref="NewestId"/> right after it was added).</param>
    /// <returns>Whether it was there.</returns>
    public bool Remove(long id)
    {
        int at = items.FindIndex(i => i.Id == id);
        if (at < 0) return false;
        items.RemoveAt(at);
        return true;
    }

    /// <summary>Takes off the notices that are older than <see cref="Lifetime"/>.</summary>
    /// <param name="now">The time now.</param>
    /// <returns>How many were taken off.</returns>
    public int Expire(DateTime now) => items.RemoveAll(i => now - i.At >= Lifetime);
}

/// <summary>
/// Short notices in the bottom right corner of the main window (O1): they fade after a few seconds, never take the focus or a click, stack at most three, and are
/// announced to a screen reader (a polite live region). <see cref="Show"/> is safe to call from any thread; before a window has attached the host it does nothing.
/// The status line stays: a notice repeats it, it does not replace it.
/// </summary>
public sealed class ToastHost : StackPanel
{
    private static ToastHost? current;
    private readonly ToastList list = new();
    private readonly Dictionary<Border, DispatcherTimer> timers = [];

    /// <summary>Makes the host that sits in the main window.</summary>
    public ToastHost()
    {
        Orientation = Orientation.Vertical;
        HorizontalAlignment = HorizontalAlignment.Right;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(0, 0, 18, 18);
        IsHitTestVisible = false;
        Focusable = false;
        AutomationProperties.SetName(this, "Notices");
        AutomationProperties.SetLiveSetting(this, AutomationLiveSetting.Polite);
        current = this;
        Unloaded += (_, _) => { if (ReferenceEquals(current, this)) current = null; };
    }

    /// <summary>Gets or sets where the notices go, asked when one is shown (the margin inside the host's parent), or null for the corner of the window.</summary>
    public Func<Thickness?>? Place { get; set; }

    /// <summary>Shows a notice at full opacity at once (for the picture mode).</summary>
    public static bool Immediate { get; set; }

    /// <summary>The number of notices on screen.</summary>
    public int Count => Children.Count;

    /// <summary>The texts on screen, oldest first.</summary>
    public IReadOnlyList<string> Texts => [.. Children.OfType<Border>().Select(b => ((Shown)b.Tag).Text)];

    /// <summary>Shows a short notice in the main window.</summary>
    /// <param name="text">What happened, in a sentence.</param>
    /// <param name="kind">The kind.</param>
    public static void Show(string text, ToastKind kind = ToastKind.Info)
    {
        ToastHost? host = current;
        if (host is null || string.IsNullOrWhiteSpace(text)) return;
        if (host.Dispatcher.CheckAccess()) host.Add(text.Trim(), kind);
        else host.Dispatcher.BeginInvoke(() => host.Add(text.Trim(), kind));
    }

    private void Add(string text, ToastKind kind)
    {
        (IReadOnlyList<string> dropped, bool refreshed) = list.Add(text, kind, DateTime.UtcNow);
        if (refreshed)
        {
            if (Children.Count > 0 && Children[^1] is Border same) Arm(same, revive: true);
            return;
        }

        foreach (string _ in dropped)
        {
            if (Children.Count > 0 && Children[0] is Border old) OffScreen(old);   // the list has let it go already; the screen follows in the same order
        }

        if (Place?.Invoke() is { } margin) Margin = margin;   // inside the document area, above its view tabs and the status bar (Z15)
        text = UserFolderText.InText(text);
        (Color edgeColour, string glyph, string spoken) = ToastLook.Of(kind);
        Brush edge = new SolidColorBrush(StudioTheme.Map(edgeColour));   // the theme's own error, warning and success colours
        TextBlock label = new()
        {
            Text = text,
            Foreground = new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)),
            FontFamily = new FontFamily("Segoe UI"),
            FontSize = 13,
            TextWrapping = TextWrapping.Wrap,
            MaxWidth = 380,
        };
        AutomationProperties.SetName(label, spoken + text);
        TextBlock icon = new()
        {
            Text = glyph,
            Foreground = edge,
            FontFamily = new FontFamily("Segoe MDL2 Assets"),
            FontSize = 14,
            Margin = new Thickness(0, 1, 10, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        AutomationProperties.SetName(icon, string.Empty);   // the word in the label says the kind already
        DockPanel body = new();
        DockPanel.SetDock(icon, Dock.Left);
        body.Children.Add(icon);
        body.Children.Add(label);
        Border toast = new()
        {
            Tag = new Shown(list.NewestId, text),
            Background = new SolidColorBrush(StudioTheme.Argb(0xF2, 0x2D, 0x2D, 0x30)),
            BorderBrush = edge,
            BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(12, 8, 14, 8),
            Margin = new Thickness(0, 6, 0, 0),
            Child = body,
            Focusable = false,
            IsHitTestVisible = false,
            Opacity = 0,
        };
        AutomationProperties.SetLiveSetting(toast, AutomationLiveSetting.Polite);
        Children.Add(toast);
        if (Immediate) toast.Opacity = 1;   // a picture is drawn before an animation could run
        else toast.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(120)));
        Arm(toast);
        if (UIElementAutomationPeer.FromElement(toast) is { } peer) peer.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // revive: the same text came again while the notice may already be fading; it comes back at full opacity and lives its whole time again
    private void Arm(Border toast, bool revive = false)
    {
        if (timers.Remove(toast, out DispatcherTimer? old)) old.Stop();
        if (revive)
        {
            toast.BeginAnimation(OpacityProperty, null);
            toast.Opacity = 1;
        }

        DispatcherTimer timer = new(DispatcherPriority.Background, Dispatcher) { Interval = ToastList.Lifetime };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            timers.Remove(toast);
            DoubleAnimation fade = new(0, TimeSpan.FromMilliseconds(350));
            fade.Completed += (_, _) =>
            {
                if (!timers.ContainsKey(toast)) Remove(toast);   // refreshed during the fade: it was armed again and stays
            };
            toast.BeginAnimation(OpacityProperty, fade);
        };
        timers[toast] = timer;
        timer.Start();
    }

    // off the screen only (the list already dropped it to make room)
    private void OffScreen(Border toast)
    {
        if (timers.Remove(toast, out DispatcherTimer? timer)) timer.Stop();
        Children.Remove(toast);
    }

    // it faded: off the screen and out of the list, by its own id (a later notice with the same text stays)
    private void Remove(Border toast)
    {
        if (!Children.Contains(toast)) return;
        OffScreen(toast);
        list.Remove(((Shown)toast.Tag).Id);
    }

    // what a notice on screen carries: its id in the list and its text
    private sealed record Shown(long Id, string Text);
}
