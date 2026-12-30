using Ample.Audio.Engine;
using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Language;
using Ample.Language.Highlighting;

namespace Ample.Serendipity;

/// <summary>
/// The window Paste special (plan/block-clipboard/PLAN.md, section 6): one page with what goes along, where it goes, what changes or stays behind, and the text that is added. What it
/// shows is the paste itself (<see cref="PasteSpecialModel"/>); Enter pastes, Esc changes nothing.
/// </summary>
public sealed class PasteSpecialWindow : Window
{
    private readonly PasteSpecialModel model;
    private readonly double? playBar;
    private const double Whole = 900, Narrow = 380, LeftColumn = 240, CodeHeight = 420;

    private readonly StackPanel boxes = new(), notes = new(), sounds = new(), place = new(), joined = new();
    private readonly DockPanel right = new();
    private readonly ColumnDefinition codeColumn = new() { Width = new GridLength(1, GridUnitType.Star) };
    private readonly StackPanel changes = new();
    private readonly ScrollViewer code;
    private readonly TextBlock boxesTitle = Heading("What goes along");
    private readonly TextBlock preview = new() { FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 12, TextWrapping = TextWrapping.NoWrap };
    private readonly TextBlock count = new() { VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly ComboBox where = new() { MinWidth = 180 };
    private readonly TextBox bar = new() { Width = 60, Margin = new Thickness(8, 0, 0, 0), Text = "1", VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Button paste = Act("Paste");
    private PasteView shown;
    private bool building;
    private bool sizing;   // the window changes its own size, not the person

    /// <summary>Initializes a new instance of the <see cref="PasteSpecialWindow"/> class.</summary>
    /// <param name="model">The choices.</param>
    /// <param name="song">The name of the song that gets the blocks.</param>
    /// <param name="playBar">The play position in bars, or null.</param>
    internal PasteSpecialWindow(PasteSpecialModel model, string song, double? playBar)
    {
        this.model = model;
        this.playBar = playBar;
        Title = "Paste special";
        Width = Whole;
        MinWidth = Narrow;
        MinHeight = 200;
        SizeToContent = SizeToContent.Height;   // as high as what it says; the person can make it another size
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40);
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;

        StackPanel left = new() { Margin = new Thickness(0, 0, 14, 0) };
        left.Children.Add(Heading("To"));
        left.Children.Add(new TextBlock { Text = song, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        if (model.Onto is { } onto)
        {
            left.Children.Add(Heading("Paste as"));
            RadioButton blocks = Option("New blocks", true), settings = Option($"Only the settings, onto {onto}", false);
            settings.Checked += (_, _) => SetOnly(true);
            blocks.Checked += (_, _) => SetOnly(false);
            left.Children.Add(blocks);
            left.Children.Add(settings);
        }

        left.Children.Add(boxesTitle);
        left.Children.Add(boxes);
        left.Children.Add(sounds);
        where.Items.Add("Same bars");
        if (playBar is not null) where.Items.Add("At the play position");
        where.Items.Add("At bar");
        where.SelectedIndex = 0;
        AutomationProperties.SetName(where, "Where");
        AutomationProperties.SetName(bar, "Bar");
        bar.Visibility = Visibility.Collapsed;
        where.SelectionChanged += (_, _) => Moved();
        bar.TextChanged += (_, _) => Moved();
        StackPanel row = new() { Orientation = Orientation.Horizontal };
        row.Children.Add(where);
        row.Children.Add(bar);
        place.Children.Add(Heading("Where"));
        place.Children.Add(row);
        left.Children.Add(place);

        preview.Foreground = CodeEditor.Ink;
        Border text = new() { BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 6) };
        text.SetResourceReference(Border.BorderBrushProperty, "Line");
        text.Background = CodeEditor.Paper;
        code = Scroll(preview, ScrollBarVisibility.Auto);
        code.Focusable = true;   // the arrows scroll it
        code.MaxHeight = CodeHeight;
        AutomationProperties.SetName(code, "What is added");
        text.Child = code;
        ScrollViewer said = Scroll(notes, ScrollBarVisibility.Disabled);
        said.MaxHeight = 180;
        AutomationProperties.SetName(said, "Changes, and what stays behind");
        changes.Children.Add(Heading("Changes, and what stays behind"));
        changes.Children.Add(said);
        foreach (FrameworkElement top in new FrameworkElement[] { changes, Heading("What is added"), joined })
        {
            DockPanel.SetDock(top, Dock.Top);
            right.Children.Add(top);
        }

        right.Children.Add(text);

        Grid columns = new();
        columns.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(LeftColumn + 14) });
        columns.ColumnDefinitions.Add(codeColumn);
        ScrollViewer choices = Scroll(left, ScrollBarVisibility.Disabled);
        columns.Children.Add(choices);
        Grid.SetColumn(right, 1);
        columns.Children.Add(right);

        Button cancel = Act("Cancel");
        cancel.IsCancel = true;
        paste.IsDefault = true;
        paste.Click += (_, _) => DialogResult = true;
        DockPanel foot = new() { Margin = new Thickness(0, 12, 0, 0) };
        foreach (Button b in new[] { paste, cancel })
        {
            DockPanel.SetDock(b, Dock.Right);
            foot.Children.Add(b);
        }

        AutomationProperties.SetLiveSetting(count, AutomationLiveSetting.Polite);
        foot.Children.Add(count);
        DockPanel root = new() { Margin = new Thickness(16) };
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(foot);
        root.Children.Add(columns);
        Content = root;
        shown = model.Now();
        Rebuild();
        Loaded += (_, _) => paste.Focus();
        SizeChanged += (_, _) =>
        {
            if (sizing || SizeToContent != SizeToContent.Manual || double.IsPositiveInfinity(code.MaxHeight)) return;
            code.MaxHeight = double.PositiveInfinity;   // the person took over the size: the code fills it
            MaxHeight = double.PositiveInfinity;
        };
    }

    /// <summary>Asks what goes along.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="model">The choices.</param>
    /// <param name="song">The name of the song that gets the blocks.</param>
    /// <param name="playBar">The play position in bars, or null.</param>
    /// <returns>The paste that was shown, or null when it was cancelled.</returns>
    internal static BlockPasteResult? Ask(Window? owner, PasteSpecialModel model, string song, double? playBar)
    {
        PasteSpecialWindow window = new(model, song, playBar) { Owner = owner };
        return window.ShowDialog() == true ? window.shown.Result : null;
    }

    private static TextBlock Heading(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4), TextWrapping = TextWrapping.Wrap };

    private static ScrollViewer Scroll(UIElement content, ScrollBarVisibility across) =>
        new() { Content = content, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = across, Focusable = false };

    private static Button Act(string caption)
    {
        Button b = new() { Content = caption, MinWidth = 84, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(b, caption);
        return b;
    }

    private static RadioButton Option(string caption, bool on)
    {
        RadioButton b = new() { Content = new TextBlock { Text = caption, TextWrapping = TextWrapping.Wrap }, IsChecked = on, GroupName = "PasteAs", Margin = new Thickness(0, 2, 0, 2) };
        b.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(b, caption);
        return b;
    }

    private void SetOnly(bool only)
    {
        if (building || model.OnlySettings == only) return;
        model.OnlySettings = only;
        boxesTitle.Text = only ? "Which settings" : "What goes along";
        right.Visibility = only ? Visibility.Collapsed : Visibility.Visible;   // the boxes say each setting already
        if (SizeToContent != SizeToContent.Manual) TakeWidth(only ? Narrow : Whole);
        place.Visibility = only ? Visibility.Collapsed : Visibility.Visible;
        Refresh();
    }

    // a window that takes its height from its content does not follow a new width while it is open: it takes the width first and its height after that
    private void TakeWidth(double width)
    {
        sizing = true;
        try
        {
            SizeToContent = SizeToContent.Manual;
            Width = width;
            SizeToContent = SizeToContent.Height;
        }
        finally
        {
            sizing = false;
        }
    }

    private void Moved()
    {
        string choice = where.SelectedItem as string ?? string.Empty;
        bar.Visibility = choice == "At bar" ? Visibility.Visible : Visibility.Collapsed;
        bool typed = int.TryParse(bar.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int at) && at is >= 1 and <= 100_000;
        model.At = choice switch
        {
            "At the play position" => Math.Max(1, (int)Math.Floor(playBar ?? 1)),
            "At bar" when typed => at,
            _ => null,
        };
        Refresh();
        if (choice != "At bar" || typed) return;
        count.Text = "The bar is a whole number from 1.";
        paste.IsEnabled = false;
    }

    private void Refresh()
    {
        shown = model.Now();
        Rebuild();
    }

    private void Rebuild()
    {
        building = true;
        try
        {
            string? focused = (Keyboard.FocusedElement as CheckBox)?.Tag as string;
            boxes.Children.Clear();
            foreach (PasteRow row in model.Rows()) boxes.Children.Add(Box(row.Id, row.Title, row.Detail, row.On, on => model.Set(row.Id, on)));
            if (boxes.Children.Count == 0) boxes.Children.Add(Quiet(model.OnlySettings ? "No other settings" : "Only the chosen blocks"));
            sounds.Children.Clear();
            if (!model.OnlySettings && shown.Result.Plan.SoundChoices is { Count: > 0 } choices)
            {
                sounds.Children.Add(Heading("New sound of this version"));
                foreach (string block in choices) sounds.Children.Add(Box("sound:" + block, block, "off keeps the old sound", model.TakesNewSound(block), on => model.SetNewSound(block, on)));
            }

            notes.Children.Clear();
            foreach (BlockPasteNote note in shown.Result.Plan.Notes)
            {
                notes.Children.Add(new TextBlock { Text = note.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
            }
            if (shown.Result.Plan.Error is { } error)
            {
                TextBlock wrong = new() { Text = error, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) };
                wrong.SetResourceReference(TextBlock.ForegroundProperty, "Error");
                notes.Children.Add(wrong);
            }

            changes.Visibility = notes.Children.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            joined.Children.Clear();
            foreach (string line in shown.Joined) joined.Children.Add(new TextBlock { Text = line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 4) });
            Preview();
            count.Text = model.OnlySettings && shown.Result.Plan.Error is { } refused ? refused : shown.Count;
            paste.IsEnabled = shown.Result.Plan.Ok;
            if (focused is not null) boxes.Children.OfType<CheckBox>().Concat(sounds.Children.OfType<CheckBox>()).FirstOrDefault(b => (string)b.Tag == focused)?.Focus();
        }
        finally
        {
            building = false;
        }
    }

    private CheckBox Box(string id, string title, string detail, bool on, Action<bool> set)
    {
        StackPanel text = new();
        text.Children.Add(new TextBlock { Text = title, TextWrapping = TextWrapping.Wrap });
        if (detail.Length > 0) text.Children.Add(Quiet(detail));
        CheckBox box = new() { Content = text, IsChecked = on, Tag = id, Margin = new Thickness(0, 3, 0, 3), HorizontalContentAlignment = HorizontalAlignment.Stretch };
        box.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(box, title);
        AutomationProperties.SetHelpText(box, detail);
        void Changed(bool now)
        {
            if (building) return;
            set(now);
            Refresh();
        }

        box.Checked += (_, _) => Changed(true);
        box.Unchecked += (_, _) => Changed(false);
        return box;
    }

    private static TextBlock Quiet(string text)
    {
        TextBlock quiet = new() { Text = text, TextWrapping = TextWrapping.Wrap };
        quiet.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return quiet;
    }

    // in the colours of the editor; the new names stand out
    private void Preview()
    {
        preview.Inlines.Clear();
        List<string> made = [.. shown.Result.Plan.Names.Where(n => n.From != n.To).Select(n => Regex.Escape(n.To)).OrderByDescending(n => n.Length)];
        Regex? names = made.Count == 0 ? null : new Regex($@"(?<![\w-])(?:{string.Join('|', made)})(?![\w-])", RegexOptions.None, TimeSpan.FromSeconds(1));
        const int Most = 2000;   // lines: a long clip is not laid out as a whole
        List<HighlightPiece> pieces = [];
        HighlightState state = default;
        IReadOnlyList<string> lines = [.. shown.Preview.Take(Most).Select(l => l.Length > 400 ? l[..400] + "…" : l)];
        for (int n = 0; n < lines.Count; n++)
        {
            if (n > 0) preview.Inlines.Add(new LineBreak());
            string line = lines[n];
            state = AmpleHighlighter.TokenizeLine(line, state, pieces);
            int from = 0;
            foreach (HighlightPiece piece in pieces.OrderBy(p => p.Start))
            {
                if (piece.Start < from || piece.Start >= line.Length) continue;
                Write(line[from..piece.Start], null, names);
                from = Math.Min(line.Length, piece.Start + piece.Length);
                Write(line[piece.Start..from], piece.Kind, names);
            }

            Write(line[from..], null, names);
        }

        if (shown.Preview.Count > Most)
        {
            preview.Inlines.Add(new LineBreak());
            Write(string.Create(CultureInfo.InvariantCulture, $"… {shown.Preview.Count - Most} more lines"), null, null);
        }
    }

    private void Write(string text, HighlightKind? kind, Regex? names)
    {
        int from = 0;
        void Part(string part, bool isNew)
        {
            if (part.Length == 0) return;
            Run run = new(part);
            if (kind is { } k)
            {
                HighlightLook look = HighlightTable.Look(k);
                run.Foreground = HighlightBrushes.Of(k);
                run.FontWeight = FontWeight.FromOpenTypeWeight(look.Weight);
                if (look.Italic) run.FontStyle = FontStyles.Italic;
            }

            if (isNew) run.FontWeight = FontWeights.Bold;
            preview.Inlines.Add(run);
        }

        foreach (Match m in names?.Matches(text) ?? Enumerable.Empty<Match>())
        {
            Part(text[from..m.Index], false);
            Part(m.Value, true);
            from = m.Index + m.Length;
        }

        Part(text[from..], false);
    }
}
