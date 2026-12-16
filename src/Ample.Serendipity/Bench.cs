using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A view that draws one rectangle: what a frame costs on this machine when there is hardly anything to draw.</summary>
internal sealed class Blank : System.Windows.FrameworkElement
{
    protected override void OnRender(DrawingContext drawingContext) =>
        drawingContext.DrawRectangle(Brushes.SlateGray, null, new Rect(0, 0, ActualWidth, ActualHeight));
}

/// <summary>
/// A measurement run for the performance goal (<c>--bench &lt;project folder&gt; &lt;report.txt&gt;</c>): times the things the UI thread does
/// on a big synthetic song and writes one line per measurement. It never touches the person's files; the folder is a scratch project.
/// </summary>
public static class Bench
{
    /// <summary>Makes a song text with many blocks: clips with notes, pianos that read them, and a mixer that sums the pianos.</summary>
    /// <param name="clips">The number of clips (and pianos).</param>
    /// <param name="notesPerClip">The notes in each clip.</param>
    /// <returns>The song text.</returns>
    public static string BigSong(int clips, int notesPerClip)
    {
        StringBuilder text = new();
        text.Append("composition \"bench\" { " + Ample.Language.AmpleVersions.Stated + "  tempo 120  master-seed 1 }\n\n");
        for (int c = 1; c <= clips; c++)
        {
            text.Append(CultureInfo.InvariantCulture, $"midi-clip c{c} at {(c % 8) + 1} for 2 {{\n  notes ");
            for (int n = 0; n < notesPerClip; n++) text.Append(CultureInfo.InvariantCulture, $"{1 + (n / 16)}:{n % 4}:1:{48 + (n % 24)}:90 ");
            text.Append("\n}\n\n");
            text.Append(CultureInfo.InvariantCulture, $"piano p{c} at {(c % 8) + 1} for 2 {{\n  from c{c}.notes -> notes\n}}\n\n");
        }

        text.Append("mixer mix {\n");
        for (int c = 1; c <= Math.Min(clips, 16); c++) text.Append(CultureInfo.InvariantCulture, $"  from p{c}.audio -> audio{c}\n");
        text.Append("}\n\nmaster master {\n  from mix.audio -> audio\n}\n");
        return text.ToString();
    }

    private static string Time(string what, int repeats, Action work)
    {
        work();   // the first run pays for loading and JIT: it is reported apart
        Stopwatch first = Stopwatch.StartNew();
        work();
        first.Stop();
        Stopwatch clock = Stopwatch.StartNew();
        for (int i = 0; i < repeats; i++) work();
        clock.Stop();
        return $"{what}: {clock.Elapsed.TotalMilliseconds / repeats:0.0} ms each (warm, {repeats} runs)";
    }

    /// <summary>
    /// Measures what drawing costs on the UI thread (<c>--bench-ui &lt;project folder&gt; &lt;report.txt&gt;</c>): the piano roll with 5,000 notes and the
    /// board with 200 blocks, each drawn into a bitmap. It has to run on the UI thread (the views are WPF elements).
    /// </summary>
    /// <param name="folder">A scratch project folder.</param>
    /// <param name="report">The report file.</param>
    /// <returns>0 when it ran.</returns>
    public static async Task<int> RunUiAsync(string folder, string report)
    {
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        List<string> lines = [];
        static string Draw(string what, System.Windows.FrameworkElement view, int width, int height)
        {
            view.Measure(new System.Windows.Size(width, height));
            view.Arrange(new System.Windows.Rect(0, 0, width, height));
            view.UpdateLayout();
            System.Windows.Media.Imaging.RenderTargetBitmap bitmap = new(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
            bitmap.Render(view);   // the first draw pays for the setup
            Stopwatch clock = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
            {
                bitmap.Clear();
                bitmap.Render(view);
            }

            return $"{what}: {clock.Elapsed.TotalMilliseconds / 20:0.0} ms per draw ({width} x {height}, 20 draws)";
        }

        PianoRollView roll = new();
        string notes = string.Join(' ', Enumerable.Range(0, 5000).Select(n => $"{1 + (n / 16)}:{n % 4}:1:{36 + (n % 48)}:{40 + (n % 80)}"));
        roll.Show(notes, 4, 320);
        lines.Add(Draw("Piano roll, 5000 notes over 320 bars (start of the song in view)", roll, 1200, 600));
        lines.Add(Draw("Piano roll, the same at a small size", roll, 700, 400));

        AmpleDocument doc = session.Parse(BigSong(100, 10));
        BlockGraphView board = new();
        board.Show(BlockGraph.From(doc, doc.Spec ?? session.Spec));
        lines.Add(Draw("Board, 200 blocks and about 100 links", board, 1200, 700));
        File.WriteAllLines(report, lines);
        return 0;
    }

    /// <summary>
    /// Measures a long compressed take (<c>--bench-long &lt;report.txt&gt;</c>): the time before it can be played (it is decoded into a scratch file when it is
    /// opened), the memory used while that happens, and seeking in it. Two lengths are measured so the third (20 minutes) can be read from the trend
    /// without holding a gigabyte of audio on a shared machine.
    /// </summary>
    /// <param name="report">The report file.</param>
    /// <returns>0 when it ran.</returns>
    public static int RunLong(string report)
    {
        List<string> lines = [];
        foreach (int minutes in new[] { 2, 6 })
        {
            const int Rate = 48000;
            MemoryStream wav = new();
            using (NAudio.Wave.WaveFileWriter writer = new(wav, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(Rate, 2)))
            {
                Random noise = new(minutes);
                float[] block = new float[Rate * 2];
                for (int s = 0; s < minutes * 60; s++)
                {
                    for (int i = 0; i < Rate; i++)
                    {
                        double t = ((s * (long)Rate) + i) / (double)Rate;
                        float v = (float)((0.3 * Math.Sin(2 * Math.PI * 220 * t)) + (0.2 * Math.Sin(2 * Math.PI * 330.7 * t)) + (0.05 * (noise.NextDouble() - 0.5)));
                        block[2 * i] = v;
                        block[(2 * i) + 1] = v * 0.9f;
                    }

                    writer.WriteSamples(block, 0, block.Length);
                }
            }

            byte[] plain = wav.ToArray();
            MemoryStream packed = new();
            Stopwatch clock = Stopwatch.StartNew();
            Ample.Storage.Takes.TakeCodec.Encode(plain, packed);
            double ratio = 100.0 * packed.Length / plain.Length;
            lines.Add($"--- {minutes} min stereo float: plain {plain.Length / 1024 / 1024} MB, compressed {packed.Length / 1024 / 1024} MB ({ratio:0}%), compress {clock.Elapsed.TotalSeconds:0.00} s");
            byte[] container = packed.ToArray();
            plain = [];
            wav = new MemoryStream();
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            long baseline = Process.GetCurrentProcess().PrivateMemorySize64;
            long peak = baseline;
            bool sampling = true;
            Thread sampler = new(() => { while (sampling) { peak = Math.Max(peak, Process.GetCurrentProcess().PrivateMemorySize64); Thread.Sleep(15); } }) { IsBackground = true };
            sampler.Start();
            string scratchPath = Path.Combine(Path.GetTempPath(), "ample-bench-long-" + Guid.NewGuid().ToString("N") + ".tmp");
            clock.Restart();
            using Stream scratch = new FileStream(scratchPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 64 * 1024, FileOptions.DeleteOnClose);
            using Stream opened = Ample.Storage.Takes.TakeCodec.DecodeSeekable(new MemoryStream(container), scratch, CancellationToken.None);
            double openSeconds = clock.Elapsed.TotalSeconds;
            sampling = false;
            sampler.Join();
            lines.Add($"  open (decode into the scratch file, audio can start after this): {openSeconds:0.00} s; private memory grew by {(peak - baseline) / 1024 / 1024} MB at most");
            using NAudio.Wave.WaveFileReader reader = new(new LeaveOpenStream(opened));
            clock.Restart();
            byte[] chunk = new byte[Rate * 8];
            Random pick = new(7);
            for (int i = 0; i < 20; i++)
            {
                reader.Position = (long)(pick.NextDouble() * (reader.Length - chunk.Length)) / 8 * 8;
                _ = reader.Read(chunk, 0, chunk.Length);
            }

            lines.Add($"  seek and read one second at a random place: {clock.Elapsed.TotalMilliseconds / 20:0.0} ms each (20 seeks)");
        }

        File.WriteAllLines(report, lines);
        return 0;
    }

    /// <summary>
    /// Measures what drawing costs on the real screen (<c>--bench-gpu &lt;project folder&gt; &lt;report.txt&gt;</c>): the views sit in a window that is shown for a few
    /// seconds (it does not take the focus) and are redrawn on every frame; the frames that really get on the screen are counted. It also says which render tier WPF uses.
    /// </summary>
    /// <param name="folder">A scratch project folder.</param>
    /// <param name="report">The report file.</param>
    /// <returns>0 when it ran.</returns>
    public static async Task<int> RunGpuAsync(string folder, string report)
    {
        System.Windows.Application.Current.ShutdownMode = System.Windows.ShutdownMode.OnExplicitShutdown;   // the first window that closes must not end the measurement
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        int tier = RenderCapability.Tier >> 16;
        List<string> lines = [$"render tier {tier} (2 is full hardware acceleration), process render mode {RenderOptions.ProcessRenderMode}"];
        PianoRollView roll = new();
        roll.Show(string.Join(' ', Enumerable.Range(0, 5000).Select(n => $"{1 + (n / 16)}:{n % 4}:1:{36 + (n % 48)}:{40 + (n % 80)}")), 4, 320);
        AmpleDocument doc = session.Parse(BigSong(100, 10));
        BlockGraphView board = new();
        board.Show(BlockGraph.From(doc, doc.Spec ?? session.Spec));
        (string, FrameworkElement)[] scenarios = [("Baseline: one rectangle", new Blank()), ("Board, 200 blocks", board), ("Piano roll, 5000 notes", roll)];
        foreach ((string what, FrameworkElement view) in scenarios)
        {
            Window window = new()
            {
                Width = 1200,
                Height = 700,
                Content = view,
                ShowActivated = false,
                ShowInTaskbar = false,
                Left = 40,
                Top = 40,
                WindowStyle = WindowStyle.ToolWindow,
                Title = "AMPLE Studio measurement",
            };
            window.Show();
            await Task.Delay(500);   // the window settles
            int frames = 0;
            double first = 0, last = 0, worst = 0, previous = 0;
            Stopwatch clock = Stopwatch.StartNew();
            void OnFrame(object? sender, EventArgs e)
            {
                double now = clock.Elapsed.TotalMilliseconds;
                if (frames == 0) first = now;
                else worst = Math.Max(worst, now - previous);
                previous = last = now;
                frames++;
                view.InvalidateVisual();   // every frame draws the whole view again
            }

            System.Windows.Media.CompositionTarget.Rendering += OnFrame;
            await Task.Delay(2500);
            System.Windows.Media.CompositionTarget.Rendering -= OnFrame;
            window.Close();
            double seconds = (last - first) / 1000;
            lines.Add($"{what}, redrawn on every frame: {frames} frames in {seconds:0.0} s = {frames / Math.Max(0.001, seconds):0} per second, longest gap {worst:0.0} ms");
        }

        File.WriteAllLines(report, lines);
        return 0;
    }

    /// <summary>Writes the big song of the measurements to a file, to open it in the Studio and look at the UI side (<c>--bench-song &lt;file&gt;</c>).</summary>
    /// <param name="file">The song file.</param>
    public static void WriteBigSong(string file) => File.WriteAllText(file, BigSong(100, 100));

    /// <summary>Runs the measurements and writes the report.</summary>
    /// <param name="folder">A scratch project folder.</param>
    /// <param name="report">The report file.</param>
    /// <returns>0 when it ran.</returns>
    public static async Task<int> RunAsync(string folder, string report)
    {
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        List<string> lines = [];
        foreach ((int clips, int notes) in new[] { (10, 50), (100, 100) })
        {
            string text = BigSong(clips, notes);
            lines.Add($"--- song with {clips} clips of {notes} notes: {text.Length / 1024} KB, {text.Count(c => c == '\n')} lines");
            AmpleDocument doc = session.Parse(text);
            lines.Add(Time("Parser.Parse alone (no module service)", 5, () => Parser.Parse(text, session.Spec)));
            lines.Add(Time("Parse (with components and a module service)", 5, () => session.Parse(text)));
            lines.Add(Time("Check (all diagnostics)", 5, () => session.Check(text)));
            lines.Add(Time("BlockGraph.From (the board model)", 5, () => BlockGraph.From(doc, doc.Spec ?? session.Spec)));
            lines.Add(Time("ComponentCatalog (the Toolbox list)", 5, () => session.ComponentCatalog(text)));
            string notesText = doc.Blocks.First(b => b.Type == "midi-clip").Parameters.Last(p => p.Name == "notes").Value;
            lines.Add(Time($"NotesText.Parse + Format ({notesText.Length} chars)", 20, () => NotesText.Format(NotesText.Parse(notesText).Notes, [])));
        }

        // a five minute stereo float wav: the lane meter envelope and what reading it costs
        MemoryStream wav = new();
        using (NAudio.Wave.WaveFileWriter writer = new(wav, NAudio.Wave.WaveFormat.CreateIeeeFloatWaveFormat(48000, 2)))
        {
            float[] block = new float[48000 * 2];
            for (int i = 0; i < block.Length; i++) block[i] = (float)Math.Sin(i * 0.05) * 0.5f;
            for (int s = 0; s < 300; s++) writer.WriteSamples(block, 0, block.Length);
        }

        byte[] bytes = wav.ToArray();
        lines.Add($"--- five minute stereo wav: {bytes.Length / 1024 / 1024} MB");
        lines.Add(Time("LaneLevels.Envelope (once per lane after a build)", 2, () => LaneLevels.Envelope(new MemoryStream(bytes), CancellationToken.None)));
        float[] envelope = LaneLevels.Envelope(new MemoryStream(bytes), CancellationToken.None);
        void SixteenLanes()
        {
            for (int i = 0; i < 16; i++) _ = LaneLevels.PeakAt(envelope, TimeSpan.FromSeconds(150));
        }

        lines.Add(Time($"LaneLevels.PeakAt x 16 lanes ({envelope.Length} steps; every 100 ms tick)", 1000, SixteenLanes));
        File.WriteAllLines(report, lines);
        return 0;
    }
}
