using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The lyrics editor of a <c>lyrics</c> block (plan/native-studio-gaps.md I4, the web's <c>web/app/lyrics.js</c>): the rows of the file the block names (a bar and its
/// words, or a section tag), each with its time in seconds; + line, + tag, move, remove, sort by time, its own Undo and Redo, the checks against the block's part, .lrc
/// and .srt import and .lrc export. Apply writes the file through the journal (and names a new file in the block first), Cancel throws the changes away.
/// </summary>
public sealed class LyricsEditorWindow : Window
{
    private readonly SongDocument song;
    private readonly string block;
    private readonly string file;
    private readonly bool named;
    private readonly StackPanel rowsPanel = new();
    private readonly StackPanel checksPanel = new();
    private readonly Stack<string> undo = new();
    private readonly Stack<string> redo = new();
    private readonly Button undoButton;
    private readonly Button redoButton;
    private List<LyricRow> rows;

    /// <summary>Initializes a new instance of the <see cref="LyricsEditorWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="block">The lyrics block.</param>
    /// <param name="file">The file it names (or the one it will name).</param>
    /// <param name="named">Whether the block names the file already.</param>
    /// <param name="text">The text of the file.</param>
    public LyricsEditorWindow(SongDocument song, string block, string file, bool named, string text)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        this.block = block;
        this.file = file;
        this.named = named;
        (IReadOnlyList<LyricRow> read, IReadOnlyList<int> bad) = LyricsModel.Parse(text);
        rows = [.. read];
        Title = $"Lyrics: {block}   {file}";
        Width = 820;
        Height = 640;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, "Lyrics of " + block);
        WrapPanel bar = new() { Margin = new Thickness(12, 10, 12, 4) };
        bar.Children.Add(Act("+ Line", "Add a line", () => Change(list => list.Add(new LyricRow(NextBar(list), string.Empty)))));
        ComboBox tag = new() { ItemsSource = (string[])["+ Tag…", .. LyricsModel.Tags], SelectedIndex = 0, Margin = new Thickness(0, 0, 6, 0) };
        AutomationProperties.SetName(tag, "Add a tag");
        tag.SelectionChanged += (_, _) =>
        {
            if (tag.SelectedIndex <= 0 || tag.SelectedItem is not string chosen) return;
            Change(list => list.Add(new LyricRow(0, chosen, true)));
            tag.SelectedIndex = 0;
        };
        bar.Children.Add(tag);
        bar.Children.Add(Act("Sort by time", "Sort by time", () =>
        {
            if (!LyricsModel.IsSorted(rows)) Change(list => list.Sort((_, _) => 0), LyricsModel.SortByTime(rows));
        }));
        undoButton = Act("↶ Undo", "Undo", Undo);
        redoButton = Act("↷ Redo", "Redo", Redo);
        bar.Children.Add(undoButton);
        bar.Children.Add(redoButton);
        bar.Children.Add(Act("Import…", "Import lyrics", Import));
        bar.Children.Add(Act("Export .lrc", "Export lrc", Export));
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12, 6, 12, 10) };
        buttons.Children.Add(Act("Cancel", "Cancel", Close));
        Button apply = Act("Apply", "Apply", () => _ = ApplyAsync());
        apply.IsDefault = true;
        buttons.Children.Add(apply);
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        ScrollViewer checks = new() { Content = checksPanel, MaxHeight = 140, Margin = new Thickness(12, 4, 12, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        DockPanel.SetDock(checks, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(buttons);
        root.Children.Add(checks);
        root.Children.Add(new ScrollViewer { Content = rowsPanel, Margin = new Thickness(12, 0, 12, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        Draw();
        if (bad.Count > 0) song.Say($"Line(s) {string.Join(", ", bad)} of {file} are not in the [bar N] text format and are not shown (Apply leaves them out).");
    }

    /// <summary>Gets the rows as they are in the editor.</summary>
    public IReadOnlyList<LyricRow> Rows => rows;

    private (double Tempo, double Beats, double Start, double? End, bool First5) Placement()
    {
        AmpleDocument? doc = song.Parsed;
        BlockNode? node = doc?.Blocks.FirstOrDefault(b => b.Name == block);
        double tempo = doc?.Project?.Tempo is { } t && t > 0 ? t : 120;
        double beats = doc?.Project?.BeatsPerBar ?? 4;
        double start = 1;
        double? end = null;
        if (node?.Parts.FirstOrDefault() is { } part)
        {
            start = part.At;
            end = part.At + part.Length;
        }

        bool first5 = node?.Parameters.Any(p => p.Name == "first5s" && p.Value.Trim().Trim('"') == "check") == true;
        return (tempo, beats, start, end, first5);
    }

    private static double NextBar(List<LyricRow> list) => list.Where(r => !r.Tag).Select(r => r.Bar + 1).DefaultIfEmpty(1).Max();

    private void Change(Action<List<LyricRow>> edit, IReadOnlyList<LyricRow>? replace = null)
    {
        undo.Push(JsonSerializer.Serialize(rows));
        redo.Clear();
        if (replace is not null) rows = [.. replace];
        else edit(rows);
        Draw();
    }

    private void Undo()
    {
        if (undo.Count == 0) return;
        redo.Push(JsonSerializer.Serialize(rows));
        rows = JsonSerializer.Deserialize<List<LyricRow>>(undo.Pop()) ?? [];
        Draw();
    }

    private void Redo()
    {
        if (redo.Count == 0) return;
        undo.Push(JsonSerializer.Serialize(rows));
        rows = JsonSerializer.Deserialize<List<LyricRow>>(redo.Pop()) ?? [];
        Draw();
    }

    private void Draw()
    {
        (double tempo, double beats, double start, double? end, bool first5) = Placement();
        rowsPanel.Children.Clear();
        for (int i = 0; i < rows.Count; i++)
        {
            int index = i;
            LyricRow r = rows[i];
            DockPanel line = new() { Margin = new Thickness(0, 1, 0, 1) };
            WrapPanel tools = new();
            tools.Children.Add(Act("↑", $"Line {i + 1} up", () => Change(list => (list[index - 1], list[index]) = (list[index], list[index - 1])), i > 0));
            tools.Children.Add(Act("↓", $"Line {i + 1} down", () => Change(list => (list[index + 1], list[index]) = (list[index], list[index + 1])), i < rows.Count - 1));
            tools.Children.Add(Act("✕", $"Remove line {i + 1}", () => Change(list => list.RemoveAt(index))));
            DockPanel.SetDock(tools, Dock.Right);
            line.Children.Add(tools);
            if (r.Tag)
            {
                TextBox tagBox = Field(r.Text, $"Tag {i + 1}", 200, typed => Change(list => list[index] = list[index] with { Text = "[" + typed.Trim().Trim('[', ']').Trim() + "]" }));
                tagBox.FontWeight = FontWeights.Bold;
                line.Children.Add(tagBox);
            }
            else
            {
                TextBox barBox = Field(r.Bar.ToString("0.##", CultureInfo.InvariantCulture), $"Bar of line {i + 1}", 56, typed =>
                {
                    if (double.TryParse(typed.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double bar) && double.IsFinite(bar) && bar >= 1 && bar <= 99_999)
                    {
                        Change(list => list[index] = list[index] with { Bar = Math.Round(bar, 2) });
                    }
                });
                DockPanel.SetDock(barBox, Dock.Left);
                line.Children.Add(barBox);
                TextBlock seconds = new()
                {
                    Text = ((r.Bar - 1) * beats * 60 / tempo).ToString("0.0", CultureInfo.InvariantCulture) + " s",
                    Width = 52,
                    Opacity = 0.7,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(4, 0, 4, 0),
                };
                DockPanel.SetDock(seconds, Dock.Left);
                line.Children.Add(seconds);
                line.Children.Add(Field(r.Text, $"Words of line {i + 1}", double.NaN, typed => Change(list => list[index] = list[index] with { Text = typed.Replace('\n', ' ').Replace('\r', ' ') })));
            }

            rowsPanel.Children.Add(line);
        }

        checksPanel.Children.Clear();
        foreach (LyricCheck c in LyricsModel.Checks(rows, start, end, tempo, beats, first5))
        {
            checksPanel.Children.Add(new TextBlock
            {
                Text = (c.Severity == "error" ? "✕ " : c.Severity == "warning" ? "▲ " : "ⓘ ") + c.Message,
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Foreground = c.Severity == "info" ? EffectPlot.Paint(0x9D, 0x9D, 0x9D) : EffectPlot.Paint(0xF4, 0x87, 0x71),
            });
        }

        undoButton.IsEnabled = undo.Count > 0;
        redoButton.IsEnabled = redo.Count > 0;
    }

    private void Import()
    {
        (double tempo, double beats, _, _, _) = Placement();
        string hint = $"Paste .lrc or .srt text. Times become bars at the project tempo ({tempo.ToString(CultureInfo.InvariantCulture)} bpm), counted from the start of the song.";
        if (PasteDialog.Ask(this, "Import lyrics", hint) is not { } pasted) return;
        (string text, bool replaceAll) = pasted;
        IReadOnlyList<LyricRow> found = LyricsModel.Import(text, tempo, beats);
        if (found.Count == 0)
        {
            song.Say("Nothing recognised: expected [mm:ss.xx] lines or .srt blocks.");
            return;
        }

        List<LyricRow> next = replaceAll ? [.. found] : [.. rows, .. found];
        Change(_ => { }, next);
        song.Say($"Imported {found.Count} line(s).");
    }

    private void Export()
    {
        (double tempo, double beats, _, _, _) = Placement();
        new TextDialog("Export .lrc", $"Line timing as .lrc (seconds from the song start at {tempo.ToString(CultureInfo.InvariantCulture)} bpm). Copy it.", LyricsModel.ExportLrc(rows, tempo, beats))
        {
            Owner = this,
        }.ShowDialog();
    }

    private async Task ApplyAsync()
    {
        if (ProjectFileAccess.Resolve(song.ProjectRoot, file) is not { } full)
        {
            song.Say($"{file} is not a file of the project: the lyrics were not written.");
            return;
        }

        try
        {
            string? folder = Path.GetDirectoryName(full);
            if (folder is not null) Directory.CreateDirectory(folder);
            await song.Session.SaveFileAsync(full, LyricsModel.Format(rows)).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            song.Say("The lyrics were not written: " + ex.Message);
            return;
        }

        if (!named) song.SetParameter(block, "file", "\"" + file + "\"");
        song.Say($"Wrote {file} ({rows.Count(r => !r.Tag)} lines).");
        Close();
    }

    private static TextBox Field(string value, string name, double width, Action<string> commit)
    {
        TextBox box = new() { Text = value, Width = width, Margin = new Thickness(0, 0, 4, 0), VerticalContentAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(box, name);
        box.LostKeyboardFocus += (_, _) =>
        {
            if (box.Text != value) commit(box.Text);
        };
        return box;
    }

    private static Button Act(string text, string name, Action run, bool enabled = true)
    {
        Button button = new() { Content = text, Padding = new Thickness(6, 1, 6, 1), Margin = new Thickness(0, 0, 4, 0), IsEnabled = enabled };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => run();
        return button;
    }
}
