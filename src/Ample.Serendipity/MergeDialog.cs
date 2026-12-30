using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Storage.History;

namespace Ample.Serendipity;

/// <summary>A merge before it happens: which side is taken where both branches changed the same, and what comes along. No side is chosen beforehand.</summary>
public sealed class MergeDialog : HistoryDialog
{
    /// <summary>The heading of what the person chooses.</summary>
    public const string Both = "Changed on both branches";

    private readonly ProjectMerge merge;
    private readonly Dictionary<MergeChoice, (RadioButton Mine, RadioButton Theirs)> sides = [];
    private readonly MergeListening? listening;
    private string? shownErrors;

    /// <summary>Initializes a new instance of the <see cref="MergeDialog"/> class.</summary>
    /// <param name="merge">The merge.</param>
    /// <param name="player">Plays the versions, or null when they cannot be heard.</param>
    internal MergeDialog(ProjectMerge merge, MergePlayer? player = null)
        : base(Named(merge), $"The changes of {merge.Sides.From} come into {merge.Sides.To}, as a new checkpoint. {merge.Sides.From} stays as it is.")
    {
        this.merge = merge;
        Width = 760;
        if (player is not null && MergeListening.SongOf(merge, player.OpenSong) is { } song)
        {
            listening = new MergeListening(merge, player, song, () => Taken);
        }

        if (merge.Choices.Count > 0)
        {
            Width = WidthFor(SystemParameters.WorkArea.Width);
            StackPanel list = new();
            foreach (MergeChoice choice in merge.Choices) list.Children.Add(RowOf(choice));
            TextBlock heading = Add(new TextBlock { Text = Both, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) }, Both);
            heading.SetResourceReference(ForegroundProperty, "Text");
            Add(new ScrollViewer { Content = list, MaxHeight = 420, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "Choices");
        }

        AddSections(Sections(merge));
        if (listening is not null)
        {
            Add(listening.Bar(), "Listen before the merge");
            Closed += (_, _) => listening.Close();
        }

        Answers(["Merge", "Cancel"], Problem);
    }

    /// <summary>The width with a comparison in it: two texts side by side, each with room for a whole line of most patterns.</summary>
    /// <param name="screen">The width of the screen without the bars of Windows.</param>
    /// <returns>The width.</returns>
    internal static double WidthFor(double screen) => Math.Clamp(screen - 60, 760, 1500);

    /// <summary>What comes along, for each file.</summary>
    /// <param name="merge">The merge.</param>
    /// <returns>The parts of the dialog; none when nothing comes along by itself.</returns>
    public static IReadOnlyList<DialogSection> Sections(ProjectMerge merge)
    {
        ArgumentNullException.ThrowIfNull(merge);
        return merge.Arrivals.Count == 0 ? []
            : [new($"Comes from {merge.Sides.From}", [.. merge.Arrivals.Select(a => new DialogLine(a.What, a.What == a.Path ? a.Change : $"{a.Change}, {a.Path}"))])];
    }

    /// <summary>Asks.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <returns>The choices for which the other branch is taken, or null.</returns>
    public IReadOnlySet<MergeChoice>? Ask(Window owner) => AskOf(owner) ? Taken : null;

    private HashSet<MergeChoice> Taken => [.. sides.Where(s => s.Value.Theirs.IsChecked == true).Select(s => s.Key)];

    private StackPanel RowOf(MergeChoice choice)
    {
        string name = choice.Key is null ? choice.Path : $"{choice.What} ({choice.Path})", from = merge.Sides.From, to = merge.Sides.To;
        RadioButton mine = Side(to, choice.Mine, name), theirs = Side(from, choice.Theirs, name);
        mine.GroupName = theirs.GroupName = FormattableString.Invariant($"side{sides.Count}");
        sides[choice] = (mine, theirs);
        mine.Checked += (_, _) => Changed();
        theirs.Checked += (_, _) => Changed();
        WrapPanel line = new();
        TextBlock what = new() { Text = name, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        what.SetResourceReference(ForegroundProperty, "Text");
        if (listening is not null) what.MinWidth = 150;
        line.Children.Add(what);
        line.Children.Add(Face(choice, mine, to, name, choice.Mine is null, theirs: false));
        line.Children.Add(Face(choice, theirs, from, name, choice.Theirs is null, theirs: true));
        if (listening is not null)
        {
            TextBlock open = NeonParts.Label($"Not chosen yet: sounds as in {to}", "Muted", 11.5);
            open.TextWrapping = TextWrapping.Wrap;
            line.Children.Add(open);
            mine.Checked += (_, _) => open.Visibility = Visibility.Collapsed;
            theirs.Checked += (_, _) => open.Visibility = Visibility.Collapsed;
        }

        Expander differs = new() { Header = "What differs", Margin = new Thickness(0, 2, 0, 0) };
        differs.SetResourceReference(ForegroundProperty, "Muted");
        AutomationProperties.SetName(differs, "What differs in " + name);
        differs.Expanded += (_, _) => differs.Content ??= new DiffView((to, choice.Mine ?? string.Empty), (from, choice.Theirs ?? string.Empty))
        {
            Height = 240,
            WrapLines = true,
        };
        StackPanel row = new() { Margin = new Thickness(0, 0, 8, 10) };
        row.Children.Add(line);
        row.Children.Add(differs);
        return row;
    }

    // a side with its Play button; hearing it does not choose it
    private FrameworkElement Face(MergeChoice choice, RadioButton side, string branch, string name, bool removed, bool theirs)
    {
        if (listening is null) return side;
        side.Margin = new Thickness(4, 0, 6, 0);
        StackPanel parts = new() { Orientation = Orientation.Horizontal };
        foreach (UIElement part in listening.Side(choice, theirs, branch, name, removed)) parts.Children.Add(part);
        parts.Children.Insert(1, side);
        Border face = new()
        {
            Child = parts,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(5, 3, 8, 3),
            Margin = new Thickness(0, 0, 10, 2),
            MinWidth = 170,
        };
        void Look()
        {
            face.SetResourceReference(Border.BorderBrushProperty, side.IsChecked == true ? "Accent" : "Line");
            face.SetResourceReference(Border.BackgroundProperty, side.IsChecked == true ? "Selection" : "Panel");
        }

        side.Checked += (_, _) => Look();
        side.Unchecked += (_, _) => Look();
        Look();
        return face;
    }

    private static RadioButton Side(string branch, string? text, string name)
    {
        string label = text is null ? branch + " (removed)" : branch;
        RadioButton side = new() { Content = label, Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center };
        side.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(side, $"{name}: {label}");
        return side;
    }

    private void Changed()
    {
        shownErrors = null;
        ClearProblem();
        listening?.Follow();
    }

    // every choice is made, and errors that only the merged song has are read before it is written
    private string? Problem()
    {
        MergeChoice? open = sides.FirstOrDefault(s => s.Value.Mine.IsChecked != true && s.Value.Theirs.IsChecked != true).Key;
        if (open is not null) return $"Choose a branch for {open.What}.";
        IReadOnlyList<string> errors = merge.NewErrors(merge.Files(Taken));
        string? found = errors.Count == 0 ? null
            : string.Join('\n', errors.Take(5)) + (errors.Count > 5 ? FormattableString.Invariant($"\nand {errors.Count - 5} more") : string.Empty) + "\nMerge again to go on with it.";
        if (found == shownErrors) return null;
        return shownErrors = found;
    }

    private static string Named(ProjectMerge merge)
    {
        ArgumentNullException.ThrowIfNull(merge);
        return $"Merge {merge.Sides.From} into {merge.Sides.To}";
    }
}
