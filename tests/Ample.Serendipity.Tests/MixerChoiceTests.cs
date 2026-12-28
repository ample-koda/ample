using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>One mixer at a time: the list above the strips, the way back, and the key that opens the mixer behind an input.</summary>
public sealed class MixerChoiceTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        bass a at 1 for 4 { style root }
        bass b at 1 for 4 { style root }
        bass c at 1 for 4 { style root }

        bus drums {
          from a.audio -> audio1
          from b.audio -> audio2
        }

        eq tone {
          from drums.audio -> audio
        }

        mixer premix {
          from tone.audio -> audio1
          from c.audio -> audio2
        }

        master out {
          from premix.audio -> audio
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();

    private static MixerView Of(string song, bool main = true)
    {
        MixerView mixer = new() { Spec = Spec };
        if (main) mixer.OpenMain();
        mixer.Show(Parser.Parse(song, Spec));
        mixer.Measure(new Size(1200, 400));
        mixer.Arrange(new Rect(0, 0, 1200, 400));
        return mixer;
    }

    private static string[] Lanes(MixerView mixer) => [.. mixer.LaneColumns.Select(c => c.Mixer).Distinct()];

    [Fact]
    public void A_meter_moves_as_soon_as_its_own_lane_is_read_and_goes_on_when_all_are_there() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        mixer.SetLaneEnvelope(("premix", 1), [0.5f, 0.5f, 0.5f]);
        mixer.SetLanePosition(TimeSpan.Zero);
        Assert.True(mixer.LaneLevel("premix", 1) > 0.1f);
        Assert.Equal(0f, mixer.LaneLevel("premix", 0));   // not read yet
        mixer.SetLaneEnvelopes(new() { [("premix", 0)] = [0.5f, 0.5f], [("premix", 1)] = [0.5f, 0.5f] });
        Assert.True(mixer.LaneLevel("premix", 1) > 0.1f);   // no blink
        mixer.SetLanePosition(TimeSpan.FromMilliseconds(LaneLevels.HopMs));
        Assert.True(mixer.LaneLevel("premix", 0) > 0.1f);
    });

    // the board shows a new block, and chooses it, before the mixer reads the song
    [Fact]
    public void A_mixer_that_is_followed_before_it_is_read_opens_when_it_is_there() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        MixerChoice choice = new(mixer);
        mixer.FollowTo("both");
        Assert.Equal("premix", mixer.OpenedMixer);
        mixer.Show(Parser.Parse(Song.Replace("bus drums {", "mixer both {\n  from a.audio -> audio1\n}\n\nbus drums {", StringComparison.Ordinal), Spec));
        Assert.Equal("both", mixer.OpenedMixer);
        Assert.Equal("both", (choice.List.SelectedItem as ComboBoxItem)?.Tag);

        // a mixer the person opens meanwhile stays
        mixer.FollowTo("never");
        mixer.OpenMixer("drums");
        mixer.Show(Parser.Parse(Song.Replace("bus drums {", "mixer never {\n  from a.audio -> audio1\n}\n\nbus drums {", StringComparison.Ordinal), Spec));
        Assert.Equal("drums", mixer.OpenedMixer);
    });

    [Fact]
    public void The_tree_has_the_last_mixer_first_and_each_mixer_under_the_one_it_goes_into()
    {
        MixerTree tree = new(["kick", "drums", "main", "alone"], [("drums", "kick"), ("drums", "x"), ("main", "drums"), ("main", "y")], "main");
        Assert.Equal(["main 0", "drums 1", "kick 2", "alone 0"], tree.All.Select(m => $"{m.Name} {m.Depth}"));
        Assert.Equal(["main", "drums"], tree.Above("kick"));
        Assert.Empty(tree.Above("main"));
        Assert.Equal("main", tree.Main);
    }

    [Fact]
    public void Mixers_that_go_into_each_other_are_each_in_the_list_once()
    {
        MixerTree tree = new(["a", "b"], [("a", "b"), ("b", "a"), ("a", "a")], null);
        Assert.Equal(["a", "b"], tree.All.Select(m => m.Name).Order());
        Assert.Equal(["b"], tree.Above("a"));
        Assert.Null(MixerTree.None.Main);
    }

    [Fact]
    public void A_song_opens_with_its_last_mixer_and_the_key_on_a_strip_opens_the_one_behind_it() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        MixerChoice choice = new(mixer);
        Assert.Equal("premix", mixer.OpenedMixer);
        Assert.Equal(["premix"], Lanes(mixer));
        Assert.Empty(choice.Back);
        (string door, Rect place) = Assert.Single(mixer.Doors);   // the eq between them does not hide the mixer
        Assert.Equal("drums", door);
        Assert.True(mixer.Press(new Point(place.Left + 8, place.Top + 8), 1));
        Assert.Equal("drums", mixer.OpenedMixer);
        Assert.Equal(["drums"], Lanes(mixer));
        Assert.Empty(mixer.Doors);
        Assert.Equal("drums", (choice.List.SelectedItem as ComboBoxItem)?.Content);
        choice.Back.Single().RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Assert.Equal("premix", mixer.OpenedMixer);
    });

    [Fact]
    public void The_list_has_all_mixers_beside_each_other_as_before() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        MixerChoice choice = new(mixer);
        Assert.Equal([MixerChoice.AllMixers, "premix", "drums"], choice.List.Items.OfType<ComboBoxItem>().Select(i => (string)i.Content));
        choice.List.SelectedIndex = 0;
        Assert.Null(mixer.OpenedMixer);
        Assert.Equal(4, mixer.LaneColumns.Count);
        Assert.Equal(Of(Song, main: false).StripStates.Count, mixer.StripStates.Count);
        mixer.FollowTo("drums");   // everything is in view: a chosen block moves nothing
        Assert.Null(mixer.OpenedMixer);
    });

    [Fact]
    public void The_row_has_its_place_when_the_strips_are_made_as_their_tab_opens() => WpfThread.Run(() =>
    {
        MixerView mixer = new() { Spec = Spec };
        mixer.OpenMain();
        mixer.IsVisibleChanged += (_, e) => { if (e.NewValue is true) mixer.Show(Parser.Parse(Song, Spec)); };
        MixerPlace place = new(mixer, new ScrollViewer { Content = mixer });
        TabControl tabs = new() { Items = { new TabItem { Header = "other" }, new TabItem { Header = "Mixer", Content = place } } };
        Window window = new() { Width = 900, Height = 500, Content = tabs, ShowActivated = false };
        window.Show();
        try
        {
            tabs.SelectedIndex = 1;
            MixerChoice row = place.Children.OfType<MixerChoice>().Single();
            WpfThread.PumpUntil(() => row.ActualHeight > 0, 0, 5_000);
            Assert.Equal(StudioSizes.MixerChoice, row.ActualHeight);
        }
        finally
        {
            window.Close();
        }
    });

    [Fact]
    public void A_song_with_one_mixer_has_no_choice() => WpfThread.Run(() =>
    {
        string one = Song.Replace("bus drums {\n  from a.audio -> audio1\n  from b.audio -> audio2\n}\n\n", string.Empty, StringComparison.Ordinal).Replace("drums.audio", "a.audio", StringComparison.Ordinal);
        MixerView mixer = Of(one);
        MixerChoice choice = new(mixer);
        Assert.False(mixer.HasChoice);
        Assert.Equal(Visibility.Collapsed, choice.Visibility);
        Assert.Equal(0, mixer.ChoiceHeight);
        Assert.Equal(["premix"], Lanes(mixer));
    });

    [Fact]
    public void Clear_solo_also_reaches_a_mixer_that_is_not_in_view() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song.Replace("bus drums {", "bus drums {\n  solos \"on off\"", StringComparison.Ordinal));
        List<string> written = [];
        mixer.ParameterChanged += (block, name, value) => written.Add($"{block} {name} {value}");
        mixer.ClearSolo();
        Assert.StartsWith("drums solos", Assert.Single(written), StringComparison.Ordinal);
        Assert.Contains("off off", written[0], StringComparison.Ordinal);
    });

    [Fact]
    public void The_mixer_in_view_stays_when_the_song_changes_and_when_it_gets_another_name() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        mixer.OpenMixer("drums");
        mixer.Show(Parser.Parse(Song.Replace("tempo 100", "tempo 110", StringComparison.Ordinal).Replace("eq tone {", "eq tone {\n  low 1 dB", StringComparison.Ordinal), Spec));
        Assert.Equal("drums", mixer.OpenedMixer);
        mixer.Show(Parser.Parse(Song.Replace("bus drums", "bus beat", StringComparison.Ordinal).Replace("drums.audio", "beat.audio", StringComparison.Ordinal), Spec));
        Assert.Equal("beat", mixer.OpenedMixer);
        mixer.Show(Parser.Parse(Song.Replace("bus drums", "bus other", StringComparison.Ordinal).Replace("from drums.audio", "from a.audio", StringComparison.Ordinal).Replace("mixer premix", "mixer sum", StringComparison.Ordinal).Replace("premix.audio", "sum.audio", StringComparison.Ordinal), Spec));
        Assert.True(mixer.OpenedMixer is "other" or "sum", mixer.OpenedMixer);   // two names changed at once: a mixer of the song, never an empty view
        Assert.NotEmpty(Lanes(mixer));
    });

    [Fact]
    public void A_strip_that_is_asked_for_opens_its_mixer() => WpfThread.Run(() =>
    {
        MixerView mixer = Of(Song);
        mixer.ShowStrip("b");
        Assert.Equal("drums", mixer.OpenedMixer);
        Assert.Equal("b", mixer.ChosenStrip);
        mixer.ShowStrip("premix");
        Assert.Equal("premix", mixer.OpenedMixer);
        mixer.FollowTo("drums");
        Assert.Equal("drums", mixer.OpenedMixer);
    });
}
