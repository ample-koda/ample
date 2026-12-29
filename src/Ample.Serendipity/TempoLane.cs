using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The tempo lane above the arrangement and the playlist, with the meter flags: the tempos and meters of the song as chips on its bars (twin: web/app/tempo-lane.js). A chip is dragged to
/// another bar, opened to change its line and deleted; a click in an empty place offers a new one there. Every change is one edit of the text and one Undo; what the song cannot have is
/// refused with the reason, and the chip stays where it was.
/// </summary>
public sealed class TempoLane : DockPanel
{
    /// <summary>The height of the lane.</summary>
    public const double LaneHeight = 24;

    private readonly IBarView view;
    private readonly Border header = new() { BorderThickness = new Thickness(0, 0, 1, 1) };
    private readonly Canvas track = new() { ClipToBounds = true, Background = Brushes.Transparent };
    private readonly List<(TempoChip Chip, Border? Glide)> chips = [];
    private SpecData? spec;
    private readonly TextBlock where = new() { Margin = new Thickness(8, 0, 4, 0), FontSize = 11, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border boxPlace = new() { Width = 48, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center };
    private ProjectInfo? shown;
    private (int Bar, string Value, string Tip)? boxed;   // what the tempo box was made for
    private (bool Meter, int Bar)? focusNext;   // the chip that gets the keyboard when the lane is made again: the entry that was moved or changed

    /// <summary>Initializes a new instance of the <see cref="TempoLane"/> class.</summary>
    /// <param name="view">The view whose bars it lies on.</param>
    public TempoLane(IBarView view)
    {
        ArgumentNullException.ThrowIfNull(view);
        this.view = view;
        Height = LaneHeight;
        LastChildFill = true;
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Tempos and meters of the song");
        AutomationProperties.SetName(track, "Tempos and meters on the bars");
        DockPanel inside = new();
        where.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        Button add = new() { Content = "+", Width = 20, Height = 18, Padding = new Thickness(0), Margin = new Thickness(0, 0, 4, 0), ToolTip = "A new tempo or meter from a bar on" };
        AutomationProperties.SetName(add, "Add a tempo or a meter");
        add.Click += (_, _) => Offer(add, CursorBar?.Invoke() ?? 1);
        SetDock(add, Dock.Right);
        SetDock(boxPlace, Dock.Right);
        inside.Children.Add(add);
        inside.Children.Add(boxPlace);
        inside.Children.Add(where);
        header.Child = inside;
        header.SetResourceReference(Border.BorderBrushProperty, "Line");
        SetDock(header, Dock.Left);
        Children.Add(header);
        Children.Add(track);
        track.MouseLeftButtonUp += OfferAt;
        track.MouseRightButtonUp += OfferAt;
        view.BarsMoved += Place;
    }

    /// <summary>Gets or sets what puts an entry in the place of another in the song (null for the old one: a new entry; null for the new one: it goes). False when it was refused.</summary>
    public Func<TimelineEntry?, TimelineEntry?, bool>? EntryChange { get; set; }

    /// <summary>Gets or sets what changes the tempo in force in a bar (from 1): what the tempo box does. False when it was refused.</summary>
    public Func<int, double, bool>? TempoHereChange { get; set; }

    /// <summary>Gets or sets what changes the tempo the song starts with. False when it was refused.</summary>
    public Func<double, bool>? StartTempoChange { get; set; }

    /// <summary>Gets or sets what changes the meter the song starts in. False when it was refused.</summary>
    public Func<int, int, bool>? StartMeterChange { get; set; }

    /// <summary>Gets or sets the bar (from 1) that the button for a new entry offers.</summary>
    public Func<int>? CursorBar { get; set; }

    /// <summary>Gets or sets how a line is asked for: title, what is asked, the text it starts with and the check. A test answers here.</summary>
    internal Func<string, string, string, Func<string?, string?>, string?>? Asker { get; set; }

    /// <summary>Gets the tempo box, for a test.</summary>
    internal TextBox? TempoBox => boxPlace.Child as TextBox;

    /// <summary>Gets the chips on the lane, in the order of the song, for a test.</summary>
    internal IReadOnlyList<TempoChip> Chips => [.. chips.Select(c => c.Chip)];

    /// <summary>Shows the tempos and meters of a song.</summary>
    /// <param name="project">The composition line, or null.</param>
    /// <param name="language">The language data: the range of a tempo.</param>
    public void Show(ProjectInfo? project, SpecData language)
    {
        spec = language;
        shown = project;
        (bool Meter, int Bar)? wanted = focusNext;
        if (wanted is null && chips.FirstOrDefault(c => c.Chip.IsKeyboardFocused).Chip is { } had) wanted = (had.Item.IsMeter, had.Item.Entry?.Bar ?? 0);
        focusNext = null;
        track.Children.Clear();
        chips.Clear();
        foreach (TempoLaneItem item in TempoLaneItems.Of(project))
        {
            Border? glide = null;
            if (item.Until > item.Place)
            {
                glide = new Border { Height = 3, IsHitTestVisible = false };
                glide.SetResourceReference(Border.BackgroundProperty, "Accent");
                track.Children.Add(glide);
            }

            TempoChip chip = new(item);
            chip.Click += (_, _) => Open(item);
            chip.Dragged += dx => Drag(chip, dx);
            chip.Dropped += dx => DropChip(chip, dx);
            chip.PreviewKeyDown += (_, e) => ChipKey(chip, e);
            if (item.Entry is { } entry) chip.ContextMenu = ChipMenu(item, entry);
            track.Children.Add(chip);
            chips.Add((chip, glide));
            if (wanted == (item.IsMeter, item.Entry?.Bar ?? 0)) chip.Focus();
        }

        Place();
        Follow(CursorBar?.Invoke() ?? 1);
    }

    /// <summary>Puts the tempo box on a bar: the tempo in force there and what a new number changes. A box someone types in keeps its bar and its number.</summary>
    /// <param name="bar">The bar, from 1.</param>
    public void Follow(int bar)
    {
        if (spec is not { } language || boxPlace.IsKeyboardFocusWithin) return;
        (int, string, string) next = (bar, TempoLaneItems.TempoAt(shown, bar), TempoLaneItems.TempoTip(shown, bar));
        if (boxed == next) return;
        boxed = next;
        where.Text = $"Tempo, bar {bar}";
        // a new box per place: it takes the bar it was made for, so an edit goes where it was begun
        AutomationValueBox box = new()
        {
            Text = next.Item2,
            ToolTip = next.Item3,
            FontSize = 11,
            Height = 18,
            Padding = new Thickness(2, 0, 2, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(box, $"Tempo in bar {bar}");
        AutomationProperties.SetAutomationId(box, "tempo-box");
        OptionEntryBox.Attach(box, new OptionEntry(new OptionLimits("number", language.MinTempo, language.MaxTempo), next.Item2), text =>
        {
            if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double tempo)) return;
            if (TempoHereChange?.Invoke(bar, tempo) == true) return;
            boxed = null;   // refused: the next look at this bar makes the box again
            box.Text = next.Item2;
        });
        boxPlace.Child = box;
    }

    // the menu of a chip: what a click and Delete do
    private ContextMenu ChipMenu(TempoLaneItem item, TimelineEntry entry)
    {
        ContextMenu menu = new();
        MenuItem change = new() { Header = "Change..." }, delete = new() { Header = "Delete" };
        change.Click += (_, _) => Open(item);
        delete.Click += (_, _) => Write(entry, null);
        menu.Items.Add(change);
        menu.Items.Add(delete);
        return menu;
    }

    // puts everything on the bars of the view
    private void Place()
    {
        header.Width = Math.Max(0, view.BarsLeft);
        double lastPlace = double.NaN, lastRight = 0;
        foreach ((TempoChip chip, Border? glide) in chips)
        {
            double x = X(chip.Item.Place);
            if (chip.Item.Place == lastPlace) x = Math.Max(x, lastRight + 2);   // a tempo and a meter at one place lie next to each other
            chip.Measure(new Size(double.PositiveInfinity, LaneHeight));
            Canvas.SetLeft(chip, x);
            Canvas.SetTop(chip, 2);
            (lastPlace, lastRight) = (chip.Item.Place, x + chip.DesiredSize.Width);
            if (glide is null) continue;
            Canvas.SetLeft(glide, X(chip.Item.Place));
            Canvas.SetTop(glide, LaneHeight - 4);
            glide.Width = Math.Max(0, X(chip.Item.Until) - X(chip.Item.Place));
        }
    }

    private double X(double bar0) => view.XOfBar(bar0) - view.BarsLeft;

    // the bar an entry lands on when its chip is dragged so far
    private int Landing(TempoChip chip, double dx)
    {
        int from = chip.Item.Entry!.Bar - 1;
        return Math.Max(0, (int)Math.Round(view.BarOfX(view.XOfBar(from) + dx))) + 1;
    }

    private void Drag(TempoChip chip, double dx)
    {
        double beat = chip.Item.Place - (chip.Item.Entry!.Bar - 1);
        Canvas.SetLeft(chip, X(Landing(chip, dx) - 1 + beat));
    }

    private void DropChip(TempoChip chip, double? dx)
    {
        TimelineEntry entry = chip.Item.Entry!;
        if (dx is not { } moved || TempoLaneItems.Moved(entry, Landing(chip, moved)) is not { } next || !Write(entry, next)) Place();
    }

    private void ChipKey(TempoChip chip, KeyEventArgs e)
    {
        if (chip.Item.Entry is not { } entry) return;
        if (e.Key is Key.Delete or Key.Back)
        {
            e.Handled = true;
            Write(entry, null);
        }
        else if (e.Key is Key.Left or Key.Right)
        {
            e.Handled = true;
            if (TempoLaneItems.Moved(entry, entry.Bar + (e.Key == Key.Left ? -1 : 1)) is { } next) Write(entry, next);
        }
    }

    private bool Write(TimelineEntry? old, TimelineEntry? next)
    {
        focusNext = next is null ? null : (next.IsMeter, next.Bar);
        if (EntryChange?.Invoke(old, next) == true) return true;
        focusNext = null;
        return false;
    }

    private void OfferAt(object sender, MouseButtonEventArgs e)
    {
        if (!ReferenceEquals(e.OriginalSource, track)) return;
        e.Handled = true;
        int bar = Math.Max(0, (int)Math.Floor(view.BarOfX(view.BarsLeft + e.GetPosition(track).X) + 1e-9)) + 1;
        Offer(track, bar);
    }

    // the two new entries of a bar
    private void Offer(FrameworkElement at, int bar)
    {
        ContextMenu menu = new() { PlacementTarget = at, Placement = at is Button ? PlacementMode.Bottom : PlacementMode.MousePoint };
        foreach (bool meter in new[] { false, true })
        {
            MenuItem item = new() { Header = meter ? $"Meter from bar {bar}..." : $"Tempo from bar {bar}..." };
            item.Click += (_, _) => New(meter, bar);
            menu.Items.Add(item);
        }

        ThingMenu.Open(menu, "plain");
    }

    /// <summary>Asks for a new tempo or meter from a bar on.</summary>
    /// <param name="meter">True for a meter.</param>
    /// <param name="bar">The bar, from 1.</param>
    internal void New(bool meter, int bar)
    {
        string start = meter ? $"meter 3/4 at {bar}" : $"tempo {TempoLaneItems.TempoAt(shown, bar)} at {bar}";
        if (AskEntry(meter ? "New meter" : "New tempo", start) is { } made) Write(null, made);
    }

    /// <summary>Asks for the new value of a chip.</summary>
    /// <param name="item">What the chip shows.</param>
    internal void Open(TempoLaneItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Entry is { } entry)
        {
            if (AskEntry(entry.IsMeter ? "Change the meter" : "Change the tempo", entry.ToString()) is { } next && next.ToString() != entry.ToString()) Write(entry, next);
            return;
        }

        // the start of the song has no place to give: only its number or its meter is asked, read by the same rule as a later one
        string word = item.IsMeter ? "meter" : "tempo";
        string intro = item.IsMeter ? "The meter the song starts in, for example 3/4 or 7/8." : "The tempo the song starts with, in beats per minute.";
        string? why = null;
        string? answer = Ask($"The {word} at the start", intro, item.Label, text => Read($"{word} {text} at 2", out why) is null ? why : null);
        if (answer is null || answer == item.Label || Read($"{word} {answer} at 2", out _) is not { } read) return;
        if (item.IsMeter) StartMeterChange?.Invoke(read.Numerator, read.Denominator);
        else StartTempoChange?.Invoke(read.Tempo);
    }

    private TimelineEntry? AskEntry(string title, string start)
    {
        const string intro = "Write it as the song does: tempo 90 at 17, tempo 140 at 17 over 4 (four bars to get there), tempo 90 at 17:3 (from the third beat) or meter 7/8 at 9.";
        string? why = null;
        string? answer = Ask(title, intro, start, text => Read(text ?? string.Empty, out why) is null ? why : null);
        return answer is null ? null : Read(answer, out _);
    }

    private TimelineEntry? Read(string text, out string? problem)
    {
        problem = "The song is not read yet.";
        return spec is null ? null : Ample.Language.SongTimeline.Entry(text, spec, out problem);
    }

    private string? Ask(string title, string intro, string start, Func<string?, string?> check) => Asker is { } asker
        ? asker(title, intro, start, check)
        : PromptDialog.Ask(Window.GetWindow(this), title, intro, start, check);
}
