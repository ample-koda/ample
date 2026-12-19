using System.Diagnostics;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// The window of an audio export (Ctrl+R): a window of its own that can be moved aside, with the whole progress, the blocks that render now, and the blocks per part of the
/// song (the song itself, each group of the board, each imported song with its own blocks). It reads the build run on a timer, so a big song never floods the UI thread.
/// </summary>
public sealed class ExportProgressWindow : Window
{
    private const string SongSection = "\u0001song";
    private const int MaxNow = 4;
    private const double BarWidth = 220;   // the bars of the parts and of their blocks share their columns, so they line up
    private const double CountWidth = 110;
    private readonly BuildRun run;
    private readonly IReadOnlyList<BoardGroup> groups;
    private readonly IReadOnlyDictionary<string, string> imports;
    private readonly Action cancel;
    private readonly Stopwatch watch = Stopwatch.StartNew();
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(100) };
    private readonly TextBlock percent = new() { FontSize = 26, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom };
    private readonly TextBlock phase = new() { Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
    private readonly MeterBar total = new() { Height = 10, Margin = new Thickness(0, 10, 0, 0), Ticks = 20 };
    private readonly StackPanel now = new() { Margin = new Thickness(0, 6, 0, 0) };
    private readonly StackPanel sections = new();
    private readonly Button stop = new() { Content = "Cancel", Padding = new Thickness(16, 4, 16, 4), MinWidth = 90, IsCancel = true };
    private readonly Dictionary<string, SectionRow> rows = new(StringComparer.Ordinal);
    private readonly List<NowRow> nowRows = [];
    private double? encoding;
    private string encoder = "audio";

    /// <summary>Makes the window for one export.</summary>
    /// <param name="file">The file of the song.</param>
    /// <param name="run">The build run of the export.</param>
    /// <param name="groups">The groups of the board.</param>
    /// <param name="imports">The import-amplet blocks of the song and the songs they import.</param>
    /// <param name="cancel">What Cancel does.</param>
    public ExportProgressWindow(string file, BuildRun run, IReadOnlyList<BoardGroup> groups, IReadOnlyDictionary<string, string> imports, Action cancel)
    {
        ArgumentNullException.ThrowIfNull(run);
        this.run = run;
        this.groups = groups ?? [];
        this.imports = imports ?? new Dictionary<string, string>();
        this.cancel = cancel ?? (() => { });
        Title = "Export · " + file;
        Width = 600;
        Height = 560;
        MinWidth = 420;
        MinHeight = 300;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResizeWithGrip;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Export progress");
        System.Windows.Automation.AutomationProperties.SetName(stop, "Cancel the export");

        Grid head = new();
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        StackPanel names = new();
        names.Children.Add(new TextBlock { Text = file, FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        phase.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        names.Children.Add(phase);
        head.Children.Add(names);
        percent.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        Grid.SetColumn(percent, 1);
        head.Children.Add(percent);

        StackPanel top = new() { Margin = new Thickness(16, 12, 16, 8) };
        top.Children.Add(head);
        top.Children.Add(total);
        TextBlock nowTitle = Caption("Rendering now");
        nowTitle.Margin = new Thickness(0, 12, 0, 0);
        top.Children.Add(nowTitle);
        top.Children.Add(now);
        TextBlock partsTitle = Caption("Parts");
        partsTitle.Margin = new Thickness(0, 12, 0, 2);
        top.Children.Add(partsTitle);

        Border well = new() { BorderThickness = new Thickness(1), Margin = new Thickness(16, 0, 16, 0), Padding = new Thickness(0, 2, 0, 2) };
        well.SetResourceReference(Border.BorderBrushProperty, "Line");
        well.SetResourceReference(Border.BackgroundProperty, "Back");
        well.Child = new ScrollViewer { Content = sections, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };

        DockPanel foot = new() { Margin = new Thickness(16, 10, 16, 12), LastChildFill = false };
        DockPanel.SetDock(stop, Dock.Right);
        foot.Children.Add(stop);
        stop.Click += (_, _) => Stop();

        DockPanel root = new();
        DockPanel.SetDock(top, Dock.Top);
        DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top);
        root.Children.Add(foot);
        root.Children.Add(well);
        Content = root;

        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            Stop();
            e.Handled = true;
        };
        timer.Tick += (_, _) => Refresh();
        Loaded += (_, _) =>
        {
            Refresh();
            timer.Start();
        };
        Closing += (_, _) =>
        {
            if (!finished) Stop();   // closing the window while the export runs stops it, as Cancel and Esc do
        };
        Closed += (_, _) => timer.Stop();
    }

    /// <summary>The export ended (written, stopped or failed): the window closes without cancelling anything.</summary>
    public void Finish()
    {
        finished = true;
        Close();
    }

    /// <summary>The build is done and the audio is being written: how far the writing is.</summary>
    /// <param name="fraction">0 to 1.</param>
    /// <param name="format">The format that is written ("mp3", "wav").</param>
    public void Encoding(double fraction, string format)
    {
        encoding = Math.Clamp(double.IsFinite(fraction) ? fraction : 0, 0, 1);
        encoder = string.IsNullOrEmpty(format) ? "audio" : format;
        Refresh();
    }

    private bool finished;

    private void Stop()
    {
        if (!stop.IsEnabled) return;
        stop.IsEnabled = false;
        stop.Content = "Stopping…";
        cancel();
    }

    private static TextBlock Caption(string text)
    {
        TextBlock caption = new() { Text = text.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        caption.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return caption;
    }

    private static string Clock(TimeSpan t) => t.TotalHours >= 1
        ? t.ToString(@"h\:mm\:ss", CultureInfo.InvariantCulture)
        : t.ToString(@"m\:ss", CultureInfo.InvariantCulture);

    private void Refresh()
    {
        IReadOnlyList<BuildRun.BlockState> blocks = run.Blocks();
        int done = blocks.Count(b => b.Done);
        int failed = blocks.Count(b => b.Done && b.State == "failed");
        double built = blocks.Count == 0 ? 0 : blocks.Sum(b => b.Done ? 1 : b.Fraction) / blocks.Count;
        string elapsed = Clock(watch.Elapsed);
        if (encoding is { } written)
        {
            percent.Text = Math.Floor(written * 100).ToString(CultureInfo.InvariantCulture) + " %";
            phase.Text = $"Writing {encoder} · {done} blocks built · {elapsed}";
            total.Value = written;
        }
        else
        {
            percent.Text = Math.Floor(built * 100).ToString(CultureInfo.InvariantCulture) + " %";
            phase.Text = blocks.Count == 0
                ? $"Preparing the build · {elapsed}"
                : $"Building · {done} of {blocks.Count} blocks{(failed > 0 ? $" · {failed} failed" : string.Empty)} · {elapsed}";
            total.Value = built;
        }

        phase.SetResourceReference(TextBlock.ForegroundProperty, failed > 0 ? "Error" : "Muted");
        ShowNow(blocks);
        ShowSections(blocks);
    }

    private void ShowNow(IReadOnlyList<BuildRun.BlockState> blocks)
    {
        BuildRun.BlockState[] busy = [.. blocks.Where(b => !b.Done && b.State == "rendering").OrderByDescending(b => b.Fraction).Take(MaxNow)];
        while (nowRows.Count < Math.Max(1, busy.Length))
        {
            NowRow row = new();
            nowRows.Add(row);
            now.Children.Add(row.Root);
        }

        for (int i = 0; i < nowRows.Count; i++)
        {
            NowRow row = nowRows[i];
            if (i < busy.Length)
            {
                row.Root.Visibility = Visibility.Visible;
                row.Name.Text = Shown(busy[i].Block);
                row.Name.Opacity = 1;
                row.Bar.Value = busy[i].Fraction;
                row.Bar.Visibility = Visibility.Visible;
                row.Percent.Text = Math.Floor(busy[i].Fraction * 100).ToString(CultureInfo.InvariantCulture) + " %";
            }
            else if (i == 0)
            {
                row.Root.Visibility = Visibility.Visible;
                row.Name.Text = encoding is null ? "Nothing renders (waiting or from the cache)" : "All blocks built";
                row.Name.Opacity = 0.6;
                row.Bar.Visibility = Visibility.Hidden;
                row.Percent.Text = string.Empty;
            }
            else
            {
                row.Root.Visibility = Visibility.Collapsed;
            }
        }
    }

    // where a block belongs: the imported song it is part of (its name starts with the import block), its group, or the song
    private string SectionOf(string block)
    {
        int slash = block.IndexOf('/', StringComparison.Ordinal);
        string outer = slash < 0 ? block : block[..slash];
        if (imports.ContainsKey(outer)) return "import:" + outer;
        return BlockGroups.Of(groups, outer) is { } group ? "group:" + group.Id : SongSection;
    }

    private string TitleOf(string section)
    {
        if (section == SongSection) return "Song";
        if (section.StartsWith("group:", StringComparison.Ordinal))
        {
            string id = section["group:".Length..];
            return "Group · " + (groups.FirstOrDefault(g => g.Id == id)?.Shown ?? id);
        }

        string name = section["import:".Length..];
        return "Imported · " + System.IO.Path.GetFileName(imports.TryGetValue(name, out string? file) ? file : name) + " (" + name + ")";
    }

    private int OrderOf(string section)
    {
        if (section == SongSection) return 0;
        if (section.StartsWith("group:", StringComparison.Ordinal))
        {
            string id = section["group:".Length..];
            int index = groups.ToList().FindIndex(g => g.Id == id);
            return 1000 + Math.Max(0, index);
        }

        return 2000 + imports.Keys.ToList().IndexOf(section["import:".Length..]);
    }

    private static string Shown(string block) => block.Replace("/", " › ", StringComparison.Ordinal);

    private void ShowSections(IReadOnlyList<BuildRun.BlockState> blocks)
    {
        Dictionary<string, List<BuildRun.BlockState>> by = new(StringComparer.Ordinal);
        foreach (BuildRun.BlockState b in blocks)
        {
            string section = SectionOf(b.Block);
            if (!by.TryGetValue(section, out List<BuildRun.BlockState>? list)) by[section] = list = [];
            list.Add(b);
        }

        // an imported song shows before its first block reports, so the person sees every song that is coming
        foreach (string name in imports.Keys) by.TryAdd("import:" + name, []);
        bool added = false;
        foreach ((string section, List<BuildRun.BlockState> list) in by)
        {
            if (!rows.TryGetValue(section, out SectionRow? row))
            {
                row = new SectionRow(TitleOf(section), OrderOf(section), section == SongSection);
                rows[section] = row;
                added = true;
            }

            row.Show(list);
        }

        if (!added) return;
        sections.Children.Clear();
        foreach (SectionRow row in rows.Values.OrderBy(r => r.Order)) sections.Children.Add(row.Root);
    }

    private sealed class NowRow
    {
        public NowRow()
        {
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(2, GridUnitType.Star) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(3, GridUnitType.Star) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            Root.Margin = new Thickness(0, 3, 0, 0);
            Name.TextTrimming = TextTrimming.CharacterEllipsis;
            Name.VerticalAlignment = VerticalAlignment.Center;
            Bar.Height = 6;
            Bar.Margin = new Thickness(8, 0, 8, 0);
            Bar.VerticalAlignment = VerticalAlignment.Center;
            Percent.HorizontalAlignment = HorizontalAlignment.Right;
            Percent.VerticalAlignment = VerticalAlignment.Center;
            Percent.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetColumn(Bar, 1);
            Grid.SetColumn(Percent, 2);
            Root.Children.Add(Name);
            Root.Children.Add(Bar);
            Root.Children.Add(Percent);
        }

        public Grid Root { get; } = new();

        public TextBlock Name { get; } = new();

        public MeterBar Bar { get; } = new();

        public TextBlock Percent { get; } = new();
    }

    private sealed class SectionRow
    {
        private readonly TextBlock chevron = new() { Width = 14, FontFamily = new FontFamily("Segoe MDL2 Assets"), FontSize = 9, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock count = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        private readonly MeterBar bar = new() { Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        private readonly StackPanel list = new() { Margin = new Thickness(24, 0, 10, 4) };
        private readonly Dictionary<string, BlockRow> blockRows = new(StringComparer.Ordinal);
        private bool open;
        private IReadOnlyList<BuildRun.BlockState> last = [];

        public SectionRow(string text, int order, bool open)
        {
            Order = order;
            this.open = open;
            title.Text = text;
            count.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid header = new() { Background = Brushes.Transparent, Cursor = Cursors.Hand, Margin = new Thickness(8, 4, 10, 4) };
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BarWidth) });
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CountWidth) });
            Grid.SetColumn(title, 1);
            Grid.SetColumn(bar, 2);
            Grid.SetColumn(count, 3);
            header.Children.Add(chevron);
            header.Children.Add(title);
            header.Children.Add(bar);
            header.Children.Add(count);
            header.MouseLeftButtonUp += (_, _) =>
            {
                this.open = !this.open;
                Show(last);
            };
            System.Windows.Automation.AutomationProperties.SetName(header, text);
            Root.Children.Add(header);
            Root.Children.Add(list);
        }

        public StackPanel Root { get; } = new();

        public int Order { get; }

        public void Show(IReadOnlyList<BuildRun.BlockState> blocks)
        {
            last = blocks;
            int done = blocks.Count(b => b.Done);
            int failed = blocks.Count(b => b.Done && b.State == "failed");
            bar.Value = blocks.Count == 0 ? 0 : blocks.Sum(b => b.Done ? 1 : b.Fraction) / blocks.Count;
            count.SetResourceReference(TextBlock.ForegroundProperty, failed > 0 ? "Error" : "Muted");
            count.Text = blocks.Count == 0 ? "waiting" : $"{done} / {blocks.Count}" + (failed > 0 ? $" · {failed} failed" : string.Empty);
            chevron.Text = open ? "" : "";
            list.Visibility = open && blocks.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (!open) return;
            foreach (BuildRun.BlockState b in blocks)
            {
                if (!blockRows.TryGetValue(b.Block, out BlockRow? row))
                {
                    row = new BlockRow(Shown(b.Block));
                    blockRows[b.Block] = row;
                    list.Children.Add(row.Root);
                }

                row.Show(b);
            }
        }
    }

    private sealed class BlockRow
    {
        private readonly TextBlock state = new() { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        private readonly MeterBar bar = new() { Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

        public BlockRow(string name)
        {
            Root.Margin = new Thickness(0, 1, 0, 1);
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BarWidth) });
            Root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(CountWidth) });
            TextBlock text = new() { Text = name, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(bar, 1);
            Grid.SetColumn(state, 2);
            Root.Children.Add(text);
            Root.Children.Add(bar);
            Root.Children.Add(state);
        }

        public Grid Root { get; } = new();

        public void Show(BuildRun.BlockState b)
        {
            bar.Value = b.Done ? 1 : b.Fraction;
            bar.Failed = b.State == "failed";
            bar.Quiet = b.Done && b.State is "cached" or "frozen" or "adopted";
            state.Text = b.State switch
            {
                "queued" => "waiting",
                "rendering" => Math.Floor(b.Fraction * 100).ToString(CultureInfo.InvariantCulture) + " %",
                "cached" or "frozen" => "from cache",
                _ => b.State,
            };
            state.SetResourceReference(TextBlock.ForegroundProperty, b.State switch
            {
                "failed" => "Error",
                "skipped" or "cancelled" or "stale" or "disabled" => "Warning",
                "rendering" => "Text",
                _ => "Muted",
            });
        }
    }
}

/// <summary>A flat progress bar in the theme's colours: a track, a fill in the accent (the error colour when something failed, muted for work from the cache) and ticks.</summary>
public sealed class MeterBar : FrameworkElement
{
    private double value;
    private bool failed;
    private bool quiet;

    /// <summary>Gets or sets how far it is (0 to 1).</summary>
    public double Value
    {
        get => value;
        set
        {
            double v = Math.Clamp(double.IsFinite(value) ? value : 0, 0, 1);
            if (Math.Abs(v - this.value) < 0.0005) return;
            this.value = v;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets whether the fill shows a failure.</summary>
    public bool Failed
    {
        get => failed;
        set
        {
            if (failed == value) return;
            failed = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets whether the fill is muted (work that came from the cache).</summary>
    public bool Quiet
    {
        get => quiet;
        set
        {
            if (quiet == value) return;
            quiet = value;
            InvalidateVisual();
        }
    }

    /// <summary>Gets or sets the number of ticks drawn over the track (0 for none).</summary>
    public int Ticks { get; set; }

    /// <inheritdoc />
    protected override void OnRender(DrawingContext drawingContext)
    {
        ArgumentNullException.ThrowIfNull(drawingContext);
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        Brush track = TryFindResource("Panel") as Brush ?? Brushes.DimGray;
        Brush fill = (TryFindResource(failed ? "Error" : quiet ? "Muted" : "Accent") as Brush) ?? Brushes.DeepPink;
        Rect all = new(0, 0, w, h);
        double r = Math.Min(2, h / 2);
        drawingContext.DrawRoundedRectangle(track, null, all, r, r);
        if (value > 0) drawingContext.DrawRoundedRectangle(fill, null, new Rect(0, 0, Math.Max(h, w * value), h), r, r);
        if (Ticks <= 1) return;
        Brush tick = TryFindResource("Back") as Brush ?? Brushes.Black;
        for (int i = 1; i < Ticks; i++)
        {
            double x = Math.Round(w * i / Ticks);
            drawingContext.DrawRectangle(tick, null, new Rect(x, 0, 1, h));
        }
    }
}
