using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>One block type the toolbox offers.</summary>
/// <param name="Type">The block type as it is written in a song (what <see cref="ToolboxPanel.AddRequested"/> gives).</param>
/// <param name="Title">The human name.</param>
/// <param name="Category">The group it is shown in.</param>
/// <param name="Description">One or two sentences, shown as the tooltip.</param>
public sealed record ToolboxItem(string Type, string Title, string Category, string Description);

/// <summary>
/// The block toolbox, drawn like the Visual Studio 2022 dark Toolbox: a search box ("Search Toolbox", matches the type, title and description, case-insensitive),
/// collapsible category headers and one row per block type. A double click or Enter asks to add the block (<see cref="AddRequested"/>). The open or closed state
/// of the categories, the search text and the selection stay when <see cref="Show"/> is called again.
/// </summary>
public sealed class ToolboxPanel : DockPanel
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
    private static readonly Brush GlyphText = Solid(0x1E, 0x1E, 0x1E);
    private static readonly Brush[] GlyphBrushes =
    [
        Solid(0x75, 0xBE, 0xFF), Solid(0xB1, 0x80, 0xD7), Solid(0x4E, 0xC9, 0xB0), Solid(0xDC, 0xDC, 0xAA),
        Solid(0xCE, 0x91, 0x78), Solid(0xF4, 0x87, 0x71), Solid(0x6A, 0x99, 0x55), Solid(0xC5, 0x86, 0xC0),
    ];

    private static readonly FontFamily UiFont = new("Segoe UI");
    private static readonly FontFamily IconFont = new("Segoe MDL2 Assets");
    private const double RowHeight = 22;

    private readonly FindField search;
    private readonly TextBlock placeholder;
    private readonly StackPanel list = new();
    private readonly ScrollViewer scroller;
    private readonly Border host;
    private readonly HashSet<string> collapsed = new(StringComparer.Ordinal);
    private readonly List<Row> rows = [];
    private List<ToolboxItem> all = [];
    private string? selectedKey;

    public ToolboxPanel()
    {
        Background = Back;
        LastChildFill = true;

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
        placeholder = new TextBlock
        {
            Text = "Search Toolbox",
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
        var box = new Grid();
        box.Children.Add(search);
        box.Children.Add(placeholder);
        box.Children.Add(icon);
        var top = new Border { Background = Back, Padding = new Thickness(6, 6, 6, 4), Child = box };
        SetDock(top, Dock.Top);
        Children.Add(top);

        scroller = new ScrollViewer
        {
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            Content = list,
        };
        host = new Border { Background = Back, Focusable = true, FocusVisualStyle = null, Child = scroller };
        Children.Add(host);

        search.TextChanged += (_, _) =>
        {
            placeholder.Visibility = search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            Rebuild();
        };
        search.PreviewKeyDown += OnSearchKey;
        host.PreviewKeyDown += OnListKey;
        host.MouseLeftButtonDown += (_, _) => host.Focus();
        ListMenu.Attach(host, MenuFor);
        Rebuild();
    }

    /// <summary>A block type should be added (double click or Enter); gives the type.</summary>
    public event Action<string>? AddRequested;

    /// <summary>A block type should play the notes of the chosen block as well; gives the type.</summary>
    public event Action<string>? LayerRequested;

    /// <summary>Gets or sets what says of which block a type can be a layer now, or null for none.</summary>
    internal Func<string, string?>? LayerOf { get; set; }

    /// <summary>Shows the block types; the search text, the open categories and the selection stay.</summary>
    public void Show(IEnumerable<ToolboxItem> items)
    {
        all = items.ToList();
        Rebuild();
    }

    private bool Searching => search.Text.Trim().Length > 0;

    private bool IsOpen(string category) => Searching || !collapsed.Contains(category);

    private void Rebuild()
    {
        string query = search.Text.Trim();
        double offset = scroller.VerticalOffset;
        list.Children.Clear();
        rows.Clear();
        foreach (IGrouping<string, ToolboxItem> group in all.GroupBy(i => i.Category ?? ""))
        {
            List<ToolboxItem> matches = group.Where(i => Matches(i, query)).ToList();
            if (matches.Count == 0) continue;
            bool open = IsOpen(group.Key);
            AddRow(new Row(HeaderElement(group.Key, open), group.Key, null));
            if (!open) continue;
            foreach (ToolboxItem item in matches) AddRow(new Row(ItemElement(item), group.Key, item));
        }

        if (rows.Count == 0)
        {
            list.Children.Add(new TextBlock
            {
                Text = query.Length > 0 ? "No items match your search." : "There are no usable controls in this group.",
                Foreground = Muted,
                FontFamily = UiFont,
                FontSize = 12,
                Margin = new Thickness(8, 6, 8, 6),
                TextWrapping = TextWrapping.Wrap,
            });
        }

        foreach (Row r in rows) Paint(r);
        scroller.ScrollToVerticalOffset(offset);
    }

    private static bool Matches(ToolboxItem item, string query)
    {
        if (query.Length == 0) return true;
        return Contains(item.Type, query) || Contains(item.Title, query) || Contains(item.Description, query);
    }

    private static bool Contains(string? text, string query) =>
        text is not null && text.Contains(query, StringComparison.OrdinalIgnoreCase);

    /// <summary>The data format of a dragged block type (the type text), read by the board that it is dropped on.</summary>
    public const string DragFormat = "ample.block-type";

    private void AddRow(Row row)
    {
        Point? pressed = null;
        row.Element.MouseMove += (_, e) =>
        {
            // a press on a block row that moves further than the system drag distance starts a drag of that block type
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { } from || row.Item is null) return;
            Point now = e.GetPosition(row.Element);
            if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            DragDrop.DoDragDrop(row.Element, new DataObject(DragFormat, row.Item.Type), DragDropEffects.Copy);
        };
        row.Element.MouseLeftButtonUp += (_, _) => pressed = null;
        row.Element.MouseLeftButtonDown += (_, e) => pressed = e.GetPosition(row.Element);
        row.Element.MouseEnter += (_, _) => { row.Hovered = true; Paint(row); };
        row.Element.MouseLeave += (_, _) => { row.Hovered = false; Paint(row); };
        row.Element.MouseLeftButtonDown += (_, e) =>
        {
            host.Focus();
            Select(row);
            if (row.Item is null) Toggle(row.Category);
            else if (e.ClickCount == 2) AddRequested?.Invoke(row.Item.Type);
            e.Handled = true;
        };
        rows.Add(row);
        list.Children.Add(row.Element);
    }

    private static Border HeaderElement(string category, bool open)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(16) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var arrow = new TextBlock
        {
            Text = open ? "▾" : "▸",
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = HorizontalAlignment.Center,
        };
        var name = new TextBlock
        {
            Text = category.Length == 0 ? "General" : category,
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            FontWeight = FontWeights.Bold,
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(arrow, 0);
        Grid.SetColumn(name, 1);
        grid.Children.Add(arrow);
        grid.Children.Add(name);
        return new Border { Height = RowHeight, Padding = new Thickness(2, 0, 6, 0), Background = HeaderBack, Child = grid };
    }

    private static Border ItemElement(ToolboxItem item)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        string type = item.Type ?? "";
        var glyph = new Border
        {
            Width = 14,
            Height = 14,
            CornerRadius = new CornerRadius(2),
            Background = GlyphFor(item.Category ?? ""),
            Margin = new Thickness(0, 0, 7, 0),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = type.Length > 0 ? char.ToUpperInvariant(type[0]).ToString() : "?",
                Foreground = GlyphText,
                FontFamily = UiFont,
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        var title = new TextBlock
        {
            Text = string.IsNullOrEmpty(item.Title) ? type : item.Title,
            Foreground = TextBrush,
            FontFamily = UiFont,
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var typeText = new TextBlock
        {
            Text = type,
            Foreground = Muted,
            FontFamily = UiFont,
            FontSize = 12,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(glyph, 0);
        Grid.SetColumn(title, 1);
        Grid.SetColumn(typeText, 2);
        grid.Children.Add(glyph);
        grid.Children.Add(title);
        grid.Children.Add(typeText);
        Border row = new()
        {
            Height = RowHeight,
            Padding = new Thickness(20, 0, 6, 0),
            Background = Back,
            Child = grid,
            ToolTip = Tip(item),
        };
        KodaTargets.SetItem(row, () => KodaItems.Type(type, item.Title ?? string.Empty));   // Koda can be pointed at a block type of the library
        return row;
    }

    private static ToolTip Tip(ToolboxItem item)
    {
        var text = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxWidth = 360, Foreground = TextBrush, FontFamily = UiFont, FontSize = 12 };
        text.Inlines.Add(new Run(string.IsNullOrEmpty(item.Title) ? item.Type : item.Title) { FontWeight = FontWeights.Bold });
        text.Inlines.Add(new Run("  " + item.Type) { Foreground = Muted });
        if (!string.IsNullOrWhiteSpace(item.Description))
        {
            text.Inlines.Add(new LineBreak());
            text.Inlines.Add(new Run(item.Description));
        }

        return new ToolTip
        {
            Content = text,
            Background = HeaderBack,
            Foreground = TextBrush,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(8, 5, 8, 5),
        };
    }

    private static Brush GlyphFor(string category)
    {
        uint hash = 17;
        foreach (char c in category) hash = unchecked((hash * 31) + c);
        return GlyphBrushes[(int)(hash % (uint)GlyphBrushes.Length)];
    }

    private void Paint(Row row)
    {
        bool chosen = row.Key == selectedKey;
        row.Element.Background = chosen ? SelectionBack : row.Hovered ? HoverBack : row.Item is null ? HeaderBack : Back;
    }

    private void Select(Row row)
    {
        selectedKey = row.Key;
        foreach (Row r in rows) Paint(r);
        row.Element.BringIntoView();
    }

    private void SelectAt(int index)
    {
        if (rows.Count == 0) return;
        Select(rows[Math.Clamp(index, 0, rows.Count - 1)]);
    }

    // the menu of the row that was clicked, which becomes the chosen one
    internal IReadOnlyList<ListMenuLine> MenuFor(DependencyObject? clicked)
    {
        if (rows.Find(r => ListMenu.Holds(r.Element, clicked)) is { } under) Select(under);
        List<ListMenuLine> lines = [];
        if (rows.Find(r => r.Key == selectedKey)?.Item is { } item)
        {
            lines.Add(new("Add to the song", () => AddRequested?.Invoke(item.Type)));
            if (LayerOf?.Invoke(item.Type) is { } block) lines.Add(new($"Add as a layer of {block}", () => LayerRequested?.Invoke(item.Type)));
            lines.Add(new(string.Empty, () => { }));
        }

        lines.Add(new("Open all groups", () => Fold(open: true), !Searching));
        lines.Add(new("Close all groups", () => Fold(open: false), !Searching));
        return lines;
    }

    private void Fold(bool open)
    {
        collapsed.Clear();
        if (!open) collapsed.UnionWith(all.Select(i => i.Category ?? string.Empty));
        Rebuild();
    }

    private void Toggle(string category)
    {
        if (Searching) return;
        if (collapsed.Remove(category))
        {
            Rebuild();
            return;
        }

        collapsed.Add(category);
        if (rows.Any(r => r.Key == selectedKey && r.Item is not null && r.Category == category)) selectedKey = "c:" + category;
        Rebuild();
    }

    private void OnListKey(object sender, KeyEventArgs e)
    {
        int at = rows.FindIndex(r => r.Key == selectedKey);
        Row? current = at >= 0 ? rows[at] : null;
        switch (e.Key)
        {
            case Key.Down:
                SelectAt(at < 0 ? 0 : at + 1);
                break;
            case Key.Up:
                SelectAt(at < 0 ? 0 : at - 1);
                break;
            case Key.Home:
                SelectAt(0);
                break;
            case Key.End:
                SelectAt(rows.Count - 1);
                break;
            case Key.Enter:
                if (current is null) return;
                if (current.Item is null) Toggle(current.Category);
                else AddRequested?.Invoke(current.Item.Type);
                break;
            case Key.Left:
                if (current is null) return;
                if (current.Item is null) { if (IsOpen(current.Category)) Toggle(current.Category); }
                else
                {
                    string category = current.Category;
                    SelectAt(rows.FindIndex(r => r.Item is null && r.Category == category));
                }

                break;
            case Key.Right:
                if (current is null || current.Item is not null) return;
                if (!IsOpen(current.Category)) Toggle(current.Category);
                else SelectAt(at + 1);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        Row? first = rows.FirstOrDefault(r => r.Item is not null);
        switch (e.Key)
        {
            case Key.Down:
                host.Focus();
                if (first is not null) Select(first);
                else SelectAt(0);
                break;
            case Key.Enter:
                if (!Searching || first?.Item is null) return;
                Select(first);
                AddRequested?.Invoke(first.Item.Type);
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

    private sealed class Row(Border element, string category, ToolboxItem? item)
    {
        public Border Element { get; } = element;

        public string Category { get; } = category;

        public ToolboxItem? Item { get; } = item;

        public bool Hovered { get; set; }

        public string Key => Item is null ? "c:" + Category : "i:" + Item.Type;
    }
}
