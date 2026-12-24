using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// Templates and beats (plan/native-studio-gaps.md I10, the web's Templates tab, <c>beat-wizard.js</c> and <c>project-templates.js</c>): the beats of the built-in catalogue
/// (search, what the catalogue says, whether it fits the tempo, the kit its voices go to, name, place, bars, swing and humanize; Add makes one drums block) and the
/// templates of the project (settings, the bar it starts at; Insert puts its blocks in under free names). Each is one change of the song.
/// </summary>
public sealed class TemplatesWindow : Window
{
    private readonly SongDocument song;
    private readonly ListBox beats = new() { MinHeight = 200 };
    private readonly StackPanel wizard = new() { Margin = new Thickness(10, 0, 0, 0) };
    private readonly ListBox templates = new() { MinHeight = 200 };
    private readonly StackPanel templateForm = new() { Margin = new Thickness(10, 0, 0, 0) };
    private readonly TextBox search = new() { MinWidth = 220, Margin = new Thickness(0, 0, 6, 0) };

    /// <summary>Initializes a new instance of the <see cref="TemplatesWindow"/> class.</summary>
    /// <param name="song">The song.</param>
    /// <param name="beatId">A beat to show alone (a card of the Templates panel was opened), or null for the whole window.</param>
    /// <param name="template">A project template to show alone, or null.</param>
    public TemplatesWindow(SongDocument song, string? beatId = null, ProjectTemplate? template = null)
    {
        this.song = song ?? throw new ArgumentNullException(nameof(song));
        Title = "Templates and beats";
        Width = 900;
        Height = 620;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(search, "Search beats");
        search.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter) Search();
        };
        Button find = new() { Content = "Search", Padding = new Thickness(8, 1, 8, 1) };
        AutomationProperties.SetName(find, "Search");
        find.Click += (_, _) => Search();
        if (beatId is not null || template is not null)
        {
            // one card of the Templates panel: only its form (the web opens the beat wizard or the insert dialog the same way)
            Title = template is null ? "Add a beat" : "Insert the template " + template.Name;
            Width = 460;
            if (template is null) Height = 560;
            else SizeToContent = SizeToContent.Height;   // a template has as many fields as it has settings
            MaxHeight = 620;
            StackPanel form = template is null ? wizard : templateForm;
            form.Margin = new Thickness(12);
            Content = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
            Loaded += (_, _) =>
            {
                if (template is not null) ShowTemplate(new TemplateItem(template));
                else ShowBeat(new BeatItem(beatId!, string.Empty, string.Empty));
            };
            return;
        }

        WrapPanel top = new() { Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(search);
        top.Children.Add(find);
        AutomationProperties.SetName(beats, "Beats");
        beats.SelectionChanged += (_, _) => ShowBeat(beats.SelectedItem as BeatItem);
        Grid beatGrid = Columns(beats, new ScrollViewer { Content = wizard, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        DockPanel beatTab = new() { Margin = new Thickness(10) };
        DockPanel.SetDock(top, Dock.Top);
        beatTab.Children.Add(top);
        beatTab.Children.Add(beatGrid);
        AutomationProperties.SetName(templates, "Project templates");
        templates.SelectionChanged += (_, _) => ShowTemplate(templates.SelectedItem as TemplateItem);
        Grid templateGrid = Columns(templates, new ScrollViewer { Content = templateForm, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        templateGrid.Margin = new Thickness(10);
        TabControl tabs = new();
        tabs.Items.Add(new TabItem { Header = "Beats", Content = beatTab });
        tabs.Items.Add(new TabItem { Header = "Project templates", Content = templateGrid });
        Content = tabs;
        Loaded += (_, _) =>
        {
            Search();
            templates.ItemsSource = song.ProjectTemplatesList().Select(t => new TemplateItem(t)).ToList();
        };
    }

    private static Grid Columns(UIElement left, UIElement right)
    {
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);
        return grid;
    }

    private void Search()
    {
        JsonObject result = BeatsCatalog.Search(search.Text.Trim(), null, null, null, 0, 0, 0, 0, limit: 40);
        beats.ItemsSource = (result["beats"] as JsonArray ?? []).OfType<JsonObject>()
            .Select(b => new BeatItem(Str(b, "id"), Str(b, "name"), Str(b, "say")))
            .Where(b => b.Id.Length > 0)
            .ToList();
    }

    private void ShowBeat(BeatItem? item)
    {
        wizard.Children.Clear();
        if (item is null || BeatsCatalog.Get(item.Id) is not { } beat) return;
        double tempo = song.Parsed?.Project?.Tempo ?? 100;
        JsonObject? range = beat["tempo"] as JsonObject;
        double min = Num(range, "min"), max = Num(range, "max");
        IReadOnlyList<BeatVoice> voices = BeatModel.ParseGrid(beat["drums"] is JsonObject d ? Str(d, "grid") : string.Empty);
        IReadOnlyList<BeatVoice> fill = BeatModel.FillGridOf(beat["drums"] is JsonObject f ? Str(f, "fill") : string.Empty);
        wizard.Children.Add(new TextBlock { Text = Str(beat, "name"), FontWeight = FontWeights.Bold, FontSize = 14 });
        wizard.Children.Add(new TextBlock { Text = Str(beat, "say"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
        wizard.Children.Add(new TextBlock { Text = BeatModel.TempoFit(tempo, min, max).Text, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
        wizard.Children.Add(new TextBlock { Text = "Voices: " + string.Join(", ", voices.Select(v => v.Voice)), Opacity = 0.8, Margin = new Thickness(0, 4, 0, 4) });
        string Free(string baseName)
        {
            HashSet<string> taken = new(song.Parsed?.Blocks.Select(b => b.Name) ?? [], StringComparer.Ordinal);
            if (!taken.Contains(baseName)) return baseName;
            for (int i = 2; ; i++)
            {
                if (!taken.Contains(baseName + "-" + i.ToString(CultureInfo.InvariantCulture))) return baseName + "-" + i.ToString(CultureInfo.InvariantCulture);
            }
        }

        int bars = Str(beat, "form") == "loop" || Num(beat, "bars") <= 0 ? 8 : (int)Num(beat, "bars");
        int swing = (int)Math.Round(Num(beat["feel"] as JsonObject, "swing") * 100);
        TextBox name = Field(wizard, "Name", Free(BeatModel.BlockNameOf(Str(beat, "id"))));
        TextBox bar = Field(wizard, "First bar", "1");
        TextBox length = Field(wizard, "Bars", bars.ToString(CultureInfo.InvariantCulture));
        TextBox kit = Field(wizard, "Kit (a sample folder; empty: the built-in sound)", string.Empty);
        TextBox swingBox = Field(wizard, "Swing %", swing.ToString(CultureInfo.InvariantCulture));
        TextBox humanize = Field(wizard, "Humanize %", "0");
        TextBlock note = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.85, Margin = new Thickness(0, 4, 0, 0) };
        Button add = new() { Content = "Add to the song", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(add, "Add the beat");
        add.Click += (_, _) =>
        {
            DrumKit drumKit = DrumKitVoices.Of(song.ProjectRoot, kit.Text);
            IEnumerable<string> kitVoices = drumKit.BuiltIn ? StepPatterns.BuiltInVoices : drumKit.Voices;
            IReadOnlyDictionary<string, string?> map = BeatModel.MapVoices(voices.Concat(fill).Select(v => v.Voice).Distinct(), kitVoices);
            (string grid, IReadOnlyList<string> skipped) = BeatModel.GridOnKit(voices, map);
            (string fillGrid, _) = BeatModel.GridOnKit(fill, map);
            string block = SequenceEdits.IsName(name.Text.Trim()) ? name.Text.Trim() : Free(BeatModel.BlockNameOf(Str(beat, "id")));
            string source = BeatModel.DrumsSource(
                block, kit.Text.Trim().Trim('"'), grid, fillGrid, Whole(bar.Text, 1), Whole(length.Text, bars), Whole(swingBox.Text, swing), Whole(humanize.Text, 0));
            song.AddSource(source, $"Added the beat {Str(beat, "name")} as {block}.");
            note.Text = skipped.Count > 0 ? "The kit has nothing for: " + string.Join(", ", skipped) + " (left out)." : "Added. Connect it to a mixer input to hear it in the song.";
        };
        wizard.Children.Add(add);
        wizard.Children.Add(note);
    }

    private void ShowTemplate(TemplateItem? item)
    {
        templateForm.Children.Clear();
        if (item is null) return;
        ProjectTemplate t = item.Template;
        templateForm.Children.Add(new TextBlock { Text = t.Name, FontWeight = FontWeights.SemiBold, FontSize = 14 });
        if (t.Say.Length > 0) templateForm.Children.Add(new TextBlock { Text = t.Say, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 4) });
        int first = TemplateEdits.FirstBar(t.Source);
        TextBox at = Field(templateForm, "Starts at bar", first.ToString(CultureInfo.InvariantCulture));
        Dictionary<string, Func<string>> chosen = new(StringComparer.Ordinal);
        foreach (TemplateSetting s in t.Settings) chosen[s.Name] = s.IsSwitch ? Switch(templateForm, s) : Typed(Field(templateForm, s.Label, s.Default));
        Button insert = new() { Content = "Insert into the song", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        AutomationProperties.SetName(insert, "Insert the template");
        insert.Click += (_, _) => song.InsertTemplate(t, chosen.ToDictionary(c => c.Key, c => c.Value(), StringComparer.Ordinal), Whole(at.Text, first), () => AskMaster(this));
        templateForm.Children.Add(insert);
    }

    /// <summary>The answers about the master of a template in a song that has one: linking comes first and is what Enter chooses, the last one changes nothing.</summary>
    internal static readonly IReadOnlyList<string> MasterAnswers = ["Link to the master of the song", "Add its own master", "Cancel"];

    /// <summary>What an answer of <see cref="MasterAnswers"/> means.</summary>
    /// <param name="answer">Its index.</param>
    /// <returns>What happens with the master, or null for Cancel.</returns>
    internal static TemplateMaster? MasterOf(int answer) => answer switch
    {
        0 => TemplateMaster.Link,
        1 => TemplateMaster.Add,
        _ => null,
    };

    internal const string MasterTitle = "This template has a master";

    internal const string MasterQuestion =
        "The song already has a master. Link the template to it (the sound of the template goes into the master of the song), or add its master as well?";

    private static TemplateMaster? AskMaster(Window owner) => MasterOf(ChoiceDialog.Ask(owner, MasterTitle, MasterQuestion, MasterAnswers));

    private static Func<string> Typed(TextBox box) => () => box.Text;

    // on or off, as the switch of the web's insert window
    private static Func<string> Switch(Panel host, TemplateSetting setting)
    {
        CheckBox box = new() { Content = setting.Label, IsChecked = setting.OnByDefault, Margin = new Thickness(0, 6, 0, 1), HorizontalAlignment = HorizontalAlignment.Left };
        box.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(box, setting.Label);
        host.Children.Add(box);
        return () => box.IsChecked == true ? "on" : "off";
    }

    private static TextBox Field(Panel host, string label, string value)
    {
        host.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 4, 0, 1), Opacity = 0.85 });
        TextBox box = new() { Text = value, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, MinWidth = 200 };
        AutomationProperties.SetName(box, label);
        host.Children.Add(box);
        return box;
    }

    private static int Whole(string? typed, int fallback) =>
        int.TryParse((typed ?? string.Empty).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, 0, 9999) : fallback;

    private static string Str(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue(out string? s) ? s : string.Empty;

    private static double Num(JsonObject? o, string key) => o?[key] is JsonValue v && v.TryGetValue(out double d) ? d : 0;

    private sealed record BeatItem(string Id, string Name, string Say)
    {
        public override string ToString() => Name.Length > 0 ? Name : Id;
    }

    private sealed record TemplateItem(ProjectTemplate Template)
    {
        public override string ToString() => Template.Name;
    }
}
