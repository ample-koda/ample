using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Ample.Docs;
using Ample.Language;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The time and the memory of one frame of the play lights on a board of 40 cards where every card and every line is lit (perf review: the lights cut the wires out of
/// every card on each frame). It uses only the public API, so the same file measures main too.
/// </summary>
public sealed class BoardLightsFrameTimeTests(ITestOutputHelper output)
{
    internal static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    /// <summary>A song of 40 blocks: drums and a chain of 39 reverbs, each fed by the one before.</summary>
    internal static AmpleDocument FortyCards()
    {
        StringBuilder song = new("composition \"t\" { ample 1 tempo 100 master-seed 1 }\n\ndrums r0 at 1 for 4 {\n  bars 1\n  pattern kick:x...x...x...x...\n}\n");
        for (int i = 1; i < 40; i++)
        {
            song.Append(CultureInfo.InvariantCulture, $"\nreverb r{i} {{\n  mix 25\n  from r{i - 1}.audio -> audio\n}}\n");
        }

        return Parser.Parse(song.ToString(), Spec, new ParseOptions { RequireProjectLine = false });
    }

    /// <summary>A board of the song with the lights over it, laid out at 1600x1000, and every block and line of the song lit.</summary>
    internal static (BlockGraphView Board, BoardLightsLayer Lights, Grid Host) LitBoard(AmpleDocument doc)
    {
        BlockGraph graph = BlockGraph.From(doc, Spec);
        BlockGraphView board = new();
        BoardLightsLayer lights = new();
        Grid host = new() { Width = 1600, Height = 1000 };
        host.Children.Add(board);
        host.Children.Add(lights);
        lights.Follow(board);
        board.Show(graph);
        host.Measure(new Size(1600, 1000));
        host.Arrange(new Rect(0, 0, 1600, 1000));
        host.UpdateLayout();
        ActivityGraph activity = ActivityGraph.From(doc, graph);
        HashSet<string> nodes = [.. graph.Nodes.Select(n => n.Name)];
        HashSet<string> links = [.. activity.Links.Select(l => l.Key)];
        Dictionary<string, string> types = graph.Nodes.ToDictionary(n => n.Name, n => n.Type, StringComparer.Ordinal);
        Dictionary<string, double> levels = graph.Nodes.ToDictionary(n => n.Name, _ => 0.7, StringComparer.Ordinal);
        lights.Show(new ActivityState(nodes, links), activity.Links, types, levels, 0.6, 1.0);
        host.UpdateLayout();
        return (board, lights, host);
    }

    [Fact]
    public void One_frame_of_the_lights_on_a_board_of_40_cards_is_measured()
    {
        double ms = 0, bytes = 0;
        int lit = 0;
        WpfThread.Run(() =>
        {
            (_, BoardLightsLayer lights, _) = LitBoard(FortyCards());
            lit = lights.LitBlocks.Count + lights.LitLinks.Count;
            for (int i = 0; i < 30; i++) Frame(lights);   // warm up: the pens of every step of the dash are made once
            const int frames = 240;
            double[] times = new double[frames];
            long before = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < frames; i++)
            {
                long start = Stopwatch.GetTimestamp();
                Frame(lights);
                times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            }

            bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)frames;
            Array.Sort(times);
            ms = times[frames / 2];
        });
        output.WriteLine(FormattableString.Invariant($"PERF-BOARD-LIGHTS 40 cards, {lit} lights: {ms:0.000} ms per frame (median of 240), {bytes:0} bytes per frame"));
        Assert.True(lit >= 79, $"only {lit} lights are lit");
        Assert.True(ms > 0);
    }

    // one frame as the clock of the lights makes it: a new draw of the layer
    private static void Frame(BoardLightsLayer lights)
    {
        lights.InvalidateVisual();
        lights.UpdateLayout();
    }
}
