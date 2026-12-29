using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The Templates panel, docked beside the Project panel (the twin of the web's Templates tab, <c>web/app/templates.js</c>, the side panel with the sparkle icon). Two
/// sources: Built-in (the beats of the catalogue, read from the same <see cref="BeatsCatalog"/> the server gives the web, with a search, the genre filter and "fits the
/// tempo") and Project (the templates saved in the project, with their block count, tags, Listen and a remove x). "Save selection as template..." saves the blocks
/// chosen on the board. A double click (or Enter) on a card opens it: a beat in the beat form, a template in the insert form (<see cref="TemplatesWindow"/>); both
/// add to the song as one change that Undo takes back.
/// </summary>
public sealed class TemplatesPanel : DockPanel
{
    private readonly Button builtIn;
    private readonly Button project;
    private readonly FindField search;
    private readonly ComboBox genre = new() { MinWidth = 120, Margin = new Thickness(0, 0, 8, 0) };
    private readonly CheckBox tempo = new() { Content = " fits the tempo", VerticalAlignment = VerticalAlignment.Center };
    private readonly WrapPanel filters = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly WrapPanel suggest = new() { Margin = new Thickness(0, 0, 0, 6) };
    private string suggestion = string.Empty;
    private string? kind;
    private readonly Button save;
    private readonly TextBlock count;
    private readonly ListBox list = new() { BorderThickness = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Stretch };
    private readonly Button more;
    private readonly List<BeatCard> beats = [];
    private List<ProjectTemplate> templates = [];
    private SongDocument? song;
    private string text = string.Empty;
    private int total;
    private bool genresRead;

    /// <summary>Initializes a new instance of the <see cref="TemplatesPanel"/> class.</summary>
    public TemplatesPanel()
    {
        SetResourceReference(BackgroundProperty, "Panel");
        AutomationProperties.SetName(this, "Templates");
        StackPanel bar = new() { Margin = new Thickness(8, 8, 8, 4) };
        builtIn = NeonParts.Small("Built-in", "Built-in", "The beats that come with AMPLE");
        project = NeonParts.Small("Project", "Project", "The templates saved in this project");
        builtIn.Click += (_, _) => SetSource(false);
        project.Click += (_, _) => SetSource(true);
        StackPanel source = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
        source.Children.Add(builtIn);
        source.Children.Add(project);
        bar.Children.Add(source);
        bar.Children.Add(NeonParts.SearchBox("Search..", "Search templates", typed =>
        {
            text = typed;
            Reload();
        }, out search));
        AutomationProperties.SetName(genre, "Genre");
        genre.Items.Add("All genres");
        genre.SelectedIndex = 0;
        genre.SelectionChanged += (_, _) => LoadBeats(append: false);
        AutomationProperties.SetName(tempo, "fits the tempo");
        tempo.ToolTip = "Only beats that fit the tempo of the song (also half and double time)";
        tempo.SetResourceReference(Control.ForegroundProperty, "Text");
        tempo.Click += (_, _) => LoadBeats(append: false);
        filters.Children.Add(genre);
        filters.Children.Add(tempo);
        bar.Children.Add(filters);
        AutomationProperties.SetName(suggest, "Suggestions");
        bar.Children.Add(suggest);
        save = NeonParts.Small("Save selection as template…", "Save selection as template", "Select some blocks on the board first");
        save.HorizontalAlignment = HorizontalAlignment.Left;
        save.IsEnabled = false;
        save.Click += (_, _) => song?.RunEditorCommand("board-save-template");
        bar.Children.Add(save);
        count = NeonParts.Label(string.Empty, "Muted", 11);
        count.Margin = new Thickness(0, 6, 0, 0);
        AutomationProperties.SetName(count, "Template count");
        bar.Children.Add(count);
        SetDock(bar, Dock.Top);
        Children.Add(bar);
        more = NeonParts.Small(string.Empty, "Show more", "The next beats");
        more.Margin = new Thickness(8, 4, 8, 8);
        more.HorizontalAlignment = HorizontalAlignment.Left;
        more.Visibility = Visibility.Collapsed;
        more.Click += (_, _) => LoadBeats(append: true);
        SetDock(more, Dock.Bottom);
        Children.Add(more);
        list.SetResourceReference(Control.BackgroundProperty, "Panel");
        AutomationProperties.SetName(list, "Templates list");
        ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        list.KeyDown += (_, e) =>
        {
            if (e.Key != Key.Enter || list.SelectedItem is not ListBoxItem { Tag: { } chosen }) return;
            Open(chosen);
            e.Handled = true;
        };
        Children.Add(list);
        IsVisibleChanged += (_, _) =>
        {
            if (IsVisible) Reload();
        };
        Paint();
    }

    /// <summary>What a project card dragged onto the board carries (in the Toolbox's drag format): this prefix and the project path of the template, which the drop looks up
    /// among the listed templates (it is never used as a path itself).</summary>
    public const string DragPrefix = "project-template:";

    /// <summary>What a drag of a built-in beat card carries in front of the beat id (a drop on the board opens the beat form).</summary>
    public const string BeatDragPrefix = "beat-template:";

    /// <summary>Gets or sets what Listen does: builds one block of a template (its settings at their defaults) and plays it; nothing is added to the song.</summary>
    public Func<ProjectTemplate, string, Task>? Listen { get; set; }

    /// <summary>Gets the song the panel belongs to.</summary>
    public SongDocument? Song => song;

    /// <summary>Gets a value indicating whether the project templates are shown (else the built-in beats).</summary>
    public bool ShowsProject { get; private set; }

    /// <summary>Gets the count line ("160 beats").</summary>
    public string CountText => count.Text;

    /// <summary>Gets the names of the cards that are shown.</summary>
    public IReadOnlyList<string> CardNames => [.. list.Items.OfType<ListBoxItem>().Select(AutomationProperties.GetName)];

    /// <summary>Follows the song that is shown (null when none is): its tempo, its board selection and its templates.</summary>
    /// <param name="next">The song.</param>
    public void Show(SongDocument? next)
    {
        if (ReferenceEquals(song, next)) return;
        if (song is not null)
        {
            song.SelectionChanged -= SelectionMoved;
            song.ProjectTemplatesChanged -= TemplatesMoved;
            song.Checked -= SongChecked;
        }

        song = next;
        if (song is not null)
        {
            song.SelectionChanged += SelectionMoved;
            song.ProjectTemplatesChanged += TemplatesMoved;
            song.Checked += SongChecked;
        }

        if (IsVisible || ShowsProject) Reload();
        else Paint();
    }

    /// <summary>Shows the built-in beats or the project templates (the two buttons at the top).</summary>
    /// <param name="projectTemplates">True for the project templates.</param>
    public void SetSource(bool projectTemplates)
    {
        ShowsProject = projectTemplates;
        text = string.Empty;
        search.Text = string.Empty;
        Reload();
    }

    private void SongChecked(IReadOnlyList<Ample.Language.Diagnostic> _) => PaintSuggestions();   // what the song lacks may have changed

    private void SelectionMoved(string? _) => save.IsEnabled = song?.ChosenBlocks.Count > 0;

    private void TemplatesMoved()
    {
        if (ShowsProject) Reload();
    }

    private void Reload()
    {
        if (ShowsProject) LoadProject();
        else LoadBeats(append: false);
    }

    private void LoadBeats(bool append)
    {
        if (ShowsProject) return;
        if (!genresRead)
        {
            genresRead = true;
            foreach (string g in TemplatesPanelModel.Genres(BeatsCatalog.Overview())) genre.Items.Add(g);
        }

        if (!append) beats.Clear();
        string? chosen = genre.SelectedIndex > 0 ? genre.SelectedItem as string : null;
        double bpm = tempo.IsChecked == true ? song?.Parsed?.Project?.Tempo ?? 0 : 0;
        JsonObject result = BeatsCatalog.Search(text, chosen, null, kind, bpm, 0, 0, 0, limit: TemplatesPanelModel.Page, offset: beats.Count);
        beats.AddRange(TemplatesPanelModel.Cards(result));
        total = TemplatesPanelModel.Count(result);
        Paint();
    }

    private void LoadProject()
    {
        IReadOnlyList<ProjectTemplate> all = song?.ProjectTemplatesList() ?? [];
        templates = [.. TemplatesPanelModel.Matching(all, text)];
        total = templates.Count;
        Paint(all.Count);
    }

    private void Paint(int projectTotal = 0)
    {
        Paint(builtIn, !ShowsProject);
        Paint(project, ShowsProject);
        filters.Visibility = ShowsProject ? Visibility.Collapsed : Visibility.Visible;
        list.Items.Clear();
        if (ShowsProject)
        {
            foreach (ProjectTemplate t in templates) list.Items.Add(Draggable(Item(t.Name, ProjectCard(t), t), DragPrefix + t.Path));
        }
        else
        {
            foreach (BeatCard b in beats) list.Items.Add(Draggable(Item(b.Name, BeatCardView(b), b), BeatDragPrefix + b.Id));
        }

        if (list.Items.Count == 0)
        {
            string empty = !ShowsProject ? "No template matches. Clear the search or the filters."
                : song is null ? "No song open"
                : projectTotal > 0 ? "No template matches the search."
                : "No templates in this project yet. Select some blocks and press \"Save selection as template\".";
            TextBlock note = NeonParts.Label(empty, "Muted", 11.5);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(4, 6, 4, 6);
            list.Items.Add(new ListBoxItem { Content = note, Focusable = false, IsHitTestVisible = false });
        }

        string? next = ShowsProject ? null : TemplatesPanelModel.MoreText(total, beats.Count);
        more.Content = next ?? string.Empty;
        more.Visibility = next is null ? Visibility.Collapsed : Visibility.Visible;
        count.Text = TemplatesPanelModel.CountText(ShowsProject, total);
        PaintSuggestions();
        save.IsEnabled = song?.ChosenBlocks.Count > 0;
    }

    /// <summary>Gets the titles of the suggestion buttons that are shown.</summary>
    public IReadOnlyList<string> SuggestionTitles => [.. suggest.Children.OfType<Button>().Select(AutomationProperties.GetName)];

    // what the song lacks: a button per suggestion; a click asks the catalogue for that kind at the song's tempo, a second click lets go of it (the web's paintSuggestions)
    private void PaintSuggestions()
    {
        suggest.Children.Clear();
        IReadOnlyList<TemplateSuggestion> all = ShowsProject ? [] : TemplatesPanelModel.Suggestions(song?.Parsed);
        suggest.Visibility = all.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (TemplateSuggestion s in all)
        {
            bool on = suggestion == s.Id;
            StackPanel content = new();
            content.Children.Add(NeonParts.Label(s.Title, "Text", 11.5, bold: true));
            TextBlock why = NeonParts.Label(s.Why, "Muted", 10.5);
            why.TextWrapping = TextWrapping.Wrap;
            content.Children.Add(why);
            Button button = new() { Content = content, Padding = new Thickness(6, 3, 6, 3), Margin = new Thickness(0, 0, 6, 4), ToolTip = s.Why };
            button.HorizontalContentAlignment = HorizontalAlignment.Left;
            AutomationProperties.SetName(button, s.Title);
            AutomationProperties.SetItemStatus(button, on ? "on" : "off");
            Paint(button, on);
            button.Click += (_, _) =>
            {
                suggestion = on ? string.Empty : s.Id;
                kind = on ? null : s.Kind;
                tempo.IsChecked = !on;
                LoadBeats(append: false);
            };
            suggest.Children.Add(button);
        }
    }

    private static void Paint(Button button, bool on)
    {
        button.SetResourceReference(Control.BackgroundProperty, on ? "Selection" : "Field");
        button.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        AutomationProperties.SetItemStatus(button, on ? "on" : "off");
    }

    private ListBoxItem Item(string name, FrameworkElement card, object what)
    {
        ListBoxItem item = new() { Content = card, Tag = what, Padding = new Thickness(0), Margin = new Thickness(6, 3, 6, 3) };
        AutomationProperties.SetName(item, name);
        item.MouseDoubleClick += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && FindButton(d) is not null) return;   // a button of the card (Listen, x) is not an open
            Open(what);
            e.Handled = true;
        };
        ListMenu.Attach(item, _ => MenuFor(what));
        return item;
    }

    // the menu of a card: what its double click and its x do
    internal IReadOnlyList<ListMenuLine> MenuFor(object what)
    {
        List<ListMenuLine> lines = [new("Add to the song...", () => Open(what), song is { IsReadOnly: false })];
        if (what is ProjectTemplate own) lines.Add(new("Delete...", async () => await DeleteAsync(own), song is not null));
        return lines;
    }

    private async Task DeleteAsync(ProjectTemplate t)
    {
        if (song is not { } owner || Window.GetWindow(this) is not { } window) return;
        string ask = $"{t.Name} is removed from the templates folder of this project (AMPLE Redux keeps the file).";
        if (ChoiceDialog.Ask(window, "Delete the template?", ask, ["Delete", "Cancel"]) != 0) return;
        if (!await owner.DeleteProjectTemplateAsync(t)) LoadProject();   // the list is read again either way (a deleted one says so through its event)
    }

    // a press on a card (project or built-in beat) that moves further than the system drag distance drags it onto the board (as the web does)
    private static ListBoxItem Draggable(ListBoxItem item, string key)
    {
        Point? pressed = null;
        item.PreviewMouseLeftButtonDown += (_, e) => pressed = e.OriginalSource is DependencyObject d && FindButton(d) is not null ? null : e.GetPosition(item);
        item.PreviewMouseMove += (_, e) =>
        {
            if (e.LeftButton != MouseButtonState.Pressed || pressed is not { } from) return;
            Point now = e.GetPosition(item);
            if (Math.Abs(now.X - from.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(now.Y - from.Y) < SystemParameters.MinimumVerticalDragDistance) return;
            pressed = null;
            DragDrop.DoDragDrop(item, new DataObject(ToolboxPanel.DragFormat, key), DragDropEffects.Copy);
        };
        item.PreviewMouseLeftButtonUp += (_, _) => pressed = null;
        return item;
    }

    /// <summary>A project card was dropped on the board of a song: the same insert form as a double click opens (the settings and the bar).</summary>
    /// <param name="doc">The song.</param>
    /// <param name="key">What the drop carries.</param>
    /// <param name="owner">The window that owns the form.</param>
    /// <returns>True when it was a project card (also when the template is gone).</returns>
    public static bool Dropped(SongDocument doc, string key, Window owner)
    {
        ArgumentNullException.ThrowIfNull(doc);
        if (key is null) return false;
        if (key.StartsWith(BeatDragPrefix, StringComparison.Ordinal))
        {
            new TemplatesWindow(doc, beatId: key[BeatDragPrefix.Length..]) { Owner = owner }.Show();
            return true;
        }

        if (!key.StartsWith(DragPrefix, StringComparison.Ordinal)) return false;
        string path = key[DragPrefix.Length..];
        if (doc.ProjectTemplatesList().FirstOrDefault(t => t.Path == path) is { } template)
        {
            new TemplatesWindow(doc, template: template) { Owner = owner }.Show();
        }

        return true;
    }

    private static Button? FindButton(DependencyObject? d)
    {
        for (; d is not null and not ListBoxItem; d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is Button b) return b;
        }

        return null;
    }

    private void Open(object what)
    {
        if (song is null) return;
        TemplatesWindow window = what switch
        {
            BeatCard beat => new TemplatesWindow(song, beatId: beat.Id),
            ProjectTemplate template => new TemplatesWindow(song, template: template),
            _ => throw new ArgumentOutOfRangeException(nameof(what)),
        };
        window.Owner = Window.GetWindow(this);
        window.Show();
    }

    private static Border Card(UIElement content)
    {
        Border card = new() { CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(1), Padding = new Thickness(8, 6, 8, 6), Child = content };
        card.SetResourceReference(Border.BackgroundProperty, "Back");
        card.SetResourceReference(Border.BorderBrushProperty, "Line");
        return card;
    }

    private static Border BeatCardView(BeatCard beat)
    {
        StackPanel body = new();
        DockPanel head = new();
        TextBlock form = NeonParts.Label(beat.Form, "Muted", 10.5);
        SetDock(form, Dock.Right);
        head.Children.Add(form);
        head.Children.Add(NeonParts.Label(beat.Name, "Text", 12.5, bold: true));
        body.Children.Add(head);
        TextBlock say = NeonParts.Label(beat.Say, "Muted", 11.5);
        say.FontFamily = new FontFamily("Consolas, Cascadia Mono, Courier New");
        say.Margin = new Thickness(0, 3, 0, 3);
        say.ToolTip = beat.Say;
        body.Children.Add(say);
        WrapPanel meta = new();
        meta.Children.Add(NeonParts.Label(beat.Bpm + " bpm", "Text", 11));
        meta.Children.Add(NeonParts.Dots(beat.Energy));
        foreach (string g in beat.Genres) meta.Children.Add(NeonParts.Chip(g));
        body.Children.Add(meta);
        if (beat.TempoMatch.Length > 0)
        {
            TextBlock match = NeonParts.Label(beat.TempoMatch, "Accent", 10.5);
            match.TextWrapping = TextWrapping.Wrap;
            body.Children.Add(match);
        }

        Border card = Card(body);
        card.ToolTip = "Double-click to add it to the song";
        KodaTargets.SetItem(card, () => KodaItems.Template(beat.Name, $"a beat, {beat.Form}, {beat.Bpm} bpm"));
        return card;
    }

    private Border ProjectCard(ProjectTemplate t)
    {
        StackPanel body = new();
        DockPanel head = new();
        Button remove = NeonParts.Small("×", "Delete the template " + t.Name, "Delete the template " + t.Name);
        remove.Padding = new Thickness(5, 0, 5, 0);
        remove.Margin = new Thickness(4, 0, 0, 0);
        remove.Click += async (_, e) =>
        {
            e.Handled = true;
            await DeleteAsync(t);
        };
        SetDock(remove, Dock.Right);
        head.Children.Add(remove);
        head.Children.Add(NeonParts.Label(t.Name, "Text", 12.5, bold: true));
        body.Children.Add(head);
        if (t.Say.Length > 0)
        {
            TextBlock say = NeonParts.Label(t.Say, "Muted", 11.5);
            say.Margin = new Thickness(0, 3, 0, 3);
            body.Children.Add(say);
        }

        WrapPanel meta = new();
        meta.Children.Add(NeonParts.Label($"{TemplatesPanelModel.BlockCount(t.Source)} block(s)", "Text", 11));
        meta.Children.Add(new Border { Width = 6 });
        foreach (string tag in t.Tags ?? []) meta.Children.Add(NeonParts.Chip(tag));
        body.Children.Add(meta);
        if (ListenRow(t) is { } listen) body.Children.Add(listen);
        Border card = Card(body);
        card.ToolTip = "Double-click to add it to the song";
        KodaTargets.SetItem(card, () => KodaItems.Template(t.Name, t.Say, project: true));
        return card;
    }

    // ▶ Listen (builds the template as a draft and plays it); with several blocks to hear, ‹ › picks which one
    private StackPanel? ListenRow(ProjectTemplate t)
    {
        IReadOnlyList<string> ends = TemplatesPanelModel.Endpoints(t.Source);
        if (ends.Count == 0) return null;
        int at = 0;
        bool busy = false;
        StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
        Button play = NeonParts.Small("▶ Listen", "Listen to " + t.Name, "Hear this template (the settings at their defaults); nothing is added to the song");
        TextBlock label = NeonParts.Label(ends[0], "Muted", 11);
        label.Margin = new Thickness(4, 0, 4, 0);
        Button Step(int by)
        {
            Button step = NeonParts.Small(by < 0 ? "‹" : "›", by < 0 ? "Previous block to hear" : "Next block to hear", by < 0 ? "The previous block" : "The next block");
            step.Padding = new Thickness(5, 0, 5, 0);
            step.Click += (_, e) =>
            {
                e.Handled = true;
                at = (at + by + ends.Count) % ends.Count;
                label.Text = ends[at];
            };
            return step;
        }

        play.Click += async (_, e) =>
        {
            e.Handled = true;
            if (busy || Listen is not { } listen) return;
            busy = true;
            play.Content = "Building…";
            play.IsEnabled = false;
            try
            {
                await listen(t, ends[at]);
            }
            finally
            {
                busy = false;
                play.Content = "▶ Listen";
                play.IsEnabled = true;
            }
        };
        row.Children.Add(play);
        if (ends.Count > 1)
        {
            row.Children.Add(Step(-1));
            row.Children.Add(label);
            row.Children.Add(Step(1));
        }

        return row;
    }
}
