using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The offline frames of the Visualiser (<c>AMPLE_STUDIO_DEMO_VISUALISER=&lt;folder&gt;</c>, with <c>--shot</c> and a project folder; silent, no screen needed to be watched): the first song
/// of the project is built, its lane envelopes are read as the mixer meters read them, and the Visualiser is driven on a virtual clock at a fixed 30 frames a second over the whole
/// take (the look-ahead works as in a real play). Every frame is a PNG of 1280x720
/// (or the size of <c>AMPLE_STUDIO_DEMO_VISUALISER_SIZE=&lt;width&gt;x&lt;height&gt;</c>; <c>f00001.png</c>, <c>f00002.png</c>, ...) in the folder, with <c>timeline.txt</c> that says when
/// sections and scene changes happen. The scene changes by itself at the start of each section (the auto-cycle, a morph that lands on the section). Make a video of it with
/// <c>ffmpeg -framerate 30 -i f%05d.png -i song.mp3 -c:v libx264 -pix_fmt yuv420p -crf 21 -c:a aac -b:a 192k -movflags +faststart -shortest out.mp4</c>.
/// </summary>
public partial class MainWindow
{
    private const double VisualiserDemoFps = 30;

    private bool ShotVisualiserDemo()
    {
        if (listenShotTaken || Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_VISUALISER") is not { Length: > 0 } folder
            || ActiveSong is not { } song || session is not { } current) return false;
        listenShotTaken = true;
        _ = RunVisualiserDemoAsync(song, current, folder);
        return true;
    }

    private async Task RunVisualiserDemoAsync(SongDocument song, StudioSession current, string folder)
    {
        StringBuilder timeline = new();
        try
        {
            Directory.CreateDirectory(folder);
            string path = song.Path, text = song.Text;   // read on the UI thread: the editor belongs to it
            BuildOutcome outcome = await Task.Run(() => current.BuildAsync(path, text, CancellationToken.None));
            using Stream? master = outcome.Audio;
            if (master is null || outcome.Lanes is not { Count: > 0 } lanes)
            {
                timeline.AppendLine("the song did not build: " + outcome.Message);
                return;
            }

            Dictionary<(string Mixer, int Index), float[]> envelopes = await Task.Run(() => current.LaneEnvelopes(lanes, CancellationToken.None));
            KeepVisualiserStems(song, lanes, envelopes);
            master.Position = 0;
            double length;
            using (NAudio.Wave.WaveFileReader reader = new(new LeaveOpenStream(master))) length = reader.TotalTime.TotalSeconds;
            AmpleDocument doc = current.Parse(text);
            double tempoNow = doc.Project?.Tempo ?? 120;
            int beats = (int)(doc.Project?.BeatsPerBar ?? 4);
            double perBar = BlockActivity.SecondsPerBar(tempoNow, beats);
            (int width, int height) = DemoSize();
            VisualiserEngine engine = new() { AutoCycle = true, AutoHoldBars = 3 };   // a short song still visits every scene
            engine.SetTheme(StudioTheme.Current);
            string? trails = Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_VISUALISER_TRAILS");   // all (default for the new scenes) or overlay
            if (trails is VisualiserSettings.AllShapes or VisualiserSettings.OverlayOnly) engine.Options.Trails = trails;
            VisualiserView view = new(engine) { Width = width, Height = height };
            view.Measure(new Size(width, height));
            view.Arrange(new Rect(0, 0, width, height));
            VisualiserInput input = new()
            {
                Playing = true,
                Stems = visualStems,
                SecondsPerBar = perBar,
                BeatsPerBar = beats,
                Title = Path.GetFileNameWithoutExtension(song.Path),
                Sections = SectionsOf(song, perBar, SongPlaces.Changes(doc.Project) ? doc.Project : null),
            };
            RenderTargetBitmap bitmap = new(width, height, 96, 96, PixelFormats.Pbgra32);
            int frames = (int)Math.Ceiling(length * VisualiserDemoFps);
            timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"song {length:0.00} s, {frames} frames at {VisualiserDemoFps} fps, {visualStems.Count} stems"));
            string title = string.Empty;
            bool morphing = false;
            double drawTotal = 0, drawMax = 0;
            HashSet<int> seen = [];
            for (int i = 0; i < frames; i++)
            {
                double at = i / VisualiserDemoFps;
                input.Heard = at;
                FollowMap(input, doc.Project, at);
                engine.Update(1 / VisualiserDemoFps, input);
                long begin = Stopwatch.GetTimestamp();
                view.InvalidateVisual();
                view.UpdateLayout();
                bitmap.Clear();
                bitmap.Render(view);
                double drawMs = (Stopwatch.GetTimestamp() - begin) * 1000.0 / Stopwatch.Frequency;
                drawTotal += drawMs;
                drawMax = Math.Max(drawMax, drawMs);
                if (i % 150 == 149)
                {
                    string where = VisualiserScenes.Names[engine.Transition.Current];
                    timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{at:0.00} s  {where}: the feedback step takes {view.FeedbackMilliseconds:0.0} ms"));
                }

                if (seen.Add(engine.Transition.Current))
                {
                    string shown = VisualiserScenes.Names[engine.Transition.Current];
                    timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{at:0.00} s  scene {shown} shows"));
                }
                PngBitmapEncoder png = new();
                png.Frames.Add(BitmapFrame.Create(bitmap));
                using (FileStream file = File.Create(Path.Combine(folder, string.Create(CultureInfo.InvariantCulture, $"f{i + 1:00000}.png")))) png.Save(file);
                if (engine.Title != title && engine.Title.Length > 0)
                {
                    title = engine.Title;
                    timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{at:0.00} s  section {title}"));
                }

                if (engine.Transition.Active != morphing)
                {
                    morphing = engine.Transition.Active;
                    string from = VisualiserScenes.Names[engine.Transition.Current];
                    string to = VisualiserScenes.Names[engine.Transition.Target];
                    string what = morphing
                        ? string.Create(CultureInfo.InvariantCulture, $"morph {from} to {to} starts ({engine.Transition.Length:0.00} s)")
                        : "morph ends";
                    timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{at:0.00} s  {what}"));
                }

                if (i % 15 == 0) await Dispatcher.Yield(DispatcherPriority.Background);   // the window stays alive
            }

            (int fw, int fh) = view.FeedbackSize;
            double average = drawTotal / Math.Max(1, frames);
            timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{width}x{height}: a frame (software render of the view) took {average:0.00} ms on average, {drawMax:0.00} ms at most"));
            timeline.AppendLine(string.Create(CultureInfo.InvariantCulture, $"the feedback step with its strokes {view.FeedbackMilliseconds:0.00} ms (picture {fw}x{fh})"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or AmpleException)
        {
            timeline.AppendLine("failed: " + ex);
        }
        finally
        {
            File.WriteAllText(Path.Combine(folder, "timeline.txt"), timeline.ToString());
            TakeShot();
        }
    }

    private static (int Width, int Height) DemoSize()
    {
        string[]? parts = Environment.GetEnvironmentVariable("AMPLE_STUDIO_DEMO_VISUALISER_SIZE")?.Split('x');
        return parts is { Length: 2 } && int.TryParse(parts[0], CultureInfo.InvariantCulture, out int w) && int.TryParse(parts[1], CultureInfo.InvariantCulture, out int h)
            && w is >= 320 and <= 3840 && h is >= 240 and <= 2160 ? (w, h) : (1280, 720);
    }
}
