using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// AMPLE Metrics: how the Studio answers with one panel and with many in view, the twin of metrics/runner/panels.mjs. Set AMPLE_JAM_PROBE_SONG to a song file and
/// AMPLE_JAM_PROBE_OUT to a file that every line is appended to (JAM_VM_PROBE=NectarPanelProbeTests metrics/runner/jam-vm.sh does both on the VM); without them the test does nothing.
/// It names nothing that main does not have: the workflow is reached by reflection, so the same file measures main, where the lanes give a line that says "not-there". No sound is
/// played: the live tree has a probe of its own (JamProbeTests), and what a person hears is for a real machine.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class NectarPanelProbeTests
{
    private const int Edits = 8, PlaySeconds = 5;
    private const BindingFlags Any = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly Type? Behaviour = typeof(SongDocument).Assembly.GetType("Ample.Serendipity.StudioBehaviour");

    [SongFileFact("AMPLE_JAM_PROBE_SONG")]
    [Trait("Category", "Benchmark")]
    public async Task The_panels_of_the_Studio_are_measured_for_metrics()
    {
        string original = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_SONG")!, song = await File.ReadAllTextAsync(original);
        string? outFile = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_OUT");
        string folder = Path.Combine(Path.GetTempPath(), "ample-panelprobe-" + Guid.NewGuid().ToString("N"));
        List<string> failures = [];
        global::Ample.Docs.SpecRoot.Override = global::Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder);
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(folder, global::Ample.Testing.RepoRoot.Folder);
            foreach (string layout in new[] { "board", "board-roll", "lanes", "lanes-roll" })
            {
                Dictionary<string, object?> r = new()
                {
                    ["kind"] = "ample-panels-probe",
                    ["timestampUtc"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
                    ["commit"] = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_COMMIT"),
                    ["machine"] = Environment.GetEnvironmentVariable("AMPLE_JAM_PROBE_MACHINE") ?? "windows",
                    ["song"] = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(original))),
                    ["layout"] = "studio-" + layout,
                };
                try
                {
                    WpfThread.Run(() => Measure(session, folder, song, layout.StartsWith("lanes", StringComparison.Ordinal), layout.EndsWith("roll", StringComparison.Ordinal), r));
                }
                catch (Exception e)
                {
                    r["status"] = "failed";   // the other layouts still run
                    r["failure"] = e.GetType().Name + ": " + e.Message;
                    failures.Add(layout + ": " + e.Message);
                }

                string line = JsonSerializer.Serialize(r);
                Console.Error.WriteLine(DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + " panels: " + line);
                if (outFile is not null) await File.AppendAllTextAsync(outFile, line + "\n");
            }
        }
        finally
        {
            global::Ample.Docs.SpecRoot.Override = null;
            Directory.Delete(folder, recursive: true);
        }

        Assert.Empty(failures);
    }

    private static object? Call(object? on, Type type, string name, params object?[] arguments) =>
        type.GetMethods(Any).First(m => m.Name == name && m.GetParameters().Length == arguments.Length).Invoke(on, arguments);

    // until the layout, the drawing and what they asked for are done
    private static void Drawn() => System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);

    private static double At(List<double> sorted, double part) => sorted[Math.Min(sorted.Count - 1, (int)(part * sorted.Count))];

    private static void Measure(StudioSession session, string folder, string song, bool lanes, bool roll, Dictionary<string, object?> r)
    {
        if (lanes && Behaviour is null)
        {
            r["status"] = "not-there";
            return;
        }

        Window? window = null;
        try
        {
            if (Behaviour is not null)
            {
                Call(null, Behaviour, "Attach", new StudioSettings());
                if (lanes) Call(null, Behaviour, "Choose", "nectar", false);
            }

            Stopwatch watch = Stopwatch.StartNew();
            SongDocument doc = new(session, Path.Combine(folder, "song.amplet"), song);
            window = new Window { Width = 1600, Height = 1000, Content = doc, ShowActivated = false };
            window.Show();
            WpfThread.PumpUntil(() => doc.Parsed is not null && !doc.IsChecking, 0, 120_000);
            if (lanes) Call(doc, typeof(SongDocument), "ApplyLayout");
            Drawn();
            r["open_ms"] = watch.Elapsed.TotalMilliseconds;

            if (roll)
            {
                watch.Restart();
                doc.OpenRollWindow(window, activate: false);
                Drawn();
                r["panels_open_ms"] = watch.Elapsed.TotalMilliseconds;
            }

            // an edit of one value until every panel shows it: what a person waits for after a knob, a step or a note
            BlockNode block = doc.Parsed!.Blocks.First(b => b.Type is "mixer" or "bus");
            List<double> edits = [];
            for (int i = 0; i < Edits; i++)
            {
                watch.Restart();
                doc.SetParameter(block.Name, "gains", $"\"{-1 - i}\"");
                WpfThread.PumpUntil(() => doc.ParsedRevision == doc.Revision && !doc.IsChecking, 0, 60_000);
                Drawn();
                edits.Add(watch.Elapsed.TotalMilliseconds);
            }

            edits.Sort();
            r["edit_p50_ms"] = At(edits, 0.5);
            r["edit_max_ms"] = edits[^1];

            // the pictures while the play position moves in every panel, as it does with the song playing
            List<double> frames = [];
            Stopwatch play = Stopwatch.StartNew();
            double last = -1;
            void Frame(object? sender, EventArgs e)
            {
                double now = play.Elapsed.TotalMilliseconds;
                if (last >= 0) frames.Add(now - last);
                last = now;
                doc.SetPlayBar(1 + (now / 2000));
            }

            CompositionTarget.Rendering += Frame;
            try
            {
                WpfThread.PumpUntil(() => play.Elapsed.TotalSeconds >= PlaySeconds, 0, (PlaySeconds + 60) * 1000);
            }
            finally
            {
                CompositionTarget.Rendering -= Frame;
                doc.SetPlayBar(null);
            }

            if (frames.Count > 0)
            {
                frames.Sort();
                r["playing_frame_p95_ms"] = At(frames, 0.95);
                r["playing_frame_max_ms"] = frames[^1];
                r["playing_slow_frames_share"] = (double)frames.Count(f => f > 50) / frames.Count;
            }
            else
            {
                r["missing"] = new[] { "frames: the window was not drawn (no desktop session)" };
            }

            // from one way of working to the other and back, with the song open
            if (lanes)
            {
                watch.Restart();
                Call(null, Behaviour!, "Choose", "ample", false);
                Call(doc, typeof(SongDocument), "ApplyLayout");
                Drawn();
                Call(null, Behaviour!, "Choose", "nectar", false);
                Call(doc, typeof(SongDocument), "ApplyLayout");
                Drawn();
                r["switch_ms"] = watch.Elapsed.TotalMilliseconds / 2;
            }

            r["managed_heap_bytes"] = GC.GetTotalMemory(forceFullCollection: true);
            using Process self = Process.GetCurrentProcess();
            r["working_set_bytes"] = self.WorkingSet64;
            r["status"] = "passed";
        }
        finally
        {
            if (Behaviour is not null) Call(null, Behaviour, "Attach", [null]);
            foreach (Window owned in window?.OwnedWindows.Cast<Window>().ToList() ?? []) owned.Close();
            window?.Close();
        }
    }
}
