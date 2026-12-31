using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Ample.Audio.Engine;
using Ample.Audio.IO;

namespace Ample.Serendipity;

/// <summary>
/// The States of a game score (plan L2, the native twin of the web Playlist's States view): a matrix of layers against states where a cell is the
/// level (0 to 1) of a layer in a state. A level is written to the score file at once (rules in <see cref="GameScoreLevels"/>); the file is resolved
/// inside the project every time it is read or written. Building the stems and hearing a state stay in the score's own build.
/// </summary>
internal sealed class GameStatesWindow : Window
{
    private readonly string projectRoot;
    private readonly string relative;
    private readonly Controls.PathTextBlock status = new() { Margin = new Thickness(8, 6, 8, 8), TextWrapping = TextWrapping.Wrap };
    private readonly ScrollViewer body = new() { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };

    private readonly Action<string?, IReadOnlyDictionary<string, double>?>? showState;
    private readonly ComboBox overlay = new() { Margin = new Thickness(8, 8, 8, 0), MinWidth = 160, HorizontalAlignment = HorizontalAlignment.Left };
    private string? shown;

    internal GameStatesWindow(string projectRoot, Action<string?, IReadOnlyDictionary<string, double>?>? showState = null, string relative = GameScoreLevels.DefaultPath)
    {
        this.projectRoot = projectRoot;
        this.relative = relative;
        this.showState = showState;
        System.Windows.Automation.AutomationProperties.SetName(overlay, "State shown on the Playlist");
        overlay.ToolTip = "Dims the Playlist lines that are silent in this state and shows the level of the others.";
        overlay.SelectionChanged += (_, _) =>
        {
            shown = overlay.SelectedItem as string is { Length: > 0 } s && s != NoState ? s : null;
            Overlay();
        };
        Closed += (_, _) => this.showState?.Invoke(null, null);
        Title = "Game score states";
        Width = 640;
        Height = 420;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        status.SetResourceReference(ForegroundProperty, "Text");
        System.Windows.Automation.AutomationProperties.SetName(this, "Game score states");
        DockPanel root = new();
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(status);
        DockPanel.SetDock(overlay, Dock.Top);
        root.Children.Add(overlay);
        root.Children.Add(body);
        Content = root;
        Show(Load());
    }

    /// <summary>Tells whether a project has a score file.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <returns>True when game/score.json is there.</returns>
    internal static bool HasScore(string projectRoot) => Full(projectRoot, GameScoreLevels.DefaultPath) is { } full && File.Exists(full);

    private static string? Full(string projectRoot, string relative)
    {
        try
        {
            return ProjectPath.Resolve(new PhysicalFileSystem(), projectRoot, relative);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or Ample.Core.Abstractions.AmpleException)
        {
            return null;
        }
    }

    private (string? Text, string? Error) Load()
    {
        if (Full(projectRoot, relative) is not { } full) return (null, $"{relative} is not a file of this project.");
        try
        {
            if (!File.Exists(full)) return (null, $"This project has no game score ({relative}).");
            if (new FileInfo(full).Length > GameScoreLevels.MostBytes) return (null, $"{relative} is too big to edit here.");
            return (File.ReadAllText(full), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (null, $"{relative} cannot be read: {ex.Message}");
        }
    }

    private void Show((string? Text, string? Error) loaded)
    {
        if (loaded.Text is null || !GameScoreDefinition.TryParse(loaded.Text, out GameScoreDefinition? score, out IReadOnlyList<string> problems) || score is null)
        {
            body.Content = null;
            status.Text = loaded.Error ?? "The score has problems; fix it as text first.";
            return;
        }

        Grid grid = new() { Margin = new Thickness(8) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foreach (GameScoreState _ in score.States) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        for (int c = 0; c < score.States.Count; c++) Cell(grid, 0, c + 1, Head(score.States[c].Id + (score.States[c].Id == score.InitialState ? " (start)" : string.Empty)));
        for (int r = 0; r < score.Layers.Count; r++)
        {
            GameScoreLayer layer = score.Layers[r];
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Cell(grid, r + 1, 0, Head($"{layer.Id} · {layer.Block}"));
            for (int c = 0; c < score.States.Count; c++)
            {
                string state = score.States[c].Id;
                TextBox box = new()
                {
                    Text = GameScoreLevels.LevelOf(score, state, layer.Id).ToString("0.##", CultureInfo.InvariantCulture),
                    MinWidth = 56,
                    Margin = new Thickness(2),
                    Padding = new Thickness(4, 2, 4, 2),
                    ToolTip = $"The level of {layer.Id} in {state}, 0 to 1 (0: silent).",
                };
                System.Windows.Automation.AutomationProperties.SetName(box, $"{layer.Id} in {state}");
                string shown = box.Text;
                void Commit()
                {
                    if (box.Text == shown) return;
                    shown = box.Text;
                    Write(state, layer.Id, box.Text);
                }

                box.LostKeyboardFocus += (_, _) => Commit();
                box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Commit(); e.Handled = true; } };
                Cell(grid, r + 1, c + 1, box);
            }
        }

        body.Content = grid;
        string? keep = shown;
        overlay.ItemsSource = new[] { NoState }.Concat(score.States.Select(s => s.Id)).ToList();
        overlay.SelectedItem = keep is not null && score.States.Any(s => s.Id == keep) ? keep : NoState;
        status.Text = $"{score.Name}: {score.Layers.Count} layers, {score.States.Count} states. A level is written to {relative} at once; build the score to hear it.";
    }

    private const string NoState = "No state on the Playlist";

    // the chosen state on the Playlist: the level of each layer's block, read from the file as it is now
    private void Overlay()
    {
        if (showState is null) return;
        if (shown is null || Load().Text is not { } text || !GameScoreDefinition.TryParse(text, out GameScoreDefinition? score, out _) || score is null)
        {
            showState(null, null);
            return;
        }

        Dictionary<string, double> levels = new(StringComparer.Ordinal);
        foreach (GameScoreLayer layer in score.Layers)
        {
            levels[layer.Block] = Math.Max(levels.GetValueOrDefault(layer.Block), GameScoreLevels.LevelOf(score, shown, layer.Id));
        }

        showState(shown, levels);
    }

    private static TextBlock Head(string text) => new() { Text = text, Margin = new Thickness(4, 2, 8, 2), VerticalAlignment = VerticalAlignment.Center, FontWeight = FontWeights.SemiBold };

    private static void Cell(Grid grid, int row, int column, UIElement element)
    {
        Grid.SetRow(element, row);
        Grid.SetColumn(element, column);
        grid.Children.Add(element);
    }

    private void Write(string state, string layer, string typed)
    {
        if (GameScoreLevels.Read(typed) is not { } value)
        {
            status.Text = "A level is a number from 0 to 1.";
            return;
        }

        (string? text, string? loadError) = Load();
        if (text is null)
        {
            status.Text = loadError ?? string.Empty;
            return;
        }

        (string? next, string? error) = GameScoreLevels.WithLevel(text, state, layer, value);
        if (next is null || Full(projectRoot, relative) is not { } full)
        {
            status.Text = error ?? $"{relative} is not a file of this project.";
            return;
        }

        try
        {
            Ample.Audio.IO.ProjectText.Write(full, next);
            status.Text = $"{layer} in {state} is {Math.Round(value, 2).ToString("0.##", CultureInfo.InvariantCulture)} now ({relative}).";
            Overlay();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Ample.Core.Abstractions.AmpleException)
        {
            status.Text = $"{relative} cannot be written: {ex.Message}";
        }
    }
}
