using System.Text.Json.Nodes;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.Engine;

namespace Ample.Stairway.Tests;

/// <summary>The docked Templates panel (agent OS, the twin of web/app/templates.js): the built-in beats from the same catalogue as the web, the count, the project cards.</summary>
public sealed class TemplatesPanelTests
{
    [Fact]
    public void The_cards_come_from_the_catalogue_the_web_reads_with_the_count_of_all_beats()
    {
        JsonObject result = BeatsCatalog.Search(string.Empty, null, null, null, 0, 0, 0, 0, limit: TemplatesPanelModel.Page);
        IReadOnlyList<BeatCard> cards = TemplatesPanelModel.Cards(result);
        Assert.Equal(TemplatesPanelModel.Page, cards.Count);
        Assert.Equal(BeatsCatalog.Ids().Count, TemplatesPanelModel.Count(result));
        BeatCard first = cards[0];
        Assert.NotEmpty(first.Name);
        Assert.NotEmpty(first.Say);
        Assert.Matches(@"^\d+-\d+ \(\d+\)\z", first.Bpm);   // the range with the centre value
        Assert.InRange(first.Energy, 1, 5);
        Assert.InRange(first.Genres.Count, 1, 3);
        Assert.Contains(cards, c => c.Form == "loop");
        Assert.Equal($"Show more ({BeatsCatalog.Ids().Count - TemplatesPanelModel.Page})", TemplatesPanelModel.MoreText(BeatsCatalog.Ids().Count, TemplatesPanelModel.Page));
        Assert.Null(TemplatesPanelModel.MoreText(3, 3));
    }

    [Fact]
    public void The_genres_are_those_of_the_overview_and_the_count_line_says_beats_or_templates()
    {
        IReadOnlyList<string> genres = TemplatesPanelModel.Genres(BeatsCatalog.Overview());
        Assert.InRange(genres.Count, 1, 24);
        Assert.All(genres, g => Assert.True(TemplatesPanelModel.Count(BeatsCatalog.Search(null, g, null, null, 0, 0, 0, 0)) > 0, g));
        Assert.Equal("160 beats", TemplatesPanelModel.CountText(false, 160));
        Assert.Equal("1 beat", TemplatesPanelModel.CountText(false, 1));
        Assert.Equal("1 template", TemplatesPanelModel.CountText(true, 1));
        Assert.Equal("0 templates", TemplatesPanelModel.CountText(true, 0));
    }

    [Fact]
    public void A_project_template_matches_every_word_in_its_name_note_or_tags_and_is_heard_from_its_master()
    {
        ProjectTemplate groove = new("groove", "Funk groove", "Tight drums", "drums d {\n}\nmaster m {\n}\n", [], "templates/groove.json", ["funk", "Live"]);
        ProjectTemplate pad = new("pad", "Pad", "Soft", "synth a {\n}\nsynth b {\n}\n", [], "templates/pad.json");
        Assert.Equal(["groove"], TemplatesPanelModel.Matching([groove, pad], "funk live").Select(t => t.Id));
        Assert.Equal(["groove"], TemplatesPanelModel.Matching([groove, pad], "TIGHT").Select(t => t.Id));
        Assert.Equal(2, TemplatesPanelModel.Matching([groove, pad], "  ").Count);
        Assert.Equal(2, TemplatesPanelModel.BlockCount(groove.Source));
        Assert.Equal(["m"], TemplatesPanelModel.Endpoints(groove.Source));   // the master only
        Assert.Equal(["a", "b"], TemplatesPanelModel.Endpoints(pad.Source));   // no master: every block
    }

    [Fact]
    public void A_template_file_gives_its_tags()
    {
        (string? id, string? json, _) = ProjectTemplates.Make("Funk groove", "Tight", ["funk", " live ", ""], "drums d {\n}\n");
        ProjectTemplate? read = TemplateInsert.Read(json, ProjectTemplates.PathOf(id!));
        Assert.NotNull(read);
        Assert.Equal(["funk", "live"], read.Tags);
    }

    [Fact]
    public void The_panel_shows_the_built_in_beats_and_switches_to_the_project_without_a_song()
    {
        RunSta(() =>
        {
            TemplatesPanel panel = new();
            panel.Show(null);
            panel.SetSource(false);
            Assert.Equal(TemplatesPanelModel.CountText(false, BeatsCatalog.Ids().Count), panel.CountText);
            Assert.Equal(TemplatesPanelModel.Page, panel.CardNames.Count);
            Assert.False(panel.ShowsProject);
            panel.SetSource(true);
            Assert.True(panel.ShowsProject);
            Assert.Equal("0 templates", panel.CountText);
            Button save = Find<Button>(panel).Single(b => AutomationProperties.GetName(b) == "Save selection as template");
            Assert.False(save.IsEnabled);   // nothing is chosen on a board
        });
    }

    [Fact]
    public void The_suggestions_say_what_the_song_lacks_as_the_web_does()
    {
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(FindRoot()).LoadSpecData();
        Ample.Language.AmpleDocument Parse(string text) => Ample.Language.Parser.Parse(text, spec, new Ample.Language.ParseOptions { RequireProjectLine = false });
        Assert.Equal(["drums"], TemplatesPanelModel.Suggestions(Parse("synth lead {\n}\n")).Select(s => s.Id));
        Assert.Equal(["harmony"], TemplatesPanelModel.Suggestions(Parse("drums beat {\n}\nmaster out {\n}\n")).Select(s => s.Id));
        IReadOnlyList<TemplateSuggestion> chords = TemplatesPanelModel.Suggestions(Parse("drums beat {\n}\nmidi-clip keys {\n  chords \"C G Am F\"\n}\n"));
        Assert.Equal(["bass"], chords.Select(s => s.Id));
        Assert.Equal("groove-set", chords[0].Kind);
        Assert.True(TemplatesPanelModel.Count(BeatsCatalog.Search(null, null, null, "drum-groove", 0, 0, 0, 0)) > 0);   // the kind the catalogue knows
        Assert.Empty(TemplatesPanelModel.Suggestions(null));
    }


    private static string FindRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !System.IO.Directory.Exists(System.IO.Path.Combine(dir, "spec"))) dir = System.IO.Path.GetDirectoryName(dir);
        return dir ?? throw new System.IO.DirectoryNotFoundException("spec");
    }
    private static IEnumerable<T> Find<T>(System.Windows.DependencyObject root)
        where T : System.Windows.DependencyObject
    {
        foreach (object child in System.Windows.LogicalTreeHelper.GetChildren(root))
        {
            if (child is not System.Windows.DependencyObject d) continue;
            if (d is T hit) yield return hit;
            foreach (T inner in Find<T>(d)) yield return inner;
        }
    }

    private static void RunSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
