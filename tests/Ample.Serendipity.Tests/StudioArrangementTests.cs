using System.Windows.Media;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The arrangement of AMPLE Metal: the sizes, the shares a person sets, the way of a sound, the notes in small and the groups in the Project panel. The other themes keep theirs.</summary>
public sealed class StudioArrangementTests
{
    private const string Song = """
        composition "Test" { ample 3  tempo 140 }
        midi-clip tune at 1 for 8 {
          notes 1:0:1:60:100 1:2:1:72:100 2:0:4:66:90
          bars 2
        }
        synth lead at 1 for 8 {
          from tune.notes -> notes
        }
        drums beat at 1 for 8 {
          kit ample-circuit classic
          pattern kick:x...x...x...x... clap:....x.......x...
        }
        mixer music {
          gains 0 0
          from lead.audio -> audio1
          from beat.audio -> audio2
        }
        master out {
          from music.audio -> audio
        }
        view {
          group tunes {
            title "Tunes"
            member tune
            member lead
          }
        }
        """;

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    // a bus with two sounds that goes into the last mixer beside another sound
    private static AmpleDocument BusDoc() => Parser.Parse(Song.Replace("from music.audio -> audio\n", "from all.audio -> audio\n", StringComparison.Ordinal).Replace("master out",
        "drums other at 1 for 8 {\n  kit ample-circuit classic\n  pattern hat:x.x.x.x.x.x.x.x.\n}\nmixer all {\n  gains 0 0\n  from music.audio -> audio1\n  from other.audio -> audio2\n}\nmaster out", StringComparison.Ordinal), Spec, new ParseOptions());

    private static AmpleDocument Doc() => Parser.Parse(Song, Spec, new ParseOptions());

    [Theory]
    [InlineData(136)]
    [InlineData(170)]
    [InlineData(222)]
    [InlineData(400)]
    public void The_parts_of_a_strip_lie_in_it_and_not_over_each_other(double height)
    {
        List<(string Name, StripBox Box)> boxes = [.. new MixerStripPlan(height, studio: true).Boxes(false)];
        Assert.NotEmpty(boxes);
        for (int i = 0; i < boxes.Count; i++)
        {
            StripBox a = boxes[i].Box;
            Assert.True(a is { X: >= 0, Y: >= 0, Width: >= 8, Height: >= 8 } && a.Right <= MixerStripPlan.StripWidth && a.Bottom <= height, $"{boxes[i].Name} at {height}: {a}");
            for (int k = i + 1; k < boxes.Count; k++)
            {
                StripBox b = boxes[k].Box;
                double wide = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), high = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                Assert.False(wide > 0 && high > 2, $"{boxes[i].Name} and {boxes[k].Name} lie over each other at {height}");
            }
        }
    }

    [Theory]
    [InlineData(136)]
    [InlineData(190)]
    [InlineData(400)]
    public void The_parts_of_the_master_lie_in_its_strip_and_not_over_each_other(double height)
    {
        List<(string Name, StripBox Box)> boxes = [.. new MixerStripPlan(height, studio: true).Boxes(true)];
        Assert.Contains(boxes, b => b.Name == "fader");
        for (int i = 0; i < boxes.Count; i++)
        {
            StripBox a = boxes[i].Box;
            Assert.True(a is { X: >= 0, Y: >= 0, Width: >= 8, Height: >= 8 } && a.Right <= MixerStripPlan.StripWidth && a.Bottom <= height, $"{boxes[i].Name} at {height}: {a}");
            for (int k = i + 1; k < boxes.Count; k++)
            {
                StripBox b = boxes[k].Box;
                double wide = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), high = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                Assert.False(wide > 0 && high > 2, $"{boxes[i].Name} and {boxes[k].Name} lie over each other at {height}");
            }
        }
    }

    [Fact]
    public void The_panels_under_the_files_leave_the_views_at_least_half()
    {
        for (double room = 240; room <= 2200; room += 40) Assert.InRange(StudioSizes.LowPanels(room), 120, room * 0.5);
        Assert.InRange(StudioSizes.LowPanels(966), 325, 340);
    }

    [Fact]
    public void A_bus_that_holds_a_whole_group_has_its_keys_on_the_head_of_that_group()
    {
        AmpleDocument doc = BusDoc();
        BoardGroup[] one = [new("whole", "Whole", ["tune", "lead", "beat", "music"])];
        List<string> names = [];
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                using InTheme _ = new(StudioTheme.Metal);
                PlaylistView view = new();
                view.Show(doc, Spec, one);
                view.Derive();
                names = [.. view.RowNames];
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.Contains("Group Whole", names);
        Assert.Contains("Part lead", names);
        Assert.Contains("Part beat", names);
        Assert.Equal(["Line other"], names.Where(n => n.StartsWith("Line ", StringComparison.Ordinal)));   // the sound that goes into the last mixer by itself
    }

    [Fact]
    public void The_switch_of_pattern_and_song_has_the_key_of_the_mode_in_every_theme()
    {
        List<string> words = [];
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                foreach (string? theme in new[] { null, StudioTheme.Metal })
                {
                    using InTheme? _ = theme is null ? null : new(theme);
                    PatternSongSwitch both = new();
                    both.BuildNow();
                    both.Show(false, null, PlayMode.Build);
                    words.Add(both.ModeText);
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.Equal(["Exact ▾", "Exact"], words);
    }

    [Fact]
    public void The_strip_that_the_chosen_sound_goes_through_has_the_outline()
    {
        string? none = "?", lead = null, gone = "?";
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                using InTheme _ = new(StudioTheme.Metal);
                AmpleDocument doc = BusDoc();
                MixerView view = new();
                view.Show(doc);
                none = view.Marked;
                view.MarkWay([.. SoundPath.Of(doc, "lead").Select(s => s.Name)]);
                lead = view.Marked;
                view.MarkWay([]);
                gone = view.Marked;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.Null(none);
        Assert.Equal("music", lead);   // the input of the last mixer that the sound comes in by
        Assert.Null(gone);
    }

    [Fact]
    public void A_cable_of_the_first_column_passes_between_the_cards_of_the_second()
    {
        List<string> crossed = [];
        int cables = 0;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                using InTheme _ = new(StudioTheme.Metal);
                string song = "composition \"Many\" { ample 3  tempo 140 }\n" + string.Concat(Enumerable.Range(1, 10).Select(i => $"drums d{i} at 1 for 8 {{\n  kit ample-circuit classic\n  pattern kick:x...x...x...x...\n}}\n"))
                    + "mixer all {\n" + string.Concat(Enumerable.Range(1, 10).Select(i => $"  from d{i}.audio -> audio{i}\n")) + "}\nmaster out {\n  from all.audio -> audio\n}\n";
                BoardGroup[] groups = [.. Enumerable.Range(1, 10).Select(i => new BoardGroup($"g{i}", $"G{i}", [$"d{i}"])), new BoardGroup("end", "End", ["all", "out"])];
                BlockGraph board = BoardColumns.Place(BlockGroups.Shown(BlockGraph.From(Parser.Parse(song, Spec, new ParseOptions()), Spec), groups, null), groups);
                BlockGraphView view = new();
                view.Show(board);
                foreach (GraphLink link in board.Links)
                {
                    if (view.LinkCurve(link.From, link.Output, link.To, link.Input) is not { } curve) continue;
                    cables++;
                    foreach (GraphNode card in board.Nodes.Where(n => n.Name != link.From && n.Name != link.To))
                    {
                        System.Windows.Rect inside = new(card.X + 3, card.Y + 3, BlockGraph.NodeWidth - 6, card.Height - 6);
                        if (curve.GetWidenedPathGeometry(new Pen(Brushes.Black, 3)).FillContainsWithDetail(new RectangleGeometry(inside)) != IntersectionDetail.Empty) crossed.Add($"{link.From} behind {card.Name}");
                    }
                }
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.Equal(10, cables);
        Assert.Empty(crossed);
    }

    [Fact]
    public void The_low_hint_panel_is_empty_when_there_is_nothing_to_say()
    {
        string rest = "?", hint = string.Empty;
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                HintPanel panel = new() { SongName = "song.amplet" };
                panel.MakeLow();
                panel.RestText = string.Empty;
                rest = panel.ShownText;
                System.Windows.Controls.Border over = new() { ToolTip = "Play the whole song (L)" };
                panel.ShowFor(over);
                hint = panel.ShownText;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.Equal(string.Empty, rest);
        Assert.Equal("Play the whole song (L)", hint);
    }

    [Fact]
    public void Mute_and_solo_stand_under_the_fader()
    {
        MixerStripPlan plan = new(200, studio: true);
        Assert.True(plan.Mute.Y >= plan.FaderBottom && plan.Solo.Y >= plan.FaderBottom);
        Assert.True(plan.Mute.Right <= plan.Solo.X);
    }

    [Fact]
    public void The_mixer_leaves_room_for_the_view_above_it_at_every_height()
    {
        for (double room = 0; room <= 2200; room += 20)
        {
            double mixer = StudioSizes.MixerHeight(room);
            Assert.InRange(mixer, 0, Math.Max(0, room * 0.5));
        }

        Assert.True(StudioSizes.MixerHeight(900) >= MixerStripPlan.StudioLeast + StudioSizes.Path);
    }

    [Fact]
    public void The_shares_of_this_theme_are_set_only_by_a_person_and_held_to_what_can_be_drawn()
    {
        LanesLayout lanes = new();
        lanes.Normalize();
        Assert.Null(lanes.RackWide);
        Assert.Null(lanes.MixerUnder);
        lanes.RackWide = 7;
        lanes.MixerUnder = double.NaN;
        lanes.Normalize();
        Assert.InRange(lanes.RackWide!.Value, 0.05, 0.95);
        Assert.Null(lanes.MixerUnder);
    }

    [Fact]
    public void The_panels_of_this_theme_are_kept_apart_from_the_other_themes()
    {
        PanelLayout layout = new();
        layout.KeepDock(Workflow.Ample, "<a/>");
        layout.KeepDock(PanelLayout.OfMetal, "<s/>");
        Assert.Equal("<a/>", layout.DockOf(Workflow.Ample));
        Assert.Equal("<s/>", layout.DockOf(PanelLayout.OfMetal));
        layout.ResetPanels(PanelLayout.OfMetal);
        Assert.Null(layout.DockOf(PanelLayout.OfMetal));
        Assert.Equal("<a/>", layout.DockOf(Workflow.Ample));
    }

    [Theory]
    [InlineData("tune")]
    [InlineData("lead")]
    [InlineData("music")]
    public void The_way_of_a_block_ends_at_the_master(string block)
    {
        IReadOnlyList<SoundStep> way = SoundPath.Of(Doc(), block);
        Assert.Contains(way, s => s.Name == block);
        Assert.Equal("out", way[^1].Name);
        Assert.Equal(way.Count, way.Select(s => s.Name).Distinct().Count());
    }

    [Fact]
    public void The_way_of_a_lead_starts_at_its_notes_and_says_what_else_goes_into_the_mixer()
    {
        IReadOnlyList<SoundStep> way = SoundPath.Of(Doc(), "lead");
        Assert.Equal(["tune", "lead", "music", "out"], way.Select(s => s.Name));
        Assert.Equal(1, way[2].More);
        Assert.Empty(SoundPath.Of(Doc(), "gone"));
        Assert.Empty(SoundPath.Of(Doc(), null));
    }

    [Fact]
    public void A_drawing_of_steps_has_a_line_for_each_row_with_a_hit()
    {
        NoteArt art = NoteArt.OfSteps(["x...x...x...x...", "................", "....x.......x..."], 1, 4)!;
        Assert.Equal(6, art.Marks.Count);
        Assert.Equal([0, 1, 1, 2, 3, 3], art.Marks.Select(m => m.At));
        Assert.Equal([0, 1], art.Marks.Select(m => m.Row).Distinct().Order());
        Assert.Null(NoteArt.OfSteps(["................"], 1, 4));
        NoteArt both = NoteArt.Over(NoteArt.OfNotes("1:0:1:60:100", 1, 4), art)!;
        Assert.Equal(7, both.Marks.Count);
        Assert.Equal(1, both.Marks.Count(m => m.Row < 0.5));
    }

    [Fact]
    public void A_drawing_of_notes_has_the_high_ones_on_top_and_repeats_over_the_length()
    {
        NoteArt art = NoteArt.OfNotes("1:0:1:60:100 1:2:1:72:100 2:0:4:66:90", 2, 4)!;
        Assert.Equal([0, 2, 4], art.Marks.Select(m => m.At));
        Assert.Equal([1, 0, 0.5], art.Marks.Select(m => m.Row));
        Assert.Equal(6, art.Over(4).Count());
        Assert.All(art.Over(3), m => Assert.True(m.At + m.Length <= 12));
        Assert.Equal(5, art.Over(400, 5).Count());
        List<NoteMark> second = [.. art.Over(1, skip: art.Bars + 1)];   // the second bar of the second time round
        Assert.Equal(art.Over(2).Where(m => m.At >= 4).Select(m => m.At - 4), second.Select(m => m.At));
        Assert.Empty((art with { Once = true }).Over(1, skip: art.Bars));   // notes that are played once are over
        Assert.Null(NoteArt.OfNotes(string.Empty, 1, 4));
    }

    [Fact]
    public void A_drawing_of_drums_has_a_row_for_each_voice()
    {
        AmpleDocument doc = Doc();
        NoteArt art = NoteArt.OfDrums(doc.Blocks.First(b => b.Name == "beat"), doc.Project)!;
        Assert.Equal(6, art.Marks.Count);
        Assert.Equal(2, art.Marks.Select(m => m.Row).Distinct().Count());
        Assert.Equal("tune", NoteArt.ClipOf(doc, doc.Blocks.First(b => b.Name == "lead"))?.Name);
    }

    [Fact]
    public void The_outline_knows_the_group_of_a_block()
    {
        IReadOnlyList<SongOutlineItem> items = SongOutline.Read(Song, Spec);
        Assert.Equal(("tunes", "Tunes"), items.First(i => i.Name == "lead").Group);
        Assert.Null(items.First(i => i.Name == "out").Group);
    }

    private static readonly BoardGroup[] TwoGroups = [new("a", "One", ["tune", "lead"]), new("b", "Two", ["beat"])];

    [Fact]
    public void Closed_groups_stand_in_columns_before_what_they_go_into_and_a_moved_one_stays()
    {
        BlockGraph song = BlockGraph.From(Doc(), Spec);
        BlockGraph shown = BlockGroups.Shown(song, TwoGroups, null);
        BlockGraph placed = BoardColumns.Place(shown, TwoGroups);
        GraphNode a = placed.Nodes.First(n => n.Name == "a"), b = placed.Nodes.First(n => n.Name == "b"), mixer = placed.Nodes.First(n => n.Name == "music");
        Assert.Equal(a.X, b.X);
        Assert.True(a.X + BlockGraph.NodeWidth < mixer.X);
        Assert.True(a.Y + a.Height <= b.Y || b.Y + b.Height <= a.Y);
        Assert.Equal(shown.Links, placed.Links);
        Assert.Equal((shown.Nodes.First(n => n.Name == "music").X, shown.Nodes.First(n => n.Name == "music").Y), (mixer.X, mixer.Y));

        BoardGroup[] moved = [TwoGroups[0] with { X = 1234, Y = 5 }, TwoGroups[1], new("c", "Three", ["music"])];
        GraphNode kept = BoardColumns.Place(BlockGroups.Shown(song, moved, null), moved).Nodes.First(n => n.Name == "a");
        Assert.Equal((1234, 5), (kept.X, kept.Y));
    }

    [Theory]
    [InlineData(8, 2)]
    [InlineData(20, 3)]
    public void A_column_with_many_groups_is_cut_in_parts(int count, int columns)
    {
        BoardGroup[] groups = [.. Enumerable.Range(0, count).Select(i => new BoardGroup("g" + i, "Group " + i, ["d" + i]))];
        string text = "composition \"Many\" { ample 3  tempo 140 }\n" + string.Concat(Enumerable.Range(0, count).Select(i => $"drums d{i} at 1 for 4 {{\n  kit ample-circuit classic\n  pattern kick:x...\n}}\n"));
        BlockGraph board = BoardColumns.Place(BlockGroups.Shown(BlockGraph.From(Parser.Parse(text, Spec, new ParseOptions()), Spec), groups, null), groups);
        Assert.Equal(columns, board.Nodes.Select(n => n.X).Distinct().Count());
        Assert.All(board.Nodes.GroupBy(n => n.X), c => Assert.InRange(c.Count(), 1, BoardColumns.Most));
    }

    [Fact]
    public void A_bus_with_more_sounds_shows_each_sound_under_its_own_group_in_this_theme_only()
    {
        AmpleDocument doc = BusDoc();
        List<string> flat = [], studio = [];
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                PlaylistView before = new();
                before.Show(doc, Spec, TwoGroups);
                before.Derive();
                flat = [.. before.RowNames];
                using InTheme _ = new(StudioTheme.Metal);
                PlaylistView view = new();
                view.Show(doc, Spec, TwoGroups);
                view.Derive();
                studio = [.. view.RowNames];
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        Assert.DoesNotContain(flat, r => r.StartsWith("Part ", StringComparison.Ordinal));
        Assert.True(studio.IndexOf("Group One") >= 0 && studio.IndexOf("Part lead") > studio.IndexOf("Group One"), string.Join(" | ", studio));
        Assert.True(studio.IndexOf("Part beat") > studio.IndexOf("Group Two") && studio.IndexOf("Group Two") > studio.IndexOf("Part lead"), string.Join(" | ", studio));
    }

    [Fact]
    public void Two_groups_in_a_row_have_colours_that_can_be_told_apart()
    {
        for (int i = 0; i < 16; i++)
        {
            Color a = GroupColours.At(i), b = GroupColours.At(i + 1);
            Assert.True(Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B) >= 24, $"{i}: {a} and {b}");
        }
    }

    [Fact]
    public void The_name_of_a_group_can_be_read_on_its_head()
    {
        for (int i = 0; i < 17; i++)
        {
            double ratio = ContrastPalette.Ratio(StudioMaterials.ReadsOn(StudioMaterials.GroupColor, GroupColours.At(i)), StudioMaterials.GroupColor);
            Assert.True(ratio >= ContrastPalette.Least, $"{i}: {ratio:0.00}");
        }
    }

    [Fact]
    public void The_rows_of_the_rack_are_lower_in_this_theme_only()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                Assert.False(StudioMaterials.On);
                Assert.Equal(28, SongRackView.RowHeight);
                using InTheme _ = new(StudioTheme.Metal);
                Assert.Equal(StudioSizes.RackRow, SongRackView.RowHeight);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
