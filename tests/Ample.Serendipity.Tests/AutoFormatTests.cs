using System.Diagnostics;
using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>The kinds of Auto format: no overlaps, the same result for the same board, Fit to screen in the shape of the view on a big song.</summary>
[Collection(MeasuredAlone.Name)]
public sealed class AutoFormatTests
{
    private static ArrangeNode Node(string id, double x = 0, double y = 0, double h = 90, bool placed = true) => new(id, x, y, 220, h, id == "master", placed);

    // a song like Transcendence: chains of notes, an instrument and effects into one of four buses, the buses into a master chain, some loose motifs;
    // the positions are scattered so nothing depends on where the blocks were
    private static (List<ArrangeNode> Nodes, List<(string, string)> Links, List<IReadOnlyList<string>> Groups) Big(int chains = 50, int seed = 7)
    {
        Random random = new(seed);
        List<ArrangeNode> nodes = [];
        List<(string, string)> links = [];
        List<IReadOnlyList<string>> groups = [];
        string[] buses = ["drums", "bass", "leads", "pads"];
        for (int c = 0; c < chains; c++)
        {
            int length = 3 + (c % 4);
            List<string> chain = [.. Enumerable.Range(0, length).Select(k => $"c{c}_{k}")];
            foreach (string id in chain) nodes.Add(Node(id, random.Next(0, 4000), random.Next(0, 4000), 60 + (30 * (id.Length % 3))));
            for (int k = 1; k < length; k++) links.Add((chain[k - 1], chain[k]));
            links.Add((chain[^1], "bus_" + buses[c % 4]));
            if (c % 3 == 0) groups.Add(chain);
        }

        foreach (string bus in buses)
        {
            nodes.Add(Node("bus_" + bus, random.Next(0, 4000), random.Next(0, 4000)));
            links.Add(("bus_" + bus, "premaster"));
        }

        foreach (string id in new[] { "premaster", "glue", "limit", "master" }) nodes.Add(Node(id, random.Next(0, 4000), random.Next(0, 4000)));
        links.Add(("premaster", "glue"));
        links.Add(("glue", "limit"));
        links.Add(("limit", "master"));
        for (int m = 0; m < 9; m++) nodes.Add(Node("motif" + m, random.Next(0, 4000), random.Next(0, 4000)));
        return (nodes, links, groups);
    }

    private static void NoOverlaps(IReadOnlyList<ArrangeNode> nodes, Dictionary<string, (double X, double Y)> at)
    {
        List<(string Id, double X, double Y, double W, double H)> boxes = [.. nodes.Select(n => at.TryGetValue(n.Id, out var p) ? (n.Id, p.X, p.Y, n.W, n.H) : (n.Id, n.X, n.Y, n.W, n.H))];
        for (int i = 0; i < boxes.Count; i++)
        {
            for (int j = i + 1; j < boxes.Count; j++)
            {
                var a = boxes[i];
                var b = boxes[j];
                bool hit = a.X < b.X + b.W && b.X < a.X + a.W && a.Y < b.Y + b.H && b.Y < a.Y + a.H;
                Assert.False(hit, $"{a.Id} lies on {b.Id}");
            }
        }
    }

    private static double AspectOf(IReadOnlyList<ArrangeNode> nodes, Dictionary<string, (double X, double Y)> at)
    {
        double left = nodes.Min(n => at[n.Id].X), top = nodes.Min(n => at[n.Id].Y);
        double right = nodes.Max(n => at[n.Id].X + n.W), bottom = nodes.Max(n => at[n.Id].Y + n.H);
        return (right - left) / (bottom - top);
    }

    public static TheoryData<AutoFormatKind> Kinds() => [.. Enum.GetValues<AutoFormatKind>().Where(k => k != AutoFormatKind.NewOnly)];

    [Theory]
    [MemberData(nameof(Kinds))]
    public void Every_kind_places_every_block_without_overlaps(AutoFormatKind kind)
    {
        var (nodes, links, groups) = Big();
        var at = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        Assert.Equal(nodes.Count, at.Count);
        NoOverlaps(nodes, at);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public void The_same_board_and_view_give_the_same_layout(AutoFormatKind kind)
    {
        var (nodes, links, groups) = Big();
        var first = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        var second = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        Assert.Equal(first.OrderBy(p => p.Key, StringComparer.Ordinal), second.OrderBy(p => p.Key, StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(AutoFormatKind.Fit)]
    [InlineData(AutoFormatKind.Grid)]
    [InlineData(AutoFormatKind.Lanes)]
    public void Where_the_blocks_were_does_not_change_the_layout_only_its_corner(AutoFormatKind kind)
    {
        var (nodes, links, groups) = Big(seed: 1);
        var (moved, _, _) = Big(seed: 2);
        var a = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        var b = AutoFormat.Layout(kind, moved, links, moved.Select(n => n.Id), null, groups, 16.0 / 9);
        double dxA = a.Values.Min(p => p.X), dyA = a.Values.Min(p => p.Y), dxB = b.Values.Min(p => p.X), dyB = b.Values.Min(p => p.Y);
        foreach (string id in a.Keys) Assert.Equal((a[id].X - dxA, a[id].Y - dyA), (b[id].X - dxB, b[id].Y - dyB));
    }

    [Theory]
    [InlineData(16.0 / 9)]
    [InlineData(1.0)]
    [InlineData(2.4)]
    [InlineData(0.6)]
    public void Fit_to_screen_comes_close_to_the_shape_of_the_view_on_a_big_song(double aspect)
    {
        var (nodes, links, groups) = Big(chains: 70);
        Assert.True(nodes.Count > 300);
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), null, groups, aspect);
        double got = AspectOf(nodes, at);
        Assert.InRange(got / aspect, 1 / 1.5, 1.5);
    }

    [Fact]
    public void Fit_to_screen_without_groups_is_neither_a_long_column_nor_a_long_row()
    {
        var (nodes, links, _) = Big(chains: 70);
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), null, [], 16.0 / 9);
        Assert.InRange(AspectOf(nodes, at), 16.0 / 9 / 1.5, 16.0 / 9 * 1.5);
        Assert.InRange(AutoFormat.Layout(AutoFormatKind.Grid, nodes, links, nodes.Select(n => n.Id), null, [], 16.0 / 9) is var g ? AspectOf(nodes, g) : 0, 16.0 / 9 / 1.5, 16.0 / 9 * 1.5);
    }

    [Fact]
    public void Fit_to_screen_keeps_the_signal_order_inside_a_chain_and_puts_the_master_last()
    {
        var (nodes, links, groups) = Big();
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        for (int k = 1; k < 3; k++) Assert.True(at[$"c0_{k - 1}"].X < at[$"c0_{k}"].X, $"c0_{k - 1} is not left of c0_{k}");
        (double X, double Y) master = at["master"];
        Assert.All(nodes.Where(n => n.Id.StartsWith('c')), n => Assert.True(at[n.Id].Y <= master.Y || at[n.Id].X < master.X, n.Id + " comes after the master"));
    }

    [Fact]
    public void A_group_stays_together_in_fit_and_in_lanes()
    {
        var (nodes, links, groups) = Big();
        foreach (AutoFormatKind kind in new[] { AutoFormatKind.Fit, AutoFormatKind.Lanes })
        {
            var at = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
            IReadOnlyList<string> group = groups[1];
            double left = group.Min(id => at[id].X), right = group.Max(id => at[id].X + 220);
            double top = group.Min(id => at[id].Y), bottom = group.Max(id => at[id].Y + nodes.First(n => n.Id == id).H);
            foreach (ArrangeNode other in nodes.Where(n => !group.Contains(n.Id)))
            {
                (double x, double y) = at[other.Id];
                Assert.False(x < right && left < x + other.W && y < bottom && top < y + other.H, $"{other.Id} lies inside the group ({kind})");
            }
        }
    }

    [Fact]
    public void Lanes_put_each_bus_in_its_own_band_and_wrap_into_columns()
    {
        var (nodes, links, _) = Big(chains: 8);
        var at = AutoFormat.Layout(AutoFormatKind.Lanes, nodes, links, nodes.Select(n => n.Id), null, [], 16.0 / 9);
        // c0 and c4 feed drums, c1 feeds bass: the drum chains share a lane, the bass chain is in another one that does not overlap it
        (double L, double T, double R, double B) Box(IEnumerable<string> ids)
        {
            List<ArrangeNode> them = [.. nodes.Where(n => ids.Contains(n.Id))];
            return (them.Min(n => at[n.Id].X), them.Min(n => at[n.Id].Y), them.Max(n => at[n.Id].X + n.W), them.Max(n => at[n.Id].Y + n.H));
        }

        var drums = Box(nodes.Select(n => n.Id).Where(id => id.StartsWith("c0_", StringComparison.Ordinal) || id.StartsWith("c4_", StringComparison.Ordinal)));
        var bass = Box(nodes.Select(n => n.Id).Where(id => id.StartsWith("c1_", StringComparison.Ordinal)));
        Assert.False(drums.L < bass.R && bass.L < drums.R && drums.T < bass.B && bass.T < drums.B, "the drum lane and the bass lane overlap");
        var (big, bigLinks, groups) = Big(chains: 70);
        var lanes = AutoFormat.Layout(AutoFormatKind.Lanes, big, bigLinks, big.Select(n => n.Id), null, groups, 16.0 / 9);
        Assert.InRange(AspectOf(big, lanes), 16.0 / 9 / 2, 16.0 / 9 * 2);
    }

    [Fact]
    public void A_bus_ends_the_lane_of_the_chains_that_feed_it()
    {
        var (nodes, links, _) = Big(chains: 8);
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), null, [], 16.0 / 9);
        foreach (string chain in new[] { "c0_2", "c4_2" })
        {
            Assert.True(at["bus_drums"].X > at[chain].X, chain + " is not left of its bus");
            Assert.InRange(at["bus_drums"].Y, Math.Min(at["c0_0"].Y, at["c4_0"].Y) - 200, Math.Max(at["c0_0"].Y, at["c4_0"].Y) + 200);
        }
    }

    [Fact]
    public void Pinned_blocks_and_cards_stay_and_nothing_lies_on_them()
    {
        var (nodes, links, groups) = Big(chains: 12);
        nodes.Add(Node("card", 300, 300, 120));
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), ["c0_1", "card"], groups, 16.0 / 9);
        Assert.False(at.ContainsKey("c0_1"));
        Assert.False(at.ContainsKey("card"));
        NoOverlaps(nodes, at);
    }

    [Fact]
    public void New_blocks_only_moves_nothing_that_has_a_place()
    {
        List<ArrangeNode> nodes = [Node("a", 0, 0), Node("b", 300, 0), Node("c", 0, 0, placed: false), Node("d", 40, 40, placed: false), Node("master", 600, 0)];
        List<(string, string)> links = [("a", "b"), ("b", "c"), ("c", "master")];
        var at = AutoFormat.Layout(AutoFormatKind.NewOnly, nodes, links, nodes.Select(n => n.Id), null, null, 16.0 / 9);
        Assert.Equal(["c", "d"], at.Keys.Order(StringComparer.Ordinal));
        Assert.True(at["c"].X > 300);
        NoOverlaps(nodes, at);
        Assert.Empty(AutoFormat.Layout(AutoFormatKind.NewOnly, [Node("a"), Node("b", 300)], [("a", "b")], ["a", "b"], null, null, 1));
    }

    [Fact]
    public void A_loop_and_a_single_block_are_handled()
    {
        List<ArrangeNode> nodes = [Node("a"), Node("b"), Node("c")];
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, [("a", "b"), ("b", "c"), ("c", "a")], ["a", "b", "c"], null, null, 1);
        Assert.Equal(3, at.Count);
        NoOverlaps(nodes, at);
        Assert.Empty(AutoFormat.Layout(AutoFormatKind.Fit, nodes, [], ["a"], null, null, 1));
    }

    [Fact]
    public void Three_hundred_blocks_are_laid_out_fast()
    {
        var (nodes, links, groups) = Big(chains: 70);
        foreach (AutoFormatKind kind in Enum.GetValues<AutoFormatKind>()) AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        foreach (AutoFormatKind kind in Enum.GetValues<AutoFormatKind>())
        {
            Stopwatch clock = Stopwatch.StartNew();
            AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
            Assert.True(clock.ElapsedMilliseconds < 1500, $"{kind} took {clock.ElapsedMilliseconds} ms for {nodes.Count} blocks");
        }
    }

    [Fact]
    public void The_kind_is_kept_per_project_and_an_unknown_word_is_the_default()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-autoformat-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Equal(AutoFormatKind.Fit, AutoFormat.Load(folder).Kind);
            Assert.True(AutoFormat.Save(folder, AutoFormat.Of("lanes")));
            Assert.Equal(AutoFormatKind.Lanes, AutoFormat.Load(folder).Kind);
            Assert.Equal(AutoFormatKind.Fit, AutoFormat.Of("nonsense").Kind);
            Assert.Equal("Fit to screen", AutoFormat.Options[0].Label);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
    }

    [Theory]
    [InlineData(AutoFormatKind.Fit)]
    [InlineData(AutoFormatKind.Lanes)]
    public void A_chain_that_feeds_a_group_stays_outside_the_frame_of_the_group(AutoFormatKind kind)
    {
        List<ArrangeNode> nodes = [Node("a"), Node("x"), Node("y"), Node("b"), Node("master")];
        List<(string, string)> links = [("a", "b"), ("x", "y"), ("y", "b"), ("b", "master")];
        var at = AutoFormat.Layout(kind, nodes, links, nodes.Select(n => n.Id), null, [["a", "b"]], 16.0 / 9);
        NoOverlaps(nodes, at);
        double left = Math.Min(at["a"].X, at["b"].X), right = Math.Max(at["a"].X, at["b"].X) + 220;
        double top = Math.Min(at["a"].Y, at["b"].Y), bottom = Math.Max(at["a"].Y + 90, at["b"].Y + 90);
        foreach (string outside in new[] { "x", "y", "master" })
        {
            var p = at[outside];
            bool inFrame = p.X < right && left < p.X + 220 && p.Y < bottom && top < p.Y + 90;
            Assert.False(inFrame, $"{outside} lies inside the frame of the group at {p}");
        }
    }

    [Theory]
    [InlineData(AutoFormatKind.Fit)]
    [InlineData(AutoFormatKind.LeftToRight)]
    [InlineData(AutoFormatKind.TopToBottom)]
    [InlineData(AutoFormatKind.Grid)]
    [InlineData(AutoFormatKind.Lanes)]
    public void Formatting_a_selection_never_lands_on_a_block_that_is_not_chosen(AutoFormatKind kind)
    {
        List<ArrangeNode> nodes = [Node("s1", 0, 0), Node("s2", 0, 120), Node("s3", 0, 240), Node("s4", 0, 360), Node("other", 300, 0), Node("other2", 600, 0)];
        List<(string, string)> links = [("s1", "s2"), ("s2", "s3"), ("s3", "s4")];
        var at = AutoFormat.Layout(kind, nodes, links, ["s1", "s2", "s3", "s4"], null, [], 16.0 / 9);
        Assert.False(at.ContainsKey("other"));
        Assert.False(at.ContainsKey("other2"));
        NoOverlaps(nodes, at);
    }

    [Fact]
    public void The_sweeps_undo_a_crossing_of_two_chains()
    {
        // song order puts y2 above x2 while a1 (above b1) feeds x2: without the sweeps the two links cross
        List<ArrangeNode> nodes = [Node("a1"), Node("b1"), Node("y2"), Node("x2"), Node("m")];
        List<(string, string)> links = [("a1", "x2"), ("b1", "y2"), ("x2", "m"), ("y2", "m")];
        List<IReadOnlyList<string>> groups = [["a1", "b1", "y2", "x2", "m"]];
        var at = AutoFormat.Layout(AutoFormatKind.Fit, nodes, links, nodes.Select(n => n.Id), null, groups, 16.0 / 9);
        Assert.True(at["a1"].Y < at["b1"].Y, "a1 above b1");
        Assert.True(at["x2"].Y < at["y2"].Y, $"x2 at {at["x2"]} must be above y2 at {at["y2"]}");
    }
}

/// <summary>Auto format on a song: one change of the layout lines, one step of Undo, nothing written when the song changed during the run.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class AutoFormatSongTests
{
    private const string Song = "composition \"format\" { ample 1  tempo 120  master-seed 5 }\n\n"
        + "synth lead {\n  wave saw\n}\n\n"
        + "filter lp {\n  cutoff 1200\n  from lead.audio -> audio\n}\n\n"
        + "master out {\n  from lp.audio -> audio\n}\n";

    private static Task Run(Action<SongDocument, List<string>> body) => RunWith(Song, body);

    /// <summary>Runs a check on a song in a window on the shared WPF thread, once the board shows it.</summary>
    internal static async Task RunWith(string song, Action<SongDocument, List<string>> body)
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-format-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            // the checks continue on the dispatcher, as in the Studio (the shared test thread has no context of its own)
            SynchronizationContext? was = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            SongDocument doc = new(session, Path.Combine(project, "format.amplet"), song);
            // never activated and off the screen: a test window takes no focus from the person at the PC
            System.Windows.Window win = new()
            {
                Width = 1200,
                Height = 800,
                Content = doc,
                ShowActivated = false,
                ShowInTaskbar = false,
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                Left = -20000,
                Top = -20000,
            };
            win.Show();
            List<string> status = [];
            doc.StatusChanged += status.Add;
            try
            {
                WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ViewsAreCurrent, 0, 60_000);
                body(doc, status);
            }
            finally
            {
                win.Close();
                SynchronizationContext.SetSynchronizationContext(was);
            }
        });
    }

    private static void Format(SongDocument doc, string id)
    {
        Task run = doc.FormatBlocksAsync([.. doc.Parsed!.Blocks.Select(b => b.Name)], AutoFormat.Of(id));
        Assert.True(run.IsCompleted, "a small board is formatted at once");
        run.GetAwaiter().GetResult();
    }

    [Fact]
    public Task Only_layout_lines_change_and_one_Undo_puts_the_song_back() => Run((doc, status) =>
    {
        string before = doc.Text;
        Format(doc, "left-to-right");
        string after = doc.Text;
        Assert.True(before != after, "status: " + string.Join(" | ", status));
        string[] old = before.Split('\n'), now = after.Split('\n');
        HashSet<string> kept = [.. old];
        foreach (string line in now.Where(l => !kept.Contains(l)))
        {
            string t = line.Trim();
            Assert.True(t.StartsWith("layout ", StringComparison.Ordinal) || t is "view {" or "}" || t.Length == 0, $"not a layout line: {line}");
        }

        Assert.All(old, line => Assert.Contains(line, now));
        doc.Undo();
        Assert.Equal(before, doc.Text);
    });

    [Fact]
    public Task Nothing_is_written_when_the_song_changed_during_the_run() => Run((doc, status) =>
    {
        doc.BeforeFormatWrite = () => doc.SetParameter("lp", "cutoff", "900");
        Format(doc, "grid");
        Assert.DoesNotContain("layout ", doc.Text, StringComparison.Ordinal);
        Assert.Contains("cutoff 900", doc.Text, StringComparison.Ordinal);
        Assert.Contains("The song changed during Auto format. Nothing was moved.", status);
    });

    [Fact]
    public Task A_second_run_is_refused_while_one_runs() => Run((doc, status) =>
    {
        bool once = false;
        doc.BeforeFormatWrite = () =>
        {
            if (once) return;
            once = true;
            Format(doc, "grid");
        };
        Format(doc, "grid");
        Assert.Contains("Auto format is still running.", status);
        Assert.True(doc.Text.Contains("layout ", StringComparison.Ordinal), "status: " + string.Join(" | ", status));
    });
}

/// <summary>Auto format of the inside of a group: only its blocks move, its card and every block outside stay, one step of Undo, closed and opened.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class AutoFormatGroupTests
{
    private const string Blocks = "composition \"group\" { ample 1  tempo 120  master-seed 5 }\n\n"
        + "synth a {\n  wave saw\n}\n\n"
        + "filter lp {\n  cutoff 1200\n  from a.audio -> audio\n}\n\n"
        + "tremolo t {\n  rate 6\n  from lp.audio -> audio\n}\n\n"
        + "synth z {\n  wave sine\n}\n\n"
        + "master out {\n  from t.audio -> audio\n}\n\n"
        + "layout a 0 0\nlayout lp 0 400\nlayout t 0 800\nlayout z 600 0\nlayout out 600 400\n";

    private static readonly string[] Outside = ["layout z 600 0", "layout out 600 400"];

    private static string Song((double X, double Y)? outputs = null) =>
        Blocks + "\nview {\n  group g {\n    title \"Lead\"\n    member a\n    member lp\n    member t\n"
        + (outputs is { } o ? string.Create(System.Globalization.CultureInfo.InvariantCulture, $"    proxyPos {{\"out\":{{\"x\":{o.X},\"y\":{o.Y}}}}}\n") : string.Empty) + "  }\n}\n";

    private static (double X, double Y) Place(SongDocument doc, string name) =>
        doc.BoardNodes.First(n => n.Id == name) is var n ? (n.X, n.Y) : default;

    private static void Settle(SongDocument doc) => WpfThread.PumpUntil(() => doc.ViewsAreCurrent, 0, 60_000);

    private static void Format(SongDocument doc, Func<Task> run, List<string> status)
    {
        string before = doc.Text;
        Task task = run();
        Assert.True(task.IsCompleted, "a small group is formatted at once");
        task.GetAwaiter().GetResult();
        Assert.True(doc.Text != before, "status: " + string.Join(" | ", status));
        Settle(doc);
    }

    // only layout lines of the group's blocks changed, the outside blocks kept theirs, and one Undo gives the text back
    private static void OnlyTheGroupMoved(SongDocument doc, string before)
    {
        string[] old = before.Split('\n'), now = doc.Text.Split('\n');
        foreach (string line in now.Except(old))
        {
            string t = line.Trim();
            Assert.True(t.StartsWith("layout a ", StringComparison.Ordinal) || t.StartsWith("layout lp ", StringComparison.Ordinal) || t.StartsWith("layout t ", StringComparison.Ordinal),
                $"not a layout line of the group: {line}");
        }

        foreach (string kept in Outside) Assert.Contains(kept, now.Select(l => l.Trim()));
        doc.Undo();
        Assert.Equal(before, doc.Text);
    }

    [Fact]
    public Task At_the_song_level_only_the_blocks_of_the_group_move_and_its_card_stays() => AutoFormatSongTests.RunWith(Song(), (doc, status) =>
    {
        string before = doc.Text;
        var card = Place(doc, "g");
        Format(doc, () => doc.FormatGroupAsync("g", "left-to-right"), status);
        Assert.Equal(card, Place(doc, "g"));
        Assert.Equal((600.0, 0.0), Place(doc, "z"));
        OnlyTheGroupMoved(doc, before);
    });

    [Fact]
    public Task Inside_the_open_group_the_board_menu_formats_its_blocks_and_writes_no_place_for_its_cards() => AutoFormatSongTests.RunWith(Song(), (doc, status) =>
    {
        string before = doc.Text;
        var card = Place(doc, "g");
        doc.OpenGroup("g");
        Settle(doc);
        Format(doc, () => doc.FormatForPictureAsync("left-to-right"), status);
        Assert.DoesNotContain("layout \"group:", doc.Text, StringComparison.Ordinal);
        doc.OpenGroup(null);
        Settle(doc);
        Assert.Equal(card, Place(doc, "g"));
        OnlyTheGroupMoved(doc, before);
    });

    [Fact]
    public Task A_selection_inside_the_open_group_keeps_the_inputs_and_outputs_cards() => AutoFormatSongTests.RunWith(Song(), (doc, status) =>
    {
        string before = doc.Text;
        doc.OpenGroup("g");
        Settle(doc);
        Format(doc, () => doc.FormatBlocksAsync([.. doc.BoardNodes.Select(n => n.Id)], AutoFormat.Of("grid")), status);
        Assert.DoesNotContain("layout \"group:", doc.Text, StringComparison.Ordinal);
        OnlyTheGroupMoved(doc, before);
    });

    [Fact]
    public Task An_outputs_card_with_a_place_of_its_own_stays_and_no_block_lands_on_it() => AutoFormatSongTests.RunWith(Song((0, 400)), (doc, status) =>   // where the middle block of the row lands
    {
        doc.OpenGroup("g");
        Settle(doc);
        var outputs = doc.BoardNodes.First(n => n.Id == BlockGroups.OutCard);
        Format(doc, () => doc.FormatGroupAsync("g", "left-to-right"), status);
        var after = doc.BoardNodes.First(n => n.Id == BlockGroups.OutCard);
        Assert.Equal((outputs.X, outputs.Y), (after.X, after.Y));
        foreach (ArrangeNode n in doc.BoardNodes.Where(n => n.Id != BlockGroups.OutCard))
        {
            bool on = n.X < after.X + after.W && after.X < n.X + n.W && n.Y < after.Y + after.H && after.Y < n.Y + n.H;
            Assert.False(on, $"{n.Id} at {n.X},{n.Y} lies on the outputs card at {after.X},{after.Y}");
        }
    });

    public static TheoryData<string> Kinds() => [.. AutoFormat.Options.Select(o => o.Id)];

    // a second run of the same kind changes nothing: the text after the first run stays
    private static void TwiceIsOnce(SongDocument doc, Func<Task> run)
    {
        run().GetAwaiter().GetResult();
        Settle(doc);
        string once = doc.Text;
        run().GetAwaiter().GetResult();
        Settle(doc);
        Assert.Equal(once, doc.Text);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public Task A_second_run_on_the_closed_group_moves_nothing(string kind) => AutoFormatSongTests.RunWith(Song(), (doc, _) =>
    {
        var card = Place(doc, "g");
        TwiceIsOnce(doc, () => doc.FormatGroupAsync("g", kind));
        Assert.Equal(card, Place(doc, "g"));
    });

    [Theory]
    [MemberData(nameof(Kinds))]
    public Task A_second_run_with_a_placed_outputs_card_moves_nothing(string kind) => AutoFormatSongTests.RunWith(Song((0, 400)), (doc, _) =>
    {
        doc.OpenGroup("g");
        Settle(doc);
        TwiceIsOnce(doc, () => doc.FormatGroupAsync("g", kind));
    });

    [Fact]
    public void Moving_a_group_keeps_its_card_and_the_shape_of_its_blocks()
    {
        List<ArrangeNode> nodes = [new("a", 0, 0, 220, 90), new("b", 3, 401, 220, 90), new("c", 0, 800, 220, 90), new("x", 900, 0, 220, 90)];
        Dictionary<string, (double X, double Y)> placed = new() { ["a"] = (0, 0), ["b"] = (0, 190), ["c"] = (0, 380) };   // a column
        var kept = AutoFormat.KeepCentre(placed, nodes, ["a", "b", "c"], true, true);
        Assert.Equal(1.0, Math.Floor((kept.Values.Sum(p => p.X) / 3) + 0.5));      // the card: the rounded middle, (0 + 3 + 0) / 3
        Assert.Equal(400.0, Math.Floor((kept.Values.Sum(p => p.Y) / 3) + 0.5));    // 1201 / 3
        Assert.Single(kept.Values.Select(p => p.X).Distinct());                     // still one column
        Assert.Equal(190.0, kept["b"].Y - kept["a"].Y);
        Assert.Equal(190.0, kept["c"].Y - kept["b"].Y);
        Assert.False(kept.ContainsKey("x"));
        Assert.Equal(placed, AutoFormat.KeepCentre(placed, nodes, ["a", "b", "c"], false, false));
    }

    [Fact]
    public void Blocks_that_must_clear_a_card_move_down_together()
    {
        List<ArrangeNode> nodes = [new("a", 0, 0, 220, 90), new("b", 0, 0, 220, 90), new("card", 0, 100, 220, 60)];
        Dictionary<string, (double X, double Y)> placed = new() { ["a"] = (0, 0), ["b"] = (300, 100) };   // b lies beside the card, a above it
        var cleared = AutoArrange.ClearAsOne(placed, [nodes[2]], nodes);
        Assert.Equal(100.0, cleared["b"].Y - cleared["a"].Y);   // the shape is kept: b stays 100 below a
        Assert.Equal(0.0, cleared["a"].X);
        Assert.True(cleared["a"].Y >= 160, $"a at {cleared["a"].Y} still lies on the card");
    }
}

/// <summary>The chooser of Auto format: one card per kind, the kind of the project chosen, no window left behind.</summary>
public sealed class AutoFormatDialogTests
{
    [Fact]
    public void The_chooser_shows_a_card_per_kind_with_the_last_kind_chosen()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try
            {
                System.Windows.Window chooser = AutoFormatDialog.ForPicture(null, AutoFormat.Of("grid"), 12, " Agjpqy ÉÅ");
                OffScreen(chooser);
                chooser.Show();
                chooser.UpdateLayout();
                System.Windows.Controls.ListBox cards = Find<System.Windows.Controls.ListBox>(chooser)!;
                Assert.Equal(AutoFormat.Options.Count, cards.Items.Count);
                Assert.Equal("grid", ((AutoFormatOption)((System.Windows.FrameworkElement)cards.SelectedItem).DataContext).Id);
                chooser.Close();
            }
            catch (Exception ex)
            {
                failed = ex;
            }
        });
        if (failed is not null) throw new InvalidOperationException("the chooser failed", failed);
    }

    [Fact]
    public void Enter_and_the_arrows_act_on_the_cards_only_while_a_card_has_the_focus()
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            System.Windows.Window chooser = AutoFormatDialog.ForPicture(null, AutoFormat.Of("fit"), 12);
            try
            {
                OffScreen(chooser);
                chooser.Show();
                chooser.UpdateLayout();
                System.Windows.Controls.ListBox cards = Find<System.Windows.Controls.ListBox>(chooser)!;
                System.Windows.Controls.Button cancel = FindAll<System.Windows.Controls.Button>(chooser).First(b => Equals(b.Content, "Cancel"));
                bool Press(System.Windows.IInputElement on, System.Windows.Input.Key key)
                {
                    System.Windows.Input.KeyEventArgs e = new(System.Windows.Input.Keyboard.PrimaryDevice, System.Windows.PresentationSource.FromVisual(chooser), 0, key)
                    {
                        RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent,
                    };
                    on.RaiseEvent(e);
                    return e.Handled;
                }

                var card = (System.Windows.Controls.ListBoxItem)cards.ItemContainerGenerator.ContainerFromIndex(0);
                Assert.True(card.Focus());
                Assert.True(Press(card, System.Windows.Input.Key.Right));
                Assert.Equal(1, cards.SelectedIndex);
                Assert.True(cancel.Focus());
                Assert.False(Press(cancel, System.Windows.Input.Key.Right), "an arrow on Cancel is not for the cards");
                Assert.Equal(1, cards.SelectedIndex);
                Assert.False(Press(cancel, System.Windows.Input.Key.Enter), "Enter on Cancel is left to Cancel");
            }
            catch (Exception ex)
            {
                failed = ex;
            }
            finally
            {
                chooser.Close();
            }
        });
        if (failed is not null) throw new InvalidOperationException("the chooser failed", failed);
    }

    // never activated and off the screen: a test window takes no focus from the person at the PC
    private static void OffScreen(System.Windows.Window window)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        window.Left = -20000;
        window.Top = -20000;
    }

    private static IEnumerable<T> FindAll<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            System.Windows.DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T deeper in FindAll<T>(child)) yield return deeper;
        }
    }

    private static T? Find<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            System.Windows.DependencyObject child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T found) return found;
            if (Find<T>(child) is { } deeper) return deeper;
        }

        return null;
    }
}
