using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The diagnostics of the song, drawn like the Visual Studio 2022 dark Error List: a toolbar with three filter toggles (errors, warnings, messages; all three
/// are on at the start), a search box, and a list with the columns severity, Code, Description and Line. A double click or Enter on a row asks to go to its
/// place in the source (<see cref="GoToRequested"/>). The filters, the search text and the selection stay when <see cref="Show"/> is called again.
/// The list is a plain grid of rows (no ListView), so no part of it uses the light default chrome.
/// </summary>
public sealed class ErrorListPanel : DockPanel
{
    private static readonly Brush Back = Solid(0x25, 0x25, 0x26);
    private static readonly Brush HeaderBack = Solid(0x2D, 0x2D, 0x30);
    private static readonly Brush HoverBack = Solid(0x3E, 0x3E, 0x40);
    private static readonly Brush SelectionBack = Solid(0x09, 0x47, 0x71);
    private static readonly Brush LineBrush = Solid(0x3F, 0x3F, 0x46);
    private static readonly Brush TextBrush = Solid(0xF1, 0xF1, 0xF1);
    private static readonly Brush Muted = Solid(0x9D, 0x9D, 0x9D);
    private static readonly Brush Accent = Solid(0x00, 0x7A, 0xCC);
    private static readonly Brush FieldBack = Solid(0x33, 0x33, 0x37);
    private static readonly Brush ErrorBrush = Solid(0xF4, 0x87, 0x71);
    private static readonly Brush WarningBrush = Solid(0xCC, 0xA7, 0x00);
    private static readonly Brush InfoBrush = Solid(0x75, 0xBE, 0xFF);
    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily IconFont = new("Segoe MDL2 Assets");

    private const double RowHeight = 22;
    private const double GlyphWidth = 26;
    private const double CodeWidth = 90;
    private const double LineWidth = 56;

    private const string ErrorGlyph = "✖";
    private const string WarningGlyph = "⚠";
    private const string InfoGlyph = "ⓘ";

    private readonly Chip errors;
    private readonly Chip warnings;
    private readonly Chip messages;
    private readonly FindField search;
    private readonly TextBlock placeholder;
    private readonly Border header;
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroller;
    private readonly Border host;
    private readonly List<Row> rows = [];
    private IReadOnlyList<Diagnostic> all = [];
    private (string Code, int Line, int Col, string Message)? selectedKey;

    public ErrorListPanel()
    {
        Background = Back;
        LastChildFill = true;

        errors = new Chip(ErrorGlyph, ErrorBrush, true, Refresh);
        warnings = new Chip(WarningGlyph, WarningBrush, true, Refresh);
        messages = new Chip(InfoGlyph, InfoBrush, true, Refresh);

        search = new FindField
        {
            Background = FieldBack,
            Foreground = TextBrush,
            CaretBrush = TextBrush,
            SelectionBrush = Accent,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(3, 1, 22, 1),
            FontFamily = UiFont,
            FontSize = 12,
            Height = 24,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        System.Windows.Automation.AutomationProperties.SetName(search, "Search Error List");
        placeholder = new TextBlock
        {
            Text = "Search Error List",
            Foreground = Muted,
            FontFamily = UiFont,
            FontSize = 12,
            Margin = new Thickness(7, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        var icon = new TextBlock
        {
            Text = "",
            FontFamily = IconFont,
            FontSize = 12,
            Foreground = Muted,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 7, 0),
            IsHitTestVisible = false,
        };
        var box = new Grid { Width = 220, Margin = new Thickness(8, 0, 0, 0) };
        box.Children.Add(search);
        box.Children.Add(placeholder);
        box.Children.Add(icon);

        var chips = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        chips.Children.Add(errors.Element);
        chips.Children.Add(Divider());
        chips.Children.Add(warnings.Element);
        chips.Children.Add(Divider());
        chips.Children.Add(messages.Element);

        var bar = new DockPanel { LastChildFill = true };
        SetDock(box, Dock.Right);
        bar.Children.Add(box);
        bar.Children.Add(chips);
        var toolbar = new Border
        {
            Background = Back,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(4, 4, 6, 4),
            Child = bar,
        };
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);

        header = new Border
        {
            Background = HeaderBack,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Height = 24,
            Child = HeaderGrid(),
        };
        var headerBand = new Border { Background = HeaderBack, Child = header };
        SetDock(headerBand, Dock.Top);
        Children.Add(headerBand);

        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = list,
        };
        host = new Border { Background = Back, Focusable = true, FocusVisualStyle = null, Child = scroller };
        Children.Add(host);

        // Keep the header columns over the row columns when the vertical scroll bar comes and goes.
        scroller.ScrollChanged += (_, _) =>
            header.Margin = new Thickness(0, 0, Math.Max(0, scroller.ActualWidth - scroller.ViewportWidth), 0);
        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh();
        };
        search.PreviewKeyDown += OnSearchKey;
        host.PreviewKeyDown += OnListKey;
        host.MouseLeftButtonDown += (_, _) => host.Focus();
        ListMenu.Attach(host, MenuFor, "messages");
        Refresh();
    }

    /// <summary>A diagnostic was opened (double click or Enter): line and column, 1-based.</summary>
    public event Action<int, int>? GoToRequested;

    /// <summary>Raised to open the help of the problem that is selected.</summary>
    public event Action? HelpRequested;

    /// <summary>Raised after <see cref="GoToRequested"/> with the problem itself, to show what is wrong next to its line.</summary>
    public event Action<Diagnostic>? DetailsRequested;

    /// <summary>Gets the problem that is selected in the list, or null (Q1: the palette offers the help for it).</summary>
    public Diagnostic? SelectedDiagnostic => SelectedIndex() is int at && at >= 0 && at < rows.Count ? rows[at].Diagnostic : null;

    /// <summary>Shows the diagnostics; the filters, the search text and the selection (when the same diagnostic is still there) stay.</summary>
    public void Show(IReadOnlyList<Diagnostic> diagnostics)
    {
        diagnostics ??= Array.Empty<Diagnostic>();
        if (SameRows(all, diagnostics))
        {
            // the same problems as shown (a check after an edit elsewhere): the rows stay, they take the new problems for Go to and the fixes
            Dictionary<Diagnostic, Diagnostic> next = new(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < all.Count; i++) next[all[i]] = diagnostics[i];
            foreach (Row row in rows) row.Diagnostic = next[row.Diagnostic];
            all = diagnostics;
            return;
        }

        all = diagnostics;
        Refresh();
    }

    /// <summary>Gets how often the rows were made (a test counts them).</summary>
    internal int Refreshes { get; private set; }

    // what a row shows of a problem: the same for every problem means the same rows
    private static bool SameRows(IReadOnlyList<Diagnostic> shown, IReadOnlyList<Diagnostic> next)
    {
        if (shown.Count != next.Count) return false;
        for (int i = 0; i < shown.Count; i++)
        {
            Diagnostic a = shown[i], b = next[i];
            if (a.Code != b.Code || a.Severity != b.Severity || a.Line != b.Line || a.Col != b.Col || a.EndCol != b.EndCol || a.Message != b.Message || a.Hint != b.Hint)
            {
                return false;
            }
        }

        return true;
    }

    private void Refresh()
    {
        Refreshes++;
        int errorCount = all.Count(d => d.Severity == Severity.Error);
        int warningCount = all.Count(d => d.Severity == Severity.Warning);
        int messageCount = all.Count - errorCount - warningCount;
        errors.SetText(Plural(errorCount, "Error", "Errors"));
        warnings.SetText(Plural(warningCount, "Warning", "Warnings"));
        messages.SetText(Plural(messageCount, "Message", "Messages"));

        string query = search.Text.Trim();
        double offset = scroller.VerticalOffset;
        list.Children.Clear();
        rows.Clear();
        foreach (Diagnostic d in all)
        {
            if (!Shown(d.Severity) || !Matches(d, query)) continue;
            var row = new Row(RowElement(d), d);
            row.Element.MouseEnter += (_, _) => { row.Hovered = true; Paint(row); };
            row.Element.MouseLeave += (_, _) => { row.Hovered = false; Paint(row); };
            row.Element.MouseLeftButtonDown += (_, e) =>
            {
                host.Focus();
                Select(row);
                if (e.ClickCount == 2) GoTo(row.Diagnostic);
                e.Handled = true;
            };
            rows.Add(row);
            list.Children.Add(row.Element);
        }

        foreach (Row r in rows) Paint(r);
        scroller.ScrollToVerticalOffset(offset);
    }

    private bool Shown(Severity severity) => severity switch
    {
        Severity.Error => errors.On,
        Severity.Warning => warnings.On,
        _ => messages.On,
    };

    private static bool Matches(Diagnostic d, string query)
    {
        if (query.Length == 0) return true;
        return Contains(d.Code, query)
            || Contains(d.Message, query)
            || d.Line.ToString(CultureInfo.InvariantCulture).Contains(query, StringComparison.Ordinal);
    }

    private static bool Contains(string? text, string query) =>
        text is not null && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    private static string Plural(int n, string one, string many) =>
        n.ToString(CultureInfo.InvariantCulture) + " " + (n == 1 ? one : many);

    private static (string Glyph, Brush Brush) Look(Severity severity) => severity switch
    {
        Severity.Error => (ErrorGlyph, ErrorBrush),
        Severity.Warning => (WarningGlyph, WarningBrush),
        _ => (InfoGlyph, InfoBrush),
    };

    private static Grid Columns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(GlyphWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CodeWidth) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LineWidth) });
        return grid;
    }

    private static Grid HeaderGrid()
    {
        Grid grid = Columns();
        string[] titles = ["", "Code", "Description", "Line"];
        for (int i = 0; i < titles.Length; i++)
        {
            var cell = new Border
            {
                BorderBrush = LineBrush,
                BorderThickness = new Thickness(0, 0, i < titles.Length - 1 ? 1 : 0, 0),
                Padding = new Thickness(6, 0, 6, 0),
                Child = new TextBlock
                {
                    Text = titles[i],
                    Foreground = TextBrush,
                    FontFamily = UiFont,
                    FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                },
            };
            Grid.SetColumn(cell, i);
            grid.Children.Add(cell);
        }

        return grid;
    }

    private static Border RowElement(Diagnostic d)
    {
        Grid grid = Columns();
        (string glyph, Brush brush) = Look(d.Severity);
        AddCell(grid, 0, new TextBlock
        {
            Text = glyph,
            Foreground = brush,
            FontFamily = UiFont,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        });
        AddCell(grid, 1, Cell(d.Code ?? "", TextBrush));
        AddCell(grid, 2, Cell(UserFolderText.InText(d.Message), TextBrush));
        AddCell(grid, 3, Cell(d.Line > 0 ? d.Line.ToString(CultureInfo.InvariantCulture) : "", TextBrush));
        Border row = new()
        {
            Height = RowHeight,
            Background = Back,
            Child = grid,
            ToolTip = Tip(d),
        };
        // Koda can be pointed at a message: its code, what it says and where it is
        KodaTargets.SetItem(row, () => KodaItems.Part(
            "the Error List",
            d.Code ?? "a message",
            hint: (d.Message ?? string.Empty) + (string.IsNullOrEmpty(d.Hint) ? string.Empty : " " + d.Hint),
            context: d.Line > 0 ? "line " + d.Line.ToString(CultureInfo.InvariantCulture) : string.Empty,
            id: d.Line.ToString(CultureInfo.InvariantCulture) + ":" + d.Col.ToString(CultureInfo.InvariantCulture)));
        return row;
    }

    private static TextBlock Cell(string text, Brush foreground) => new()
    {
        Text = text,
        Foreground = foreground,
        FontFamily = UiFont,
        FontSize = 12,
        Margin = new Thickness(6, 0, 6, 0),
        VerticalAlignment = VerticalAlignment.Center,
        TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private static void AddCell(Grid grid, int column, UIElement element)
    {
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private static ToolTip Tip(Diagnostic d)
    {
        string text = (d.Code ?? "") + ": " + (d.Message ?? "");
        if (!string.IsNullOrWhiteSpace(d.Hint)) text += "\n" + d.Hint;
        if (d.Line > 0) text += "\nLine " + d.Line.ToString(CultureInfo.InvariantCulture) + ", column " + Math.Max(1, d.Col).ToString(CultureInfo.InvariantCulture);
        return new ToolTip
        {
            Content = new TextBlock { Text = UserFolderText.InText(text), TextWrapping = TextWrapping.Wrap, MaxWidth = 480, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12 },
            Background = HeaderBack,
            Foreground = TextBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
        };
    }

    private static Border Divider() => new()
    {
        Width = 1,
        Height = 16,
        Background = LineBrush,
        Margin = new Thickness(3, 0, 3, 0),
        VerticalAlignment = VerticalAlignment.Center,
    };

    // the menu of the row that was clicked, which becomes the chosen one
    internal IReadOnlyList<ListMenuLine> MenuFor(DependencyObject? clicked)
    {
        if (rows.Find(r => ListMenu.Holds(r.Element, clicked)) is { } under) Select(under);
        else if (clicked is not null) selectedKey = null;
        foreach (Row r in rows) Paint(r);
        List<ListMenuLine> lines = [];
        if (SelectedDiagnostic is { } d)
        {
            lines.Add(new("Go to line", () => GoTo(d), d.Line > 0));
            lines.Add(new($"Help for {d.Code}", () => HelpRequested?.Invoke(), HelpAnchors.ForCode(d.Code) is not null));
            lines.Add(new("Copy", () => ListMenu.Copy(TextOf(d))));
        }

        lines.Add(new("Copy all", () => ListMenu.Copy(string.Join(Environment.NewLine, rows.Select(r => TextOf(r.Diagnostic)))), rows.Count > 0));
        return lines;
    }

    private static string TextOf(Diagnostic d) => string.Create(CultureInfo.InvariantCulture, $"{d.Code} line {d.Line}: {d.Message}");

    private void GoTo(Diagnostic d)
    {
        if (d.Line <= 0) return;
        GoToRequested?.Invoke(d.Line, Math.Max(1, d.Col));
        DetailsRequested?.Invoke(d);   // and what is wrong, in a box at the line (as a double click in the problem list of the web does)
    }

    private static (string Code, int Line, int Col, string Message) KeyOf(Diagnostic d) => (d.Code, d.Line, d.Col, d.Message);

    private void Paint(Row row)
    {
        bool chosen = selectedKey is not null && KeyOf(row.Diagnostic) == selectedKey.Value;
        row.Element.Background = chosen ? SelectionBack : row.Hovered ? HoverBack : Back;
    }

    /// <summary>Gets the accessible name of the search field (a test).</summary>
    internal string SearchNameForTests => System.Windows.Automation.AutomationProperties.GetName(search);

    /// <summary>Selects the first row (a test).</summary>
    internal void SelectFirstForTests() => Select(rows[0]);

    private void Select(Row row)
    {
        selectedKey = KeyOf(row.Diagnostic);
        foreach (Row r in rows) Paint(r);
        row.Element.BringIntoView();
    }

    private void SelectAt(int index)
    {
        if (rows.Count == 0) return;
        Select(rows[Math.Clamp(index, 0, rows.Count - 1)]);
    }

    private int SelectedIndex()
    {
        if (selectedKey is null) return -1;
        (string Code, int Line, int Col, string Message) key = selectedKey.Value;
        return rows.FindIndex(r => KeyOf(r.Diagnostic) == key);
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        int at = SelectedIndex();
        int page = Math.Max(1, (int)(scroller.ViewportHeight / RowHeight) - 1);
        switch (e.Key)
        {
            case Key.Down:
                SelectAt(at < 0 ? 0 : at + 1);
                break;
            case Key.Up:
                SelectAt(at < 0 ? 0 : at - 1);
                break;
            case Key.PageDown:
                SelectAt(at < 0 ? 0 : at + page);
                break;
            case Key.PageUp:
                SelectAt(at < 0 ? 0 : at - page);
                break;
            case Key.Home:
                SelectAt(0);
                break;
            case Key.End:
                SelectAt(rows.Count - 1);
                break;
            case Key.Enter:
                if (at < 0) return;
                GoTo(rows[at].Diagnostic);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down:
                host.Focus();
                SelectAt(Math.Max(0, SelectedIndex()));
                break;
            case Key.Escape:
                if (search.Text.Length == 0) return;
                search.Clear();
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static Brush Solid(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(StudioTheme.Rgb(r, g, b));
        brush.Freeze();
        return brush;
    }

    private sealed class Row(Border element, Diagnostic diagnostic)
    {
        public Border Element { get; } = element;

        public Diagnostic Diagnostic { get; set; } = diagnostic;

        public bool Hovered { get; set; }
    }

    /// <summary>A filter toggle of the toolbar ("✖ 2 Errors"), drawn as a flat Visual Studio toolbar button: a blue frame and a lighter back when it is on.</summary>
    private sealed class Chip
    {
        private readonly TextBlock label;
        private readonly Action changed;
        private bool hovered;

        public Chip(string glyph, Brush glyphBrush, bool on, Action changed)
        {
            On = on;
            this.changed = changed;
            label = new TextBlock { Foreground = TextBrush, FontFamily = UiFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock
            {
                Text = glyph,
                Foreground = glyphBrush,
                FontFamily = UiFont,
                FontSize = 12,
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
            });
            content.Children.Add(label);
            Element = new Border
            {
                Height = 22,
                Padding = new Thickness(6, 0, 7, 0),
                BorderThickness = new Thickness(1),
                Child = content,
                Cursor = Cursors.Hand,
            };
            Element.MouseEnter += (_, _) => { hovered = true; Paint(); };
            Element.MouseLeave += (_, _) => { hovered = false; Paint(); };
            Element.MouseLeftButtonDown += (_, e) =>
            {
                On = !On;
                Paint();
                this.changed();
                e.Handled = true;
            };
            Paint();
        }

        public Border Element { get; }

        public bool On { get; private set; }

        public void SetText(string text)
        {
            label.Text = text;
        }

        private void Paint()
        {
            Element.Background = On || hovered ? HoverBack : Back;
            Element.BorderBrush = On ? Accent : hovered ? LineBrush : Back;
        }
    }
}
