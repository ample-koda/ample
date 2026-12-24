using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Tracker;

namespace Ample.Serendipity.Tracker;

/// <summary>Find and replace in the cells: per column what to look for and what it gets. It stays open next to the pattern.</summary>
public sealed class TrackerFindWindow : Window
{
    private static readonly string[] Columns = ["Note", "Instrument", "Volume", "Effect"];
    private readonly TrackerView view;
    private readonly TextBox[] find = new TextBox[4], replace = new TextBox[4];
    private readonly ComboBox where = new();
    private readonly TextBlock said = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12, 6, 12, 0) };

    /// <summary>Initializes a new instance of the <see cref="TrackerFindWindow"/> class.</summary>
    /// <param name="view">The workspace.</param>
    public TrackerFindWindow(TrackerView view)
    {
        this.view = view ?? throw new ArgumentNullException(nameof(view));
        Title = "Find and replace in the pattern";
        Width = 460;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetLiveSetting(said, AutomationLiveSetting.Polite);
        Grid boxes = new() { Margin = new Thickness(12, 10, 12, 0) };
        for (int c = 0; c < 3; c++) boxes.ColumnDefinitions.Add(new ColumnDefinition { Width = c == 0 ? GridLength.Auto : new GridLength(1, GridUnitType.Star) });
        void Put(UIElement e, int row, int column)
        {
            Grid.SetRow(e, row);
            Grid.SetColumn(e, column);
            boxes.Children.Add(e);
        }

        for (int r = 0; r < 5; r++) boxes.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Put(new TextBlock { Text = "Find" }, 0, 1);
        Put(new TextBlock { Text = "Gets" }, 0, 2);
        for (int i = 0; i < 4; i++)
        {
            Put(new TextBlock { Text = Columns[i], Margin = new Thickness(0, 4, 10, 4) }, i + 1, 0);
            find[i] = Box("Find " + Columns[i].ToLowerInvariant());
            replace[i] = Box("Replace " + Columns[i].ToLowerInvariant());
            Put(find[i], i + 1, 1);
            Put(replace[i], i + 1, 2);
        }

        where.Items.Add("In this pattern");
        where.Items.Add("In the whole song");
        where.Items.Add("In the selection");
        where.SelectedIndex = view.Controller.Grid.Selection is null ? 0 : 2;
        where.Margin = new Thickness(12, 8, 12, 0);
        AutomationProperties.SetName(where, "Where");
        TextBlock help = new()
        {
            Text = "Empty is anything. C-4..B-4 or 1..8 is a range. In \"Gets\": empty leaves it, a full stop empties it, +12 or -1 adds.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(12, 8, 12, 0),
        };
        help.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(12) };
        Button next = TrackerView.Tool("Find next", "Find next", "Goes to the next one behind the cursor", () => Next());
        next.IsDefault = true;
        Button close = new() { Content = "Close", IsCancel = true, Padding = new Thickness(8, 2, 8, 2) };
        close.Click += (_, _) => Close();
        buttons.Children.Add(next);
        buttons.Children.Add(TrackerView.Tool("Replace all", "Replace all", "Changes every one, as one step of Undo", () => _ = ReplaceAsync()));
        buttons.Children.Add(close);
        StackPanel root = new();
        root.Children.Add(boxes);
        root.Children.Add(where);
        root.Children.Add(help);
        root.Children.Add(said);
        root.Children.Add(buttons);
        Content = root;
        Loaded += (_, _) => find[0].Focus();
    }

    /// <summary>Gets what was found or changed last.</summary>
    public string Said => said.Text;

    /// <summary>Fills the boxes. For a command that begins with something, and for tests.</summary>
    /// <param name="what">What to find: note, instrument, volume, effect.</param>
    /// <param name="gets">What it gets.</param>
    /// <param name="place">0 this pattern, 1 the song, 2 the selection.</param>
    public void Set(IReadOnlyList<string> what, IReadOnlyList<string> gets, int place)
    {
        ArgumentNullException.ThrowIfNull(what);
        ArgumentNullException.ThrowIfNull(gets);
        for (int i = 0; i < 4; i++) (find[i].Text, replace[i].Text) = (what[i], gets[i]);
        where.SelectedIndex = place;
    }

    /// <summary>Goes to the next cell that matches, round the end.</summary>
    /// <returns>Whether there is one.</returns>
    public bool Next()
    {
        if (view.Controller.Module is not { } module || Question() is not { } question) return false;
        IReadOnlyList<(int Pattern, int Row, int Channel)> all = Matches(module, question);
        if (all.Count == 0)
        {
            said.Text = "Nothing found.";
            return false;
        }

        TrackerGridModel g = view.Controller.Grid;
        (int, int, int) now = (g.Pattern, g.Row, g.Channel);
        (int Pattern, int Row, int Channel) to = all.FirstOrDefault(m => m.CompareTo(now) > 0, all[0]);
        said.Text = $"{TrackerCells.Number(all.ToList().IndexOf(to) + 1)} of {TrackerCells.Number(all.Count)}.";
        view.GoTo(TrackerPlace.None with { Pattern = to.Pattern, Row = to.Row, Channel = to.Channel });
        Activate();   // the pattern takes the keyboard when it goes somewhere; Enter must find the next one
        return true;
    }

    /// <summary>Changes every cell that matches.</summary>
    /// <returns>Whether something changed.</returns>
    public async Task<bool> ReplaceAsync()
    {
        if (!view.Allowed() || view.Controller.Module is not { } module || Question() is not { } question) return false;
        TrackerReplace? change = TrackerFindText.Replace(replace[0].Text, replace[1].Text, replace[2].Text, replace[3].Text, module.Profile.Format, out string? problem);
        if (change is null)
        {
            said.Text = problem ?? "Say what a cell gets.";
            return false;
        }

        int count = Matches(module, question).Count;
        (TrackerSelection? selection, int? pattern) = Scope();
        bool done = count > 0 && await view.Controller.Run(new TrackerEditCommand.FindReplace(question, change, selection, pattern), $"Changed {count} cells");
        said.Text = count == 0 ? "Nothing found." : done ? $"Changed {TrackerCells.Number(count)} cells." : view.StatusText;
        return done;
    }

    private static TextBox Box(string name)
    {
        TextBox box = new() { Margin = new Thickness(0, 2, 6, 2) };
        AutomationProperties.SetName(box, name);
        return box;
    }

    private TrackerFind? Question()
    {
        TrackerFind? question = TrackerFindText.Find(find[0].Text, find[1].Text, find[2].Text, find[3].Text, out string? problem);
        if (question is null) said.Text = problem ?? "Say what to find.";
        return question;
    }

    private (TrackerSelection? Selection, int? Pattern) Scope()
    {
        TrackerGridModel g = view.Controller.Grid;
        return where.SelectedIndex switch { 1 => (null, null), 2 => (g.Range(), null), _ => (null, g.Pattern) };
    }

    private IReadOnlyList<(int Pattern, int Row, int Channel)> Matches(TrackerModule module, TrackerFind question)
    {
        (TrackerSelection? selection, int? pattern) = Scope();
        return TrackerFindText.Matches(module, question, selection, pattern);
    }
}
