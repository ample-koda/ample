using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway.Performance;

/// <summary>
/// The Quick start dialog (PF5, mockup <c>v2-quickstart.png</c>): what AMPLE read in the song, the blocks it picked per role, a preview of the pads and of the scenes, and three buttons:
/// Start the set, Shuffle picks, Back. Only offered while no set plays (no modal while playing). The song file is never changed: Start only gives the plan back.
/// </summary>
public sealed class QuickStartWindow : Window
{
    private readonly Func<int, QuickPlan> make;
    private readonly string song;
    private readonly StackPanel roles = new();
    private readonly WrapPanel preview = new() { Margin = new Thickness(0, 6, 0, 8) };
    private readonly WrapPanel sections = new();
    private readonly TextBlock summary = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 14) };
    private int shuffle;

    /// <summary>Initializes a new instance of the <see cref="QuickStartWindow"/> class.</summary>
    /// <param name="songName">The song (its name is in the title).</param>
    /// <param name="make">Makes the plan for a shuffle number (0 is the first pick).</param>
    public QuickStartWindow(string songName, Func<int, QuickPlan> make)
    {
        song = songName ?? throw new ArgumentNullException(nameof(songName));
        this.make = make ?? throw new ArgumentNullException(nameof(make));
        Title = "Quick start";
        Width = 1300;
        Height = 760;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = PerformancePalette.Back;
        Foreground = PerformancePalette.Text;
        FontFamily = new FontFamily("Segoe UI");
        AutomationProperties.SetName(this, "Quick start");
        summary.Foreground = PerformancePalette.Muted;

        TextBlock head = new() { FontSize = 24, FontWeight = FontWeights.SemiBold, Foreground = PerformancePalette.Text, Margin = new Thickness(0, 0, 0, 2) };
        head.Inlines.Add(new System.Windows.Documents.Run("⚡ Quick start") { Foreground = PerformancePalette.Pink });
        head.Inlines.Add(new System.Windows.Documents.Run(" — a playable set from " + song));
        Button start = ActionButton("▶ Start the set", "Start the set", true);
        Button again = ActionButton("↻ Shuffle picks", "Shuffle picks", false);
        Button back = ActionButton("Back", "Back", false);
        start.Click += (_, _) => DialogResult = true;
        again.Click += (_, _) =>
        {
            shuffle++;
            Fill();
        };
        back.Click += (_, _) => DialogResult = false;
        back.IsCancel = true;
        TextBlock note = new() { Text = "Start arms the first scene: the music comes in on the next bar. Undo Quick start puts the old set back in one step.",
            Foreground = PerformancePalette.Muted, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(start);
        buttons.Children.Add(again);
        buttons.Children.Add(back);
        buttons.Children.Add(note);

        Grid body = new();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        ScrollViewer rolesScroll = new() { Content = roles, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 16, 0) };
        StackPanel right = new();
        right.Children.Add(Caption("PREVIEW OF THE SET"));
        right.Children.Add(preview);
        right.Children.Add(Caption("SCENES"));
        right.Children.Add(sections);
        Grid.SetColumn(right, 1);
        body.Children.Add(rolesScroll);
        body.Children.Add(right);

        StackPanel steps = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
        steps.Children.Add(Step("1  Read the song", false));
        steps.Children.Add(Step("2  Check the picks", true));
        steps.Children.Add(Step("3  Play", false));
        DockPanel root = new() { Margin = new Thickness(26, 22, 26, 20) };
        DockPanel.SetDock(steps, Dock.Top);
        DockPanel.SetDock(head, Dock.Top);
        DockPanel.SetDock(summary, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(head);
        root.Children.Add(summary);
        root.Children.Add(steps);
        root.Children.Add(buttons);
        root.Children.Add(body);
        Content = root;
        Fill();
    }

    /// <summary>Gets the plan that is shown now (what Start gives back).</summary>
    public QuickPlan Plan { get; private set; } = new(PerformanceLayout.Empty, PerformanceStyle.Empty, new Dictionary<PerformanceRole, IReadOnlyList<string>>(), [], 0);

    private void Fill()
    {
        Plan = make(shuffle);
        roles.Children.Clear();
        preview.Children.Clear();
        sections.Children.Clear();
        summary.Text = $"AMPLE read the song: {Plan.BlockCount} blocks, {Plan.Sections.Count} sections. It picked the blocks that make a set. Press Shuffle to pick others, then Start.";
        foreach (PerformanceRole role in PerformanceRoles.All)
        {
            if (!Plan.Roles.TryGetValue(role, out IReadOnlyList<string>? names) || names.Count == 0) continue;
            uint c = PerformanceRoles.ColorOf(role);
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 8), Background = PerformancePalette.Panel };
            row.Children.Add(new Border { Width = 5, Background = PerformancePalette.Solid(c) });
            StackPanel text = new() { Margin = new Thickness(12, 8, 8, 8) };
            text.Children.Add(new TextBlock { Text = PerformanceRoles.NameOf(role).ToUpperInvariant(), FontWeight = FontWeights.SemiBold, Foreground = PerformancePalette.Solid(c) });
            text.Children.Add(new TextBlock { Text = string.Join(", ", names), Foreground = PerformancePalette.Muted, TextWrapping = TextWrapping.Wrap });
            row.Children.Add(text);
            AutomationProperties.SetName(row, "Role " + PerformanceRoles.NameOf(role) + ": " + string.Join(", ", names));
            roles.Children.Add(row);
        }

        if (roles.Children.Count == 0) roles.Children.Add(new TextBlock { Text = "The song has no blocks that make sound a pad can play.", Foreground = PerformancePalette.Muted,
            TextWrapping = TextWrapping.Wrap });
        int deepest = Plan.Layout.Lanes.Count == 0 ? 0 : Plan.Layout.Lanes.Max(l => l.Clips.Count);
        for (int row = 0; row < deepest; row++)
        {
            foreach (PerformanceLane lane in Plan.Layout.Lanes)
            {
                if (row >= lane.Clips.Count) continue;
                uint c = PerformancePalette.ColorOf(Plan.Style.Lanes.GetValueOrDefault(lane.Name), lane.Name);
                StackPanel tile = new();
                tile.Children.Add(new TextBlock { Text = lane.Clips[row].Label, FontWeight = FontWeights.SemiBold, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
                tile.Children.Add(new TextBlock { Text = lane.Clips[row].Id, Foreground = PerformancePalette.Muted, FontSize = 10.5, TextTrimming = TextTrimming.CharacterEllipsis });
                preview.Children.Add(new Border { Width = 148, Height = 52, Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(10, 8, 10, 4), CornerRadius = new CornerRadius(7),
                    Background = PerformancePalette.Solid(c, 60), BorderBrush = PerformancePalette.Solid(c, 150), BorderThickness = new Thickness(1), Child = tile });
            }
        }

        for (int i = 0; i < Plan.Layout.Scenes.Count; i++)
        {
            PerformanceScene scene = Plan.Layout.Scenes[i];
            QuickSection? s = i < Plan.Sections.Count ? Plan.Sections[i] : null;
            StackPanel tile = new();
            tile.Children.Add(new TextBlock { Text = scene.Name, FontWeight = FontWeights.SemiBold });
            tile.Children.Add(new TextBlock { Text = (s is null ? string.Empty
                : $"bars {s.FirstBar.ToString(CultureInfo.InvariantCulture)}-{s.LastBar.ToString(CultureInfo.InvariantCulture)}") + (i == 0 ? " · armed" : string.Empty),
                Foreground = PerformancePalette.Muted, FontSize = 10.5 });
            sections.Children.Add(new Border { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 7, 12, 7), CornerRadius = new CornerRadius(6),
                Background = PerformancePalette.Panel, BorderBrush = i == 0 ? PerformancePalette.Cyan : PerformancePalette.Line, BorderThickness = new Thickness(1.2), Child = tile });
        }

        if (sections.Children.Count == 0) sections.Children.Add(new TextBlock { Text = "The song places no blocks on bars, so there are no scenes: launch the pads.",
            Foreground = PerformancePalette.Muted });
    }

    // the three steps of the mockup: the one we are at has the hot pink fill
    private static Border Step(string text, bool here) => new()
    {
        CornerRadius = new CornerRadius(14),
        Padding = new Thickness(14, 5, 14, 5),
        Margin = new Thickness(0, 0, 8, 0),
        Background = here ? PerformancePalette.Accent : PerformancePalette.Chrome,
        Child = new TextBlock { Text = text, Foreground = here ? Brushes.White : PerformancePalette.Muted, FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal },
    };

    private static TextBlock Caption(string text) => new() { Text = text, FontSize = 11, Foreground = PerformancePalette.Muted, Margin = new Thickness(0, 0, 0, 4) };

    private static Button ActionButton(string text, string name, bool primary)
    {
        Button b = new()
        {
            Content = text,
            Padding = new Thickness(18, 8, 18, 8),
            Margin = new Thickness(0, 0, 10, 0),
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Foreground = PerformancePalette.Text,
            Background = primary ? PerformancePalette.Accent : PerformancePalette.Panel,
            BorderBrush = primary ? PerformancePalette.Pink : PerformancePalette.Line,
        };
        AutomationProperties.SetName(b, name);
        return b;
    }
}
