using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The song log tab (O2): the events of the last build of the active song (assert, warn, log, debug, trace), drawn like the Build Log next to it. A chip per level
/// turns it on or off and shows its count; a double click on an event of the song goes to its line. It shows only what the engine reported for the last build, so
/// nothing is computed here and a big log is cut at <see cref="MaxRows"/> rows.
/// </summary>
public sealed class SongLogPanel : DockPanel
{
    /// <summary>The most rows drawn.</summary>
    public const int MaxRows = 1000;

    private static readonly Brush Back = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x25, 0x25, 0x26)));
    private static readonly Brush LineBrush = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)));
    private static readonly Brush TextBrush = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0xF1, 0xF1, 0xF1)));
    private static readonly Brush Muted = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x9D, 0x9D, 0x9D)));
    private static readonly Brush OnBack = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x3F, 0x3F, 0x46)));
    private static readonly Brush HoverBack = StaticFrozen.Of(new SolidColorBrush(StudioTheme.Rgb(0x3E, 0x3E, 0x40)));
    private static readonly FontFamily UiFont = new("Segoe UI");

    private readonly HashSet<string> shown = new(["error", "warning", "info", "debug", "trace"], StringComparer.Ordinal);
    private readonly Dictionary<string, TextBlock> chips = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComboBox> choices = new(StringComparer.Ordinal);
    private readonly StackPanel list = new();
    private IReadOnlyList<LogEvent> events = [];
    private bool built;
    private bool showingSession;

    /// <summary>Makes the panel.</summary>
    public SongLogPanel()
    {
        Background = Back;
        System.Windows.Automation.AutomationProperties.SetName(this, "Song Log");
        WrapPanel bar = new() { Orientation = Orientation.Horizontal };   // the chips, the switches and the CLI button wrap in a narrow panel
        foreach (string level in SongLogModel.Levels)
        {
            TextBlock chip = new() { FontFamily = UiFont, FontSize = 12, Padding = new Thickness(8, 2, 8, 2), Foreground = TextBrush, Margin = new Thickness(0, 0, 4, 0), Cursor = Cursors.Hand };
            Border frame = new() { Child = chip, Background = OnBack, BorderBrush = LineBrush, BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 2, 0), Tag = level };
            System.Windows.Automation.AutomationProperties.SetName(frame, level);
            string name = level;
            frame.MouseLeftButtonUp += (_, _) =>
            {
                if (!shown.Remove(name)) shown.Add(name);
                frame.Background = shown.Contains(name) ? OnBack : Back;
                Redraw();
            };
            chips[level] = chip;
            bar.Children.Add(frame);
        }

        // the session switches (Z10, as the web's song log): for this session only, never written to the song; and what ample check would print
        bar.Children.Add(Separator());
        bar.Children.Add(Choice("Assertions", SongLogSession.Assertions, SongLogSession.AssertionChoices,
            "Check the assert statements of the song in this session"));
        bar.Children.Add(Choice("Log level", SongLogSession.Level, SongLogSession.LevelChoices,
            "Which log, debug and trace events of the song are kept in this session"));
        Button cli = new() { Content = "CLI output", ToolTip = "What ample check would print", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0) };
        cli.Click += (_, _) => CliRequested?.Invoke();
        bar.Children.Add(cli);
        Border toolbar = new() { Background = Back, BorderBrush = LineBrush, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(4), Child = bar };
        SetDock(toolbar, Dock.Top);
        Children.Add(toolbar);
        Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Content = list });
        Redraw();
    }

    /// <summary>A session switch was chosen: the option and its value ("" is as the song).</summary>
    public event Action<string, string>? SessionChosen;

    /// <summary>The CLI output was asked for.</summary>
    public event Action? CliRequested;

    /// <summary>An event of the song asks to go to its line.</summary>
    public event Action<int>? LineRequested;

    /// <summary>The rows drawn now.</summary>
    public int RowCount => list.Children.OfType<Border>().Count();

    /// <summary>Shows the events of a build.</summary>
    /// <param name="newEvents">The events the engine reported for the last build.</param>
    public void Show(IReadOnlyList<LogEvent> newEvents)
    {
        events = newEvents ?? [];
        built = true;
        Redraw();
    }

    /// <summary>Shows the session values in the switches (without raising <see cref="SessionChosen"/>).</summary>
    /// <param name="values">The values of the session.</param>
    public void ShowSession(IReadOnlyDictionary<string, string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        showingSession = true;
        try
        {
            foreach ((string key, ComboBox box) in choices) box.SelectedValue = values.GetValueOrDefault(key, string.Empty);
        }
        finally
        {
            showingSession = false;
        }
    }

    private UIElement Choice(string label, string key, IReadOnlyList<(string Value, string Label)> options, string tip)
    {
        ComboBox box = new()
        {
            // items with their label as content: UI Automation and a screen reader name each choice by it
            ItemsSource = options.Select(o => new ComboBoxItem { Content = o.Label, Tag = o.Value }).ToList(),
            SelectedValuePath = "Tag",
            SelectedValue = string.Empty,
            MinWidth = 96,
            ToolTip = tip + " (for this session only: never written to the song)",
        };
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        box.SelectionChanged += (_, _) =>
        {
            if (!showingSession && box.SelectedValue is string value) SessionChosen?.Invoke(key, value);
        };
        choices[key] = box;
        StackPanel pair = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(6, 0, 0, 0) };
        pair.Children.Add(new TextBlock { Text = label, Foreground = Muted, FontFamily = UiFont, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 4, 0) });
        pair.Children.Add(box);
        return pair;
    }

    private static Border Separator() => new() { Width = 1, Background = LineBrush, Margin = new Thickness(6, 2, 2, 2) };

    private void Redraw()
    {
        IReadOnlyDictionary<string, int> counts = SongLogModel.Counts(events);
        foreach ((string level, TextBlock chip) in chips) chip.Text = $"{level} {counts[level]}";
        list.Children.Clear();
        IReadOnlyList<SongLogRow> rows = SongLogModel.Rows(events, shown);
        if (rows.Count == 0)
        {
            list.Children.Add(new TextBlock
            {
                Text = SongLogModel.EmptyText(events, built),
                Foreground = Muted,
                FontFamily = UiFont,
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(10)
            });
            return;
        }

        foreach (SongLogRow row in rows.Take(MaxRows)) list.Children.Add(Row(row));
    }

    private static string TextOf(SongLogRow row) => string.Join(' ', new[] { row.Level, row.Where, row.Text }.Where(t => t.Length > 0));

    private Border Row(SongLogRow row)
    {
        Brush level = new SolidColorBrush(row.Level switch
        {
            "error" => StudioTheme.Rgb(0xF4, 0x87, 0x71),
            "warning" => StudioTheme.Rgb(0xCC, 0xA7, 0x00),
            _ => StudioTheme.Rgb(0x75, 0xBE, 0xFF),
        });
        TextBlock text = new() { FontFamily = UiFont, FontSize = 12, Foreground = TextBrush, TextWrapping = TextWrapping.Wrap };
        text.Inlines.Add(new System.Windows.Documents.Run((row.Budget ? "left out" : row.Level) + "  ") { Foreground = level });
        if (row.Where.Length > 0) text.Inlines.Add(new System.Windows.Documents.Run(row.Where + "  ") { Foreground = Muted });
        text.Inlines.Add(new System.Windows.Documents.Run(UserFolderText.InText(row.Text)));
        if (row.Count > 1) text.Inlines.Add(new System.Windows.Documents.Run($"  ×{row.Count}") { Foreground = Muted });
        if (row.More is { } more) text.Inlines.Add(new System.Windows.Documents.Run("\n" + more) { Foreground = Muted, FontSize = 11 });
        Border border = new()
        {
            Child = text,
            Padding = new Thickness(8, 2, 8, 2),
            Background = Back,
            BorderBrush = LineBrush,
            BorderThickness = new Thickness(0, 0, 0, 1),
            Cursor = row.Line > 0 ? Cursors.Hand : null,
            ToolTip = row.Line > 0 ? "Double-click: go to this line" : null,
        };
        System.Windows.Automation.AutomationProperties.SetName(border, UserFolderText.InText($"{row.Level} {row.Where} {row.Text}"));
        ListMenu.Attach(border, _ =>
        [
            new("Go to line", () => LineRequested?.Invoke(row.Line), row.Line > 0),
            new("Copy", () => ListMenu.Copy(TextOf(row))),
            new("Copy all", () => ListMenu.Copy(string.Join(Environment.NewLine, SongLogModel.Rows(events, shown).Select(TextOf)))),
        ]);
        border.MouseEnter += (_, _) => border.Background = HoverBack;
        border.MouseLeave += (_, _) => border.Background = Back;
        border.MouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount < 2 || row.Line <= 0) return;
            LineRequested?.Invoke(row.Line);
            e.Handled = true;
        };
        return border;
    }
}
