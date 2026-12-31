using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// What the migration dialog shows (<see cref="SoundChanges"/>): one line per block whose sound changes, with the rule and the reason, the bars of the A/B
/// comparison and the difference of the two renders. Pure, so it is tested without a window.
/// </summary>
public static class MigrationSoundInfo
{
    /// <summary>The most bars the A/B comparison renders.</summary>
    public const int MaxBars = 32;

    /// <summary>The bars the A/B comparison renders when the person chose none.</summary>
    public const int DefaultBars = 8;

    /// <summary>The line above the table.</summary>
    /// <param name="rows">The blocks whose sound changes.</param>
    /// <param name="to">The version the song is migrated to.</param>
    /// <returns>The heading.</returns>
    public static string Heading(IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows, int to)
    {
        ArgumentNullException.ThrowIfNull(rows);
        string version = to.ToString(CultureInfo.InvariantCulture);
        if (rows.Count == 0) return $"No sound changes: the song sounds the same in ample {version}.";
        int certain = rows.Count(r => r.Hit.Certain);
        int blocks = rows.Select(r => r.Hit.Block).Distinct(StringComparer.Ordinal).Count();
        string count = blocks == 1 ? "1 block" : $"{blocks.ToString(CultureInfo.InvariantCulture)} blocks";
        return certain == rows.Count
            ? $"{count} will sound different in ample {version}."
            : $"{count} will or may sound different in ample {version}.";
    }

    /// <summary>The cells of one row: the block with its line, will or may, and what changes with why.</summary>
    /// <param name="row">The block and its rule.</param>
    /// <returns>The three cells.</returns>
    public static (string Block, string Verdict, string Text) Cells((SoundChange Change, SoundChangeHit Hit) row) =>
        ($"{row.Hit.Block} (line {row.Hit.Line.ToString(CultureInfo.InvariantCulture)})",
         row.Hit.Certain ? "will change" : "may change",
         $"{row.Change.What} {row.Hit.Detail} Why: {row.Change.Why}");

    /// <summary>
    /// The text change a sound choice makes in a block, for both choices, one line each (the lines of the text: <c>12 - old</c>, <c>12 + new</c>): what the card shows under
    /// the change. Empty when the row is no sound choice or the change is not known.
    /// </summary>
    /// <param name="edits">The text changes of the migration (<see cref="AmpleMigration.ChoiceDiffs"/>), or null.</param>
    /// <param name="row">The block and its rule.</param>
    /// <returns>The lines, or none.</returns>
    public static IReadOnlyList<string> EditLines(IReadOnlyList<ChoiceDiff>? edits, (SoundChange Change, SoundChangeHit Hit) row)
    {
        if (edits?.FirstOrDefault(e => e.Block == row.Hit.Block && e.Step.Key == row.Change.Key) is not { } edit) return [];
        return
        [
            "Keep old sound:", .. edit.Lines(false).Select(l => "  " + l),
            "New sound:", .. edit.Lines(true).Select(l => "  " + l),
        ];
    }

    /// <summary>The block whose take shows the difference of a choice: the block itself, and for a clip (its take is notes) the first block that did not follow its level.</summary>
    /// <param name="song">The song before the migration.</param>
    /// <param name="block">The block of the choice.</param>
    /// <returns>The name of the block to compare.</returns>
    public static string HeardAt(AmpleDocument song, string block)
    {
        ArgumentNullException.ThrowIfNull(song);
        if (song.Blocks.FirstOrDefault(b => b.Name == block) is not { } chosen) return block;
        SongFacts facts = SongFacts.Of(song);
        return ClipLevels.Skipped(chosen, facts).Concat(ClipLevels.Deaf(chosen, facts)).FirstOrDefault()?.Reader.Name ?? block;
    }

    /// <summary>Reads the bars of the A/B comparison from the two boxes.</summary>
    /// <param name="fromText">The first bar.</param>
    /// <param name="toText">The last bar.</param>
    /// <returns>The bars, or the reason they cannot be used.</returns>
    public static (int From, int To, string? Error) Bars(string fromText, string toText)
    {
        if (!int.TryParse(fromText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int from) || from < 1) return (0, 0, "The first bar is a whole number from 1.");
        if (!int.TryParse(toText?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int to) || to < from) return (0, 0, "The last bar is a whole number, not before the first.");
        return to - from + 1 > MaxBars ? (0, 0, $"At most {MaxBars.ToString(CultureInfo.InvariantCulture)} bars.") : (from, to, null);
    }

    /// <summary>The song with its master cut to the bars of the comparison (<c>slice_from</c>, <c>slice_to</c>), or null when the master block cannot take them.</summary>
    /// <param name="text">The song.</param>
    /// <param name="master">The master block.</param>
    /// <param name="from">The first bar.</param>
    /// <param name="to">The last bar.</param>
    /// <returns>The text, or null.</returns>
    public static string? Sliced(string text, Ample.Language.BlockNode master, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(master);
        string newline = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        List<string> lines = [.. text.Split('\n').Select(l => l.TrimEnd('\r'))];
        int header = master.Line;   // the model counts lines from 0
        if (header < 0 || header >= lines.Count || !lines[header].TrimEnd().EndsWith('{')) return null;   // the slice lines go right under a header line that ends with {
        HashSet<int> old = [.. master.Parameters.Where(p => p.Name is "slice_from" or "slice_to").Select(p => p.Line)];
        if (old.Any(i => i <= header || i >= lines.Count || lines[i].Contains('{', StringComparison.Ordinal))) return null;
        string indent = "  ";
        List<string> result = [];
        for (int i = 0; i < lines.Count; i++)
        {
            if (old.Contains(i)) continue;
            result.Add(lines[i]);
            if (i != header) continue;
            result.Add($"{indent}slice_from {from.ToString(CultureInfo.InvariantCulture)}");
            result.Add($"{indent}slice_to {to.ToString(CultureInfo.InvariantCulture)}");
        }

        return string.Join(newline, result);
    }

    /// <summary>The line under the heading when blocks can choose: what a block does when New sound is not chosen.</summary>
    /// <param name="rows">The blocks whose sound changes.</param>
    /// <param name="choose">Whether the dialog offers the choice (the new sound can be written).</param>
    /// <returns>The line, or null when there is no choice.</returns>
    public static string? ChoiceLine(IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows, bool choose)
    {
        ArgumentNullException.ThrowIfNull(rows);
        if (!rows.Any(r => r.Change.Kind == SoundChangeKind.Choice)) return null;
        return choose
            ? "Each block keeps its old sound unless New sound is chosen for it."
            : "Every block keeps the old sound.";
    }

    /// <summary>The blocks that can take the new sound (rows of a <see cref="SoundChangeKind.Choice"/> rule).</summary>
    /// <param name="rows">The blocks whose sound changes.</param>
    /// <returns>The block names.</returns>
    public static IReadOnlySet<string> Choosable(IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows) =>
        new HashSet<string>(rows.Where(r => r.Change.Kind == SoundChangeKind.Choice).Select(r => r.Hit.Block), StringComparer.Ordinal);

    /// <summary>A peak of the difference at or below this is no difference (rounding of float sums).</summary>
    public const double Floor = -120.0;

    /// <summary>Whether a peak of the difference counts as a difference.</summary>
    /// <param name="peakDb">The peak in dBFS.</param>
    /// <returns>True above <see cref="Floor"/>.</returns>
    public static bool Differs(double peakDb) => peakDb > Floor;

    /// <summary>
    /// Whether Migrate asks first (owner, 2026-12-19): a block takes the new sound and the full analysis did not cover it. Keeping every old sound needs no
    /// analysis.
    /// </summary>
    /// <param name="ticked">The blocks that take the new sound.</param>
    /// <param name="analysed">The blocks the full analysis rendered with the new sound, or null when it did not run.</param>
    /// <returns>True when Migrate asks first.</returns>
    public static bool Warns(IReadOnlySet<string> ticked, IReadOnlySet<string>? analysed)
    {
        ArgumentNullException.ThrowIfNull(ticked);
        return ticked.Count > 0 && (analysed is null || !ticked.IsSubsetOf(analysed));
    }

    /// <summary>The bars of a drag on the strip: from the bar where it started to the bar under the pointer, both included, at most <see cref="MaxBars"/>.</summary>
    /// <param name="anchor">The bar where the drag started (from 1).</param>
    /// <param name="bar">The bar under the pointer.</param>
    /// <param name="bars">The bars of the song.</param>
    /// <returns>The first and the last bar.</returns>
    public static (int From, int To) Drag(int anchor, int bar, int bars)
    {
        int last = Math.Max(1, bars);
        anchor = Math.Clamp(anchor, 1, last);
        bar = Math.Clamp(bar, Math.Max(1, anchor - MaxBars + 1), Math.Min(last, anchor + MaxBars - 1));
        return (Math.Min(anchor, bar), Math.Max(anchor, bar));
    }

    /// <summary>Where two renders differ, as runs of bars ("Different in bars 9-24, 41."), or that they do not.</summary>
    /// <param name="peakPerBar">The peak of the difference per bar (<see cref="FloatMigrationReport.PeakPerBar"/>).</param>
    /// <param name="firstBar">The bar of the first value.</param>
    /// <returns>The line.</returns>
    public static string Where(IReadOnlyList<double> peakPerBar, int firstBar)
    {
        ArgumentNullException.ThrowIfNull(peakPerBar);
        List<string> runs = [];
        for (int i = 0; i < peakPerBar.Count; i++)
        {
            if (!Differs(peakPerBar[i])) continue;
            int start = i;
            while (i + 1 < peakPerBar.Count && Differs(peakPerBar[i + 1])) i++;
            int a = firstBar + start, b = firstBar + i;
            runs.Add(a == b ? a.ToString(CultureInfo.InvariantCulture) : $"{a.ToString(CultureInfo.InvariantCulture)}-{b.ToString(CultureInfo.InvariantCulture)}");
        }

        string span = $"{firstBar.ToString(CultureInfo.InvariantCulture)}-{(firstBar + peakPerBar.Count - 1).ToString(CultureInfo.InvariantCulture)}";
        if (runs.Count == 0) return $"No difference in bars {span}.";
        bool oneBar = runs.Count == 1 && !runs[0].Contains('-', StringComparison.Ordinal);
        return $"Different in bar{(oneBar ? string.Empty : "s")} {string.Join(", ", runs)}.";
    }

    /// <summary>
    /// The name of the whole-song row: the bars of the song, and its tail when the renders run past its last bar (a reverb or a release). The renders are
    /// measured to their end, so the number of measured bars is no measure of the song.
    /// </summary>
    /// <param name="songBars">The bars of the song.</param>
    /// <param name="measuredBars">The bars the renders were measured over.</param>
    /// <returns>The name.</returns>
    public static string WholeSong(int songBars, int measuredBars)
    {
        int bars = Math.Max(1, songBars);
        string tail = measuredBars > bars ? " and its tail" : string.Empty;
        return $"Whole song (bars 1-{bars.ToString(CultureInfo.InvariantCulture)}{tail})";
    }

    /// <summary>The text of the A/B difference line.</summary>
    /// <param name="difference">The difference, or null when no render was compared.</param>
    /// <returns>Peak and RMS in dBFS, or "No comparison".</returns>
    public static string DifferenceText(FloatMigrationReport.Difference? difference) =>
        difference is null
            ? "No comparison"
            : $"Difference: peak {Db(difference.PeakDb)} dBFS, RMS {Db(difference.RmsDb)} dBFS";

    /// <summary>The line a row shows first: the change in a few words.</summary>
    /// <param name="row">The block and its rule.</param>
    /// <returns>The rule's short line, or what it changes.</returns>
    public static string Summary((SoundChange Change, SoundChangeHit Hit) row) =>
        string.IsNullOrWhiteSpace(row.Change.Headline) ? row.Change.What : row.Change.Headline;

    /// <summary>The details of a row, shown on request: what changes in this block and why.</summary>
    /// <param name="row">The block and its rule.</param>
    /// <returns>The text.</returns>
    public static string Details((SoundChange Change, SoundChangeHit Hit) row) => $"{row.Hit.Detail}\n\n{row.Change.What}\n\nWhy: {row.Change.Why}";

    /// <summary>A peak of the difference at or below this is a few 16-bit steps (one step is -90.3 dBFS): rounding, not a change of the sound.</summary>
    public const double RoundingDb = -84.0;

    /// <summary>A peak of the difference above this may be heard in a quiet passage.</summary>
    public const double AudibleDb = -60.0;

    /// <summary>How large a difference is, by its peak.</summary>
    /// <param name="peakDb">The peak in dBFS.</param>
    /// <returns>None at or below <see cref="Floor"/>, Rounding up to <see cref="RoundingDb"/>, Quiet up to <see cref="AudibleDb"/>, else Audible.</returns>
    public static DifferenceLevel Level(double peakDb) =>
        !Differs(peakDb) ? DifferenceLevel.None
        : peakDb <= RoundingDb ? DifferenceLevel.Rounding
        : peakDb <= AudibleDb ? DifferenceLevel.Quiet
        : DifferenceLevel.Audible;

    /// <summary>The word of a level in the table.</summary>
    /// <param name="level">The level.</param>
    /// <returns>The word.</returns>
    public static string LevelText(DifferenceLevel level) => level switch
    {
        DifferenceLevel.None => "Same",
        DifferenceLevel.Rounding => "Rounding only",
        DifferenceLevel.Quiet => "Quiet",
        _ => "May be audible",
    };

    /// <summary>The bars a click on the strip picks: the run of differing bars under the pointer, at most <see cref="MaxBars"/> of it, around the bar clicked.</summary>
    /// <param name="peakPerBar">The peak of the difference per bar, null where nothing was compared (bar 1 first).</param>
    /// <param name="bar">The bar clicked (from 1).</param>
    /// <returns>The first and last bar, or null when the bar does not differ.</returns>
    public static (int From, int To)? RunAt(IReadOnlyList<double?> peakPerBar, int bar)
    {
        ArgumentNullException.ThrowIfNull(peakPerBar);
        bool Hot(int b) => b >= 1 && b <= peakPerBar.Count && peakPerBar[b - 1] is { } p && Differs(p);
        if (!Hot(bar)) return null;
        int from = bar, to = bar;
        while (Hot(from - 1)) from--;
        while (Hot(to + 1)) to++;
        if (to - from + 1 <= MaxBars) return (from, to);
        int start = Math.Clamp(bar - (MaxBars / 2), from, to - MaxBars + 1);
        return (start, start + MaxBars - 1);
    }

    /// <summary>What a full analysis compares, so the table says which migration it shows.</summary>
    /// <param name="ticked">The blocks set to the new sound.</param>
    /// <returns>The line.</returns>
    public static string Comparison(IReadOnlySet<string> ticked)
    {
        ArgumentNullException.ThrowIfNull(ticked);
        return ticked.Count == 0
            ? "Compared: every listed block with the new sound (no block is set to New sound)."
            : $"Compared: your choices, new sound for {string.Join(", ", ticked.Order(StringComparer.Ordinal))}; the others keep the old sound.";
    }

    private static string Db(double value) => double.IsNegativeInfinity(value) ? "-inf" : value.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>
/// The dialog of a migration to ample 4 or later: which blocks will or may sound different and why (<see cref="SoundChanges"/>), one raised card per block with
/// the change in one line and the details on request. A block whose rule is a <see cref="SoundChangeKind.Choice"/> keeps its old sound unless New sound is
/// chosen for it (owner, 2026-12-19). The A/B plays the old song, then the song with the new sound for the chosen blocks (every listed block when none is
/// chosen), over the first 8 bars or a range of at most 32 that a drag or a click on the strip sets. Full analysis renders the whole song both ways, lights up
/// the bars that differ by how much and lists the difference per block. Migrate with a block on the new sound that the analysis did not cover asks first.
/// Migrate closes it with true and <see cref="NewSound"/> holds the blocks on the new sound; Cancel closes it with false. Colours, wells and buttons come from
/// the theme.
/// </summary>
public sealed class MigrationSoundWindow : Window
{
    private readonly IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows;
    private readonly MigrationSoundActions? actions;
    private readonly IReadOnlyList<ChoiceDiff>? edits;
    private readonly HashSet<string> ticked = new(StringComparer.Ordinal);
    private readonly TextBox fromBox = new() { Text = "1", Width = 52, Margin = new Thickness(6, 0, 6, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly TextBox toBox = new() { Width = 52, Margin = new Thickness(6, 0, 14, 0), VerticalContentAlignment = VerticalAlignment.Center };
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
    private readonly StackPanel analysisPanel = new() { Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
    private readonly Button play = new() { Content = "Play old, then new", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
    private readonly Button analyse = new() { Content = "Full analysis", Padding = new Thickness(12, 4, 12, 4) };
    private readonly MigrationStrip strip = new();
    private readonly AudioPlayer player = new();
    private IReadOnlySet<string>? analysed;
    private CancellationTokenSource? running;

    /// <summary>Initializes a new instance of the <see cref="MigrationSoundWindow"/> class.</summary>
    /// <param name="rows">The blocks whose sound changes.</param>
    /// <param name="to">The version the song is migrated to.</param>
    /// <param name="actions">Renders and analyses the old song against the song with the new sound for some blocks; null when the new sound cannot be written
    /// yet, so there is nothing to choose and nothing to compare.</param>
    /// <param name="edits">The text change of every sound choice in every block, for both choices (<see cref="AmpleMigration.ChoiceDiffs"/>), or null.</param>
    public MigrationSoundWindow(IReadOnlyList<(SoundChange Change, SoundChangeHit Hit)> rows, int to, MigrationSoundActions? actions, IReadOnlyList<ChoiceDiff>? edits = null)
    {
        this.rows = rows ?? throw new ArgumentNullException(nameof(rows));
        this.edits = edits;
        this.actions = actions;
        Title = $"Migrate to ample {to.ToString(CultureInfo.InvariantCulture)}";
        Width = 780;
        MinHeight = 240;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 900;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        DockPanel root = new() { Margin = new Thickness(18), LastChildFill = true };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button migrate = new() { Content = "Migrate", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsDefault = true, Margin = new Thickness(0, 0, 8, 0) };
        Button cancel = new() { Content = "Cancel", MinWidth = 90, Padding = new Thickness(12, 4, 12, 4), IsCancel = true };
        AutomationProperties.SetName(migrate, "Migrate");
        AutomationProperties.SetName(cancel, "Cancel");
        migrate.Click += async (_, _) => await MigrateAsync();
        buttons.Children.Add(migrate);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(buttons);
        StackPanel top = new();
        top.Children.Add(Words(MigrationSoundInfo.Heading(rows, to), "Text", 15, FontWeights.SemiBold));
        bool choose = actions is not null && rows.Any(r => r.Change.Kind == SoundChangeKind.Choice);
        if (MigrationSoundInfo.ChoiceLine(rows, choose) is { } line)
        {
            TextBlock choice = Words(line, "Muted");
            choice.Margin = new Thickness(0, 4, 0, 0);
            top.Children.Add(choice);
        }

        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        if (actions is not null && rows.Count > 0)
        {
            Border compare = Compare(actions);
            compare.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(compare, Dock.Bottom);
            root.Children.Add(compare);
        }

        if (rows.Count > 0)
        {
            StackPanel cards = new() { Margin = new Thickness(0, 14, 6, 0) };
            foreach ((SoundChange, SoundChangeHit) row in rows) cards.Children.Add(Card(row, choose));
            root.Children.Add(new ScrollViewer { Content = cards, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 380 });
        }

        Content = root;
        Closed += (_, _) =>
        {
            running?.Cancel();
            player.Dispose();
        };
    }

    /// <summary>Gets the blocks set to the new sound.</summary>
    public IReadOnlySet<string> NewSound => ticked;

    // the blocks rendered with the new sound: the chosen ones, or every listed one when none is chosen
    private IReadOnlySet<string> Trial => ticked.Count > 0 ? new HashSet<string>(ticked, StringComparer.Ordinal) : MigrationSoundInfo.Choosable(rows);

    private enum AnalysisChoice
    {
        Cancel,
        Run,
        MigrateAnyway,
    }

    // one raised card per block: the name, will or may, the choice; the change in one line, the line number, the details on request
    private Border Card((SoundChange Change, SoundChangeHit Hit) row, bool choose)
    {
        string name = row.Hit.Block;
        StackPanel head = new() { VerticalAlignment = VerticalAlignment.Center };
        Border chip = new()
        {
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 2, 9, 3),
            Margin = new Thickness(0, 0, 10, 0),
            VerticalAlignment = VerticalAlignment.Center,
            BorderThickness = new Thickness(1),
            Child = Words(row.Hit.Certain ? "will change" : "may change", row.Hit.Certain ? "Text" : "Muted", 11),
        };
        chip.SetResourceReference(Border.BorderBrushProperty, row.Hit.Certain ? "Accent" : "Line");
        chip.SetResourceReference(Border.BackgroundProperty, "Field");
        head.Children.Add(chip);
        if (choose && row.Change.Kind == SoundChangeKind.Choice) head.Children.Add(Choice(name));
        StackPanel body = new();
        body.Children.Add(Words(MigrationSoundInfo.Summary(row), "Text", 13));
        if (MigrationSoundInfo.EditLines(edits, row) is { Count: > 0 } edit)
        {
            // the exact change of the text, both ways, in the font of the editor
            TextBlock written = Words(string.Join('\n', edit), "Muted", 11);
            written.FontFamily = new FontFamily("Consolas");
            written.Margin = new Thickness(0, 6, 0, 0);
            AutomationProperties.SetName(written, $"Text change of {name}");
            body.Children.Add(written);
        }

        TextBlock details = Words(MigrationSoundInfo.Details(row), "Muted");
        details.Margin = new Thickness(0, 8, 0, 2);
        details.Visibility = Visibility.Collapsed;
        ToggleButton more = new() { Content = "Details", Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(10, 0, 0, 0), FontSize = 11 };
        AutomationProperties.SetName(more, $"Details of {name}");
        more.Checked += (_, _) => details.Visibility = Visibility.Visible;
        more.Unchecked += (_, _) => details.Visibility = Visibility.Collapsed;
        StackPanel where = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        TextBlock lineText = Words($"line {row.Hit.Line.ToString(CultureInfo.InvariantCulture)}", "Muted", 11);
        lineText.VerticalAlignment = VerticalAlignment.Center;
        where.Children.Add(lineText);
        where.Children.Add(more);
        body.Children.Add(where);
        body.Children.Add(details);
        Color accent = Skin.ThemeAccent(this);
        Border card = Skin.Card("tone", name, head, body, row.Hit.Certain ? accent : Skin.Shift(accent, 40), asWritten: true);
        AutomationProperties.SetName(card, name);
        return card;
    }

    // keep or new, two segments in a recessed well (the look of the play-mode switch)
    private Border Choice(string name)
    {
        StackPanel segments = new() { Orientation = Orientation.Horizontal };
        RoundClip.SetRadius(segments, 3);
        foreach ((string caption, bool isNew) in new[] { ("Keep old sound", false), ("New sound", true) })
        {
            RadioButton segment = new() { GroupName = "choice-" + name, IsChecked = !isNew, Height = 28, Content = new TextBlock { Text = caption, VerticalAlignment = VerticalAlignment.Center } };
            segment.SetResourceReference(StyleProperty, "BarSegment");
            AutomationProperties.SetName(segment, $"{caption} for {name}");
            segment.Checked += (_, _) =>
            {
                if (isNew) ticked.Add(name);
                else ticked.Remove(name);
                ShowStale();
            };
            segments.Children.Add(segment);
        }

        Border well = new() { Child = segments, Margin = new Thickness(0, 0, 4, 0) };
        well.SetResourceReference(StyleProperty, "BarSwitch");
        AutomationProperties.SetName(well, $"Sound of {name}");
        return well;
    }

    private Border Compare(MigrationSoundActions with)
    {
        StackPanel panel = new();
        strip.Bars = Math.Max(1, with.SongBars);
        int last = Math.Min(MigrationSoundInfo.DefaultBars, strip.Bars);
        toBox.Text = last.ToString(CultureInfo.InvariantCulture);
        strip.SetRange(1, last);
        strip.RangeChanged += (from, to) =>
        {
            fromBox.Text = from.ToString(CultureInfo.InvariantCulture);
            toBox.Text = to.ToString(CultureInfo.InvariantCulture);
        };
        fromBox.LostFocus += (_, _) => FollowBoxes();
        toBox.LostFocus += (_, _) => FollowBoxes();
        AutomationProperties.SetName(strip, "Bars of the song");
        panel.Children.Add(strip);
        DockPanel bars = new() { Margin = new Thickness(0, 10, 0, 0), LastChildFill = false };
        bars.Children.Add(Label("Bars"));
        bars.Children.Add(fromBox);
        bars.Children.Add(Label("to"));
        bars.Children.Add(toBox);
        bars.Children.Add(play);
        DockPanel.SetDock(analyse, Dock.Right);
        bars.Children.Add(analyse);
        AutomationProperties.SetName(fromBox, "First bar");
        AutomationProperties.SetName(toBox, "Last bar");
        AutomationProperties.SetName(play, "Play old, then new");
        AutomationProperties.SetName(analyse, "Full analysis");
        analyse.ToolTip = "Render the whole song old and new and show where they differ";
        play.Click += async (_, _) => await CompareAsync(with);
        analyse.Click += async (_, _) => await AnalyseAsync(with);
        panel.Children.Add(bars);
        status.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        panel.Children.Add(status);
        panel.Children.Add(analysisPanel);
        return Skin.Card("play", "Listen and compare", new StackPanel(), panel, Skin.ThemeAccent(this));
    }

    private void FollowBoxes()
    {
        (int from, int to, string? error) = MigrationSoundInfo.Bars(fromBox.Text, toBox.Text);
        if (error is null) strip.SetRange(from, to);
        else Say(error);
    }

    private void Say(string text)
    {
        status.Text = text;
        status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task MigrateAsync()
    {
        if (!MigrationSoundInfo.Warns(ticked, analysed))
        {
            DialogResult = true;
            return;
        }

        switch (AskAnalysis())
        {
            case AnalysisChoice.Run:
                if (actions is not null) await AnalyseAsync(actions);
                break;
            case AnalysisChoice.MigrateAnyway:
                DialogResult = true;
                break;
            default:
                break;
        }
    }

    // the question of Migrate with a block on the new sound that the full analysis did not cover (owner's words, 2026-12-19)
    private AnalysisChoice AskAnalysis()
    {
        AnalysisChoice choice = AnalysisChoice.Cancel;
        Window ask = new()
        {
            Title = "Migrate",
            Owner = this,
            SizeToContent = SizeToContent.WidthAndHeight,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            ShowInTaskbar = false,
        };
        ask.SetResourceReference(BackgroundProperty, "Chrome");
        ask.SetResourceReference(ForegroundProperty, "Text");
        StackPanel root = new() { Margin = new Thickness(18) };
        TextBlock question = Words("Are you sure you don't want to run the full analysis first?", "Text", 13);
        question.MaxWidth = 420;
        root.Children.Add(question);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) };
        foreach ((string label, AnalysisChoice value) in new[] { ("Run full analysis", AnalysisChoice.Run), ("Migrate anyway", AnalysisChoice.MigrateAnyway), ("Cancel", AnalysisChoice.Cancel) })
        {
            Button button = new()
            {
                Content = label,
                Padding = new Thickness(12, 4, 12, 4),
                Margin = new Thickness(8, 0, 0, 0),
                IsDefault = value == AnalysisChoice.Run,
                IsCancel = value == AnalysisChoice.Cancel,
            };
            AutomationProperties.SetName(button, label);
            button.Click += (_, _) =>
            {
                choice = value;
                ask.DialogResult = value != AnalysisChoice.Cancel;
            };
            buttons.Children.Add(button);
        }

        root.Children.Add(buttons);
        ask.Content = root;
        ask.ShowDialog();
        return choice;
    }

    private async Task CompareAsync(MigrationSoundActions with)
    {
        (int from, int to, string? error) = MigrationSoundInfo.Bars(fromBox.Text, toBox.Text);
        if (error is not null)
        {
            Say(error);
            return;
        }

        strip.SetRange(from, to);
        CancellationToken token = Restart();
        play.IsEnabled = false;
        try
        {
            Say("Rendering…");
            (byte[]? old, byte[]? migrated, string message) = await with.Render(Trial, from, to, token);
            if (old is null || migrated is null)
            {
                Say(message);
                return;
            }

            strip.Mark(FloatMigrationReport.PeakPerBar(old, migrated, with.SamplesPerBar), from);
            FloatMigrationReport.Difference difference = FloatMigrationReport.CompareWav(old, migrated);
            string span = $"Bars {from.ToString(CultureInfo.InvariantCulture)}-{to.ToString(CultureInfo.InvariantCulture)}: "
                + $"{MigrationSoundInfo.LevelText(MigrationSoundInfo.Level(difference.PeakDb)).ToLowerInvariant()}, {MigrationSoundInfo.DifferenceText(difference)}";
            Say("Playing old — " + span);
            await PlayAsync(old, token);
            Say("Playing new — " + span);
            await PlayAsync(migrated, token);
            Say(span);
        }
        catch (OperationCanceledException)
        {
            // the window closed or a new comparison started
        }
        catch (InvalidDataException e)
        {
            Say("Not compared: " + e.Message);
        }
        finally
        {
            play.IsEnabled = true;
        }
    }

    private async Task AnalyseAsync(MigrationSoundActions with)
    {
        CancellationToken token = Restart();
        IReadOnlySet<string> trial = Trial;
        string comparison = MigrationSoundInfo.Comparison(ticked);
        analyse.IsEnabled = false;
        play.IsEnabled = false;
        try
        {
            Say("Rendering the whole song twice…");
            MigrationAnalysis result = await with.Analyse(trial, token);
            if (result.Old is null || result.New is null)
            {
                Say(result.Message);
                return;
            }

            double[] perBar = FloatMigrationReport.PeakPerBar(result.Old, result.New, with.SamplesPerBar);
            strip.Peaks = FloatMigrationReport.Peaks(result.Old, 600);
            strip.Mark(perBar, 1);
            Say(string.Empty);
            analysed = trial;
            ShowAnalysis(comparison, perBar, with.SongBars, FloatMigrationReport.CompareWav(result.Old, result.New), result.Blocks);
        }
        catch (OperationCanceledException)
        {
            // the window closed or another render started
        }
        catch (InvalidDataException e)
        {
            Say("Not analysed: " + e.Message);
        }
        finally
        {
            analyse.IsEnabled = true;
            play.IsEnabled = true;
        }
    }

    // the result as a table: what was compared, where it differs, then the whole song and each block with peak, RMS and how large
    private void ShowAnalysis(string comparison, double[] perBar, int songBars, FloatMigrationReport.Difference whole,
        IReadOnlyList<(string Block, FloatMigrationReport.Difference? Difference, string Message)> blocks)
    {
        analysisPanel.Children.Clear();
        analysisPanel.Children.Add(Words(comparison, "Muted"));
        TextBlock where = Words(MigrationSoundInfo.Where(perBar, 1), "Text", 13);
        where.Margin = new Thickness(0, 4, 0, 8);
        analysisPanel.Children.Add(where);
        Grid table = new();
        foreach (GridLength width in new[] { new GridLength(1, GridUnitType.Star), new GridLength(110), new GridLength(110), new GridLength(130) })
        {
            table.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        void Row(string[] cells, string brush, DifferenceLevel? level, FontWeight weight)
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int c = 0; c < cells.Length; c++)
            {
                string key = c == 3 && level is { } l ? l switch { DifferenceLevel.Audible => "Error", DifferenceLevel.Quiet => "Warning", _ => "Muted" } : brush;
                TextBlock cell = Words(cells[c], key, 12, weight);
                cell.Padding = new Thickness(6, 3, 6, 3);
                Grid.SetRow(cell, table.RowDefinitions.Count - 1);
                Grid.SetColumn(cell, c);
                if (cells.Length == 2 && c == 1) Grid.SetColumnSpan(cell, 3);
                table.Children.Add(cell);
            }
        }

        Row(["Compared", "Peak", "RMS", "Difference"], "Muted", null, FontWeights.SemiBold);
        DifferenceLevel wholeLevel = MigrationSoundInfo.Level(whole.PeakDb);
        string[] wholeRow = [MigrationSoundInfo.WholeSong(songBars, perBar.Length), Db(whole.PeakDb), Db(whole.RmsDb), MigrationSoundInfo.LevelText(wholeLevel)];
        Row(wholeRow, "Text", wholeLevel, FontWeights.Normal);
        foreach ((string block, FloatMigrationReport.Difference? difference, string message) in blocks)
        {
            if (difference is null)
            {
                Row([block + " (its own take)", message], "Muted", null, FontWeights.Normal);
            }
            else
            {
                DifferenceLevel level = MigrationSoundInfo.Level(difference.PeakDb);
                Row([block + " (its own take)", Db(difference.PeakDb), Db(difference.RmsDb), MigrationSoundInfo.LevelText(level)], "Text", level, FontWeights.Normal);
            }
        }

        Border well = new() { Child = table, CornerRadius = new CornerRadius(5), BorderThickness = new Thickness(1), Padding = new Thickness(4) };
        well.SetResourceReference(Border.BorderBrushProperty, "Line");
        well.SetResourceReference(Border.BackgroundProperty, "Field");
        analysisPanel.Children.Add(well);
        analysisPanel.Visibility = Visibility.Visible;
    }

    // a choice changed after the analysis: say that the table shows another migration
    private void ShowStale()
    {
        if (analysed is null || analysisPanel.Children.Count == 0) return;
        bool same = analysed.SetEquals(Trial);
        if (analysisPanel.Children[0] is TextBlock first)
        {
            first.Text = same ? first.Text.Replace(" (the choices changed after it)", string.Empty, StringComparison.Ordinal)
                : first.Text.EndsWith("(the choices changed after it)", StringComparison.Ordinal) ? first.Text : first.Text + " (the choices changed after it)";
        }
    }

    private static string Db(double value) => double.IsNegativeInfinity(value) ? "-inf dBFS" : value.ToString("0.0", CultureInfo.InvariantCulture) + " dBFS";

    private CancellationToken Restart()
    {
        running?.Cancel();
        running = new CancellationTokenSource();
        player.Stop();
        return running.Token;
    }

    // plays one render to its end; the stream stays open while it plays
    private async Task PlayAsync(byte[] wav, CancellationToken token)
    {
        using MemoryStream stream = new(wav, writable: false);
        player.Play(stream, TimeSpan.Zero);
        await Task.Delay(100, token);
        while (player.Playing) await Task.Delay(100, token);
    }

    private static TextBlock Label(string text)
    {
        TextBlock label = Words(text, "Text");
        label.VerticalAlignment = VerticalAlignment.Center;
        return label;
    }

    private static TextBlock Words(string text, string brush, double size = 12, FontWeight? weight = null)
    {
        TextBlock block = new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, FontWeight = weight ?? FontWeights.Normal, LineHeight = double.NaN };
        block.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return block;
    }
}

/// <summary>How large the difference between the old and the new sound is (<see cref="MigrationSoundInfo.Level"/>).</summary>
public enum DifferenceLevel
{
    /// <summary>No difference.</summary>
    None,

    /// <summary>A few 16-bit steps.</summary>
    Rounding,

    /// <summary>Under -60 dBFS.</summary>
    Quiet,

    /// <summary>May be heard.</summary>
    Audible,
}

/// <summary>What the migration dialog asks of its song: the length, the clock, an A/B render of a range and the full analysis.</summary>
/// <param name="SongBars">The bars of the song.</param>
/// <param name="SamplesPerBar">The frames of one bar.</param>
/// <param name="Render">Renders the old song and the song with the new sound for the given blocks over the bars (first, last).</param>
/// <param name="Analyse">Renders the whole song both ways and the given blocks one by one.</param>
public sealed record MigrationSoundActions(
    int SongBars,
    int SamplesPerBar,
    Func<IReadOnlySet<string>, int, int, CancellationToken, Task<(byte[]? Old, byte[]? New, string Message)>> Render,
    Func<IReadOnlySet<string>, CancellationToken, Task<MigrationAnalysis>> Analyse);

/// <summary>The result of the full analysis: the whole song old and new, and each block with the new sound against its old take.</summary>
/// <param name="Old">The old song, or null when it could not be built.</param>
/// <param name="New">The song with the new sound, or null.</param>
/// <param name="Blocks">The difference of each block's own take, or why there is none.</param>
/// <param name="Message">Why the song could not be built.</param>
public sealed record MigrationAnalysis(byte[]? Old, byte[]? New, IReadOnlyList<(string Block, FloatMigrationReport.Difference? Difference, string Message)> Blocks, string Message);
