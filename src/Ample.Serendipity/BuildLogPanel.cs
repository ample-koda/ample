using System.Globalization;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The Build Log (plan/native-studio-build-log.md BL1), drawn like the Error List next to it: a toolbar with three filters (errors, warnings, info), a search box,
/// Copy and Clear, and below it the lines of the builds, a header line per build. A double click on a line goes to its block on the board or its line in the source.
/// It reads <see cref="BuildLog"/> on a timer of the window (<see cref="Pull"/>); only new lines are added, and the list follows the newest line while it is at the end.
/// At most <see cref="MaxRows"/> lines are shown (the newest).
/// </summary>
public sealed class BuildLogPanel : DockPanel
{
    /// <summary>The most lines the panel shows.</summary>
    public const int MaxRows = 1500;

    private static readonly Brush Back = Solid(0x25, 0x25, 0x26);
    private static readonly Brush HoverBack = Solid(0x3E, 0x3E, 0x40);
    private static readonly Brush Marked = Solid(0x5A, 0x2A, 0x2E);
    private BuildLogLine? marked;
    private static readonly Brush LineBrush = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush TextBrush = Solid(0xF1, 0xF1, 0xF1);
    private static readonly Brush Muted = Solid(0x9D, 0x9D, 0x9D);
    private static readonly Brush FieldBack = Solid(0x33, 0x33, 0x37);
    private static readonly Brush OnBack = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush ErrorBrush = Solid(0xF4, 0x87, 0x71);
    private static readonly Brush WarningBrush = Solid(0xCC, 0xA7, 0x00);
    private static readonly Brush InfoBrush = Solid(0x75, 0xBE, 0xFF);
    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily CodeFont = new("Cascadia Mono, Consolas");

    private readonly Dictionary<string, bool> shown = new(StringComparer.Ordinal) { ["error"] = true, ["warning"] = true, ["info"] = true };
    private readonly Dictionary<string, Border> filters = new(StringComparer.Ordinal);
    private readonly FindField search;
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroller;
    private readonly List<BuildLogLine> lines = [];
    private BuildLog? log;
    private long last;
    private long version = -1;

    public BuildLogPanel()
    {
        Background = Back;
        System.Windows.Automation.AutomationProperties.SetName(this, "Build Log");
        StackPanel chips = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        chips.Children.Add(Filter("error", "✖ Errors", ErrorBrush));
        chips.Children.Add(Filter("warning", "⚠ Warnings", WarningBrush));
        chips.Children.Add(Filter("info", "ⓘ Info", InfoBrush));
        chips.Children.Add(Action("Copy", "Copy the shown lines", Copy));
        chips.Children.Add(Action("Clear", "Remove every line", Clear));

        search = new FindField
        {
            Background = FieldBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3, 1, 3, 1),
            FontFamily = UiFont,
            FontSize = 12,
            Height = 24,
            Width = 200,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Search Build Log",
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Build Log");
        search.TextChanged += (_, _) => Rebuild();

        DockPanel bar = new() { LastChildFill = true };
        SetDock(search, Dock.Right);
        bar.Children.Add(search);
        bar.Children.Add(chips);
        Border toolbar = new() { Background = Back, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4, 4, 6, 4), Child = bar };
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);

        scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list };
        Children.Add(scroller);
    }

    /// <summary>A line asks to show its block on the board.</summary>
    public event Action<string>? BlockRequested;

    /// <summary>A line asks to go to its line in the source.</summary>
    public event Action<int>? LineRequested;

    /// <summary>The code of an error or warning line was clicked: the anchor of its help (BL4, Q2).</summary>
    public event Action<string>? HelpRequested;

    /// <summary>A line of a block asks to go to where the block is written in the source (H7, its right-click menu).</summary>
    public event Action<string>? BlockSourceRequested;

    /// <summary>
    /// Shows the newest error line of a block (BL4: the red light of a card leads here): the panel scrolls to it and marks it. The marked row stays until another one is revealed.
    /// </summary>
    /// <param name="block">The block.</param>
    /// <returns>Whether a line of that block was found.</returns>
    public bool Reveal(string block)
    {
        Pull();
        Border? found = list.Children.OfType<Border>().LastOrDefault(r => r.Tag is BuildLogLine { Level: "error" } l && l.Block == block)
            ?? list.Children.OfType<Border>().LastOrDefault(r => r.Tag is BuildLogLine l && l.Block == block);
        foreach (Border row in list.Children.OfType<Border>().Where(r => ReferenceEquals(r.Tag, marked))) row.Background = Back;
        marked = found?.Tag as BuildLogLine;
        if (found is null) return false;
        found.Background = Marked;
        found.BringIntoView();
        return true;
    }

    /// <summary>The log the panel shows.</summary>
    public BuildLog? Log
    {
        get => log;
        set
        {
            log = value;
            lines.Clear();
            last = 0;
            version = -1;
            Pull();
        }
    }

    /// <summary>The number of lines the panel shows now (after the filters and the search).</summary>
    public int ShownCount => list.Children.Count;

    /// <summary>Takes the new lines of the log (cheap when nothing changed).</summary>
    public void Pull()
    {
        if (log is null || log.Version == version) return;
        version = log.Version;
        IReadOnlyList<BuildLogLine> fresh = log.LinesAfter(last);
        if (fresh.Count == 0 && lines.Count > 0 && log.Count == 0)
        {
            lines.Clear();   // the log was cleared
            list.Children.Clear();
            return;
        }

        if (fresh.Count == 0) return;
        bool atEnd = scroller.VerticalOffset >= scroller.ScrollableHeight - 2;
        lines.AddRange(fresh);
        last = fresh[^1].Seq;
        if (lines.Count > BuildLog.MaxLines) lines.RemoveRange(0, lines.Count - BuildLog.MaxLines);
        foreach (BuildLogLine line in fresh.Where(Passes)) list.Children.Add(Row(line));
        while (list.Children.Count > MaxRows) list.Children.RemoveAt(0);
        if (atEnd) scroller.ScrollToEnd();
    }

    private bool Passes(BuildLogLine line) =>
        (line.Level == "header" || shown.GetValueOrDefault(line.Level, true))
        && (search.Text.Length == 0 || line.Text.Contains(search.Text, StringComparison.OrdinalIgnoreCase));

    private void Rebuild()
    {
        list.Children.Clear();
        foreach (BuildLogLine line in lines.Where(Passes).TakeLast(MaxRows)) list.Children.Add(Row(line));
        scroller.ScrollToEnd();
    }

    private FrameworkElement Row(BuildLogLine line)
    {
        bool header = line.Level == "header";
        TextBlock text = new() { FontFamily = UiFont, FontSize = 12, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        if (header)
        {
            text.FontWeight = FontWeights.SemiBold;
            text.Inlines.Add(new System.Windows.Documents.Run(line.Text));
        }
        else
        {
            (string glyph, Brush brush) = line.Level switch
            {
                "error" => ("✖", ErrorBrush),
                "warning" => ("⚠", WarningBrush),
                _ => ("ⓘ", InfoBrush),
            };
            text.Inlines.Add(new System.Windows.Documents.Run(glyph + "  ") { Foreground = brush });
            text.Inlines.Add(new System.Windows.Documents.Run(line.At.ToString("0.0", CultureInfo.InvariantCulture).PadLeft(5) + " s  ")
            {
                FontFamily = CodeFont,
                FontSize = 11,
                Foreground = Muted,
            });
            AddText(text, UserFolderText.InText(line.Text), line.Level != "info" || line.Text.Contains("AMP", StringComparison.Ordinal));
        }

        Border row = new()
        {
            Child = text,
            Padding = new Thickness(8, header ? 6 : 1, 8, header ? 3 : 1),
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(0, header && list.Children.Count > 0 ? 1 : 0, 0, 0),
            Background = ReferenceEquals(line, marked) ? Marked : Back,
            Tag = line,
            Cursor = line.Block is not null || line.Line is not null ? Cursors.Hand : null,
            ToolTip = line.Block is not null ? "Double-click: show the block on the board" : line.Line is not null ? "Double-click: go to the line" : null,
        };
        System.Windows.Automation.AutomationProperties.SetName(row, UserFolderText.InText(line.Text));
        row.MouseEnter += (_, _) => row.Background = HoverBack;
        row.MouseLeave += (_, _) => row.Background = ReferenceEquals(line, marked) ? Marked : Back;
        row.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount < 2) return;
            if (line.Block is { } block) BlockRequested?.Invoke(block);
            else if (line.Line is { } at) LineRequested?.Invoke(at);
            e.Handled = true;
        };
        row.ContextMenuOpening += (_, _) => row.ContextMenu = RowMenu(line);
        row.ContextMenu = new ContextMenu();   // filled when it opens (H7): the block, its line in the source, the line of the message, the help of its code
        return row;
    }

    // H7: the ways from a line of the log: the block on the board, the block in the source, the line the message names, the help of its code, the text
    private ContextMenu RowMenu(BuildLogLine line)
    {
        ContextMenu menu = new();
        ThingMenu.Keep(menu, "messages");
        void Add(string header, Action run)
        {
            MenuItem item = new() { Header = header };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }

        if (line.Block is { } block)
        {
            Add("Show " + block + " on the board", () => BlockRequested?.Invoke(block));
            Add("Go to " + block + " in the source", () => BlockSourceRequested?.Invoke(block));
        }

        if (line.Line is { } at) Add("Go to line " + at.ToString(CultureInfo.InvariantCulture), () => LineRequested?.Invoke(at));
        if (HelpAnchors.FindCode(line.Text) is { } found && HelpAnchors.ForCode(found.Code) is { } anchor) Add("Help for " + found.Code, () => HelpRequested?.Invoke(anchor));
        Add("Copy this line", () =>
        {
            try
            {
                Clipboard.SetText(line.Text);
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                // the clipboard is busy: nothing to do
            }
        });
        return menu;
    }

    // the text of a line; the diagnostic code in it is a link to its help
    private void AddText(TextBlock text, string value, bool linkCode)
    {
        if (!linkCode || HelpAnchors.FindCode(value) is not { } found || HelpAnchors.ForCode(found.Code) is not { } anchor)
        {
            text.Inlines.Add(new System.Windows.Documents.Run(value));
            return;
        }

        text.Inlines.Add(new System.Windows.Documents.Run(value[..found.Start]));
        System.Windows.Documents.Hyperlink link = new(new System.Windows.Documents.Run(found.Code))
        {
            Foreground = InfoBrush,
            ToolTip = "Open the help of " + found.Code,
            Cursor = Cursors.Hand,
        };
        System.Windows.Automation.AutomationProperties.SetName(link, "Help for " + found.Code);
        link.Click += (_, _) => HelpRequested?.Invoke(anchor);
        text.Inlines.Add(link);
        text.Inlines.Add(new System.Windows.Documents.Run(value[(found.Start + found.Code.Length)..]));
    }

    private Border Filter(string level, string label, Brush brush)
    {
        Border chip = Chip(label, brush);
        chip.Background = OnBack;
        System.Windows.Automation.AutomationProperties.SetName(chip, label[2..]);
        chip.MouseLeftButtonUp += (_, _) =>
        {
            shown[level] = !shown[level];
            chip.Background = shown[level] ? OnBack : Back;
            Rebuild();
        };
        filters[level] = chip;
        return chip;
    }

    private static Border Action(string label, string tip, Action run)
    {
        Border chip = Chip(label, TextBrush);
        chip.ToolTip = tip;
        chip.Margin = new Thickness(8, 0, 0, 0);
        System.Windows.Automation.AutomationProperties.SetName(chip, label);
        chip.MouseLeftButtonUp += (_, _) => run();
        return chip;
    }

    private static Border Chip(string label, Brush foreground)
    {
        Border chip = new()
        {
            Child = new TextBlock { Text = label, Foreground = foreground, FontFamily = UiFont, FontSize = 12 },
            Padding = new Thickness(7, 2, 7, 2),
            Margin = new Thickness(0, 0, 2, 0),
            CornerRadius = new CornerRadius(2),
            Background = Back,
            Cursor = Cursors.Hand,
        };
        return chip;
    }

    private void Copy()
    {
        StringBuilder text = new();
        foreach (BuildLogLine line in lines.Where(Passes)) text.AppendLine(line.Level == "header" ? line.Text : $"{line.Level,-7} {line.At,6:0.0} s  {line.Text}");
        try
        {
            Clipboard.SetText(text.ToString());
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            // the clipboard is held by another program: nothing is copied this time
        }
    }

    private void Clear()
    {
        log?.Clear();
        lines.Clear();
        list.Children.Clear();
        version = log?.Version ?? -1;
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b)
    {
        SolidColorBrush brush = new(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}
