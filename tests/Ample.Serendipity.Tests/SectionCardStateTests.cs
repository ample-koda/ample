using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The section cards of the Properties panel keep two rules of the rows they replaced: an option with no effect with the other options is greyed
/// (<see cref="SectionRow.Enabled"/>), and a band the song leaves flat starts closed (<see cref="SectionGroup.Absent"/>) and is open once it is written.
/// </summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class SectionCardStateTests
{
    private static readonly SpecData Spec = LoadSpec();

    // band 1 is a low shelf (its slope has no effect), band 3 is written flat, bands 7 and 8 are not written at all
    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\npeq eq2 {\n  band3_hz 900 Hz\n  band3_gain 3 dB\n"
        + "  band 1 { slope 24 }\n  band 8 { hz 1000 Hz }\n}\n";

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static IEnumerable<FrameworkElement> Named(DependencyObject root, string name)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is not FrameworkElement e) continue;
            if (AutomationProperties.GetName(e) == name) yield return e;
            foreach (FrameworkElement inner in Named(e, name)) yield return inner;
        }
    }

    private static void Run(Action check)
    {
        Exception? failed = null;
        WpfThread.Run(() => { try { check(); } catch (Exception ex) { failed = ex; } });
        Assert.Null(failed);
    }

    private static PropertiesPanel Panel()
    {
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", "sections");
        BlockNode node = Parser.Parse(Song, Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == "eq2");
        PropertiesPanel panel = new() { SectionsOverride = node, Width = 760 };
        panel.Show(node, Spec, null);
        panel.Measure(new Size(760, 4000));
        panel.Arrange(new Rect(0, 0, 760, panel.DesiredSize.Height));
        return panel;
    }

    [Fact]
    public void An_option_with_no_effect_is_greyed_and_one_with_an_effect_is_not() => Run(() =>
    {
        PropertiesPanel panel = Panel();
        // slope is a choice of six words: one lit button per word, named "slope of band1 24" and so on, none by the bare name
        FrameworkElement[] slopes = [.. Named(panel, "slope of band1 6"), .. Named(panel, "slope of band1 12"), .. Named(panel, "slope of band1 24"), .. Named(panel, "slope of band1 48")];
        Assert.Equal(4, slopes.Length);
        Assert.All(slopes, s => Assert.False(s.IsEnabled));
        FrameworkElement hz = Named(panel, "hz of band8").First();
        Assert.True(hz.IsEnabled);
    });

    [Fact]
    public void A_search_finds_the_options_of_the_sections() => Run(() =>
    {
        PropertiesPanel panel = Panel();
        panel.SearchText = "slope";
        Assert.Single(Named(panel, "Section band1"));
        Assert.NotEmpty(Named(panel, "slope of band1 24"));
        Assert.Empty(Named(panel, "hz of band8"));
        Assert.DoesNotContain(Texts(panel), t => t == "No properties match.");
        panel.SearchText = "hz";
        Assert.NotEmpty(Named(panel, "hz of band7"));   // band 7 is not written: its card is open while searching
        Assert.True(Assert.IsType<Expander>(Named(panel, "Section band7 (not written)").Single()).IsExpanded);
        panel.SearchText = "band8";   // the path of a section: all its options
        Assert.NotEmpty(Named(panel, "hz of band8"));
        Assert.Empty(Named(panel, "Section band1"));
        panel.SearchText = "zzz";
        Assert.Contains(Texts(panel), t => t == "No properties match.");
        panel.SearchText = string.Empty;
        Expander seven = Assert.IsType<Expander>(Named(panel, "Section band7 (not written)").Single());
        Assert.False(seven.IsExpanded);   // the search does not change what was closed
    });

    [Fact]
    public void A_search_shows_an_option_in_every_section_that_has_it_and_follows_the_chosen_block() => Run(() =>
    {
        PropertiesPanel panel = Panel();
        panel.SearchText = "hz";
        Assert.NotEmpty(Named(panel, "hz of band8"));
        Assert.NotEmpty(Named(panel, "hz of band7"));   // the same option in two sections: both are shown
        const string Other = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\npeq eq3 {\n  band 2 { hz 500 Hz  q 2 }\n}\n";
        BlockNode node = Parser.Parse(Other, Spec, new ParseOptions { RequireProjectLine = false }).Blocks.Single(b => b.Name == "eq3");
        panel.SectionsOverride = node;
        panel.Show(node, Spec, null);   // another block while the search is on: the search stays and finds its options
        Assert.Equal("hz", panel.SearchText);
        Assert.NotEmpty(Named(panel, "hz of band2"));
        Assert.Single(Named(panel, "Section band8 (not written)"));   // eq2 wrote band 8, eq3 does not
        Assert.Empty(Named(panel, "q of band2"));
    });

    private static IEnumerable<string> Texts(DependencyObject root)
    {
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is TextBlock t) yield return t.Text;
            if (child is DependencyObject d) foreach (string inner in Texts(d)) yield return inner;
        }
    }

    [Fact]
    public void A_search_keeps_a_section_whose_inner_section_matches()
    {
        SectionRow detune = new("detune", "osc1.unison.detune", "10 cents", true, null, string.Empty);
        SectionRow wave = new("wave", "osc1.wave", "saw", true, null, string.Empty);
        IReadOnlyList<SectionGroup> groups = [new("osc1", 0, [wave]), new("osc1.unison", 1, [detune]), new("filter1", 0, [])];
        IReadOnlyList<SectionGroup> found = SectionRows.Matching(groups, "DETUNE");
        Assert.Equal(["osc1", "osc1.unison"], found.Select(g => g.Path));
        Assert.Empty(found[0].Rows);
        Assert.Same(groups, SectionRows.Matching(groups, " "));
    }

    [Fact]
    public void A_band_the_song_leaves_flat_starts_closed_and_a_written_one_is_open() => Run(() =>
    {
        PropertiesPanel panel = Panel();
        Expander seven = Assert.IsType<Expander>(Named(panel, "Section band7 (not written)").Single());
        Assert.False(seven.IsExpanded);
        Assert.Empty(Named(panel, "Section band8 (not written)"));
        Assert.Single(Named(panel, "Section band8"));
    });
}
