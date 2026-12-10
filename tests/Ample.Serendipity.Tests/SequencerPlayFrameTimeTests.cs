using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The time and memory of one frame of the sequencer while its playlist plays (perf review: every tick of the player, 30 a second, drew the whole playlist again).
/// It moves the playhead with the public picture-mode call, which takes the same path as a tick of the player, so the same file measures main too.
/// </summary>
public sealed class SequencerPlayFrameTimeTests(ITestOutputHelper output)
{
    internal static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    /// <summary>A sequence of 8 channels, 8 patterns and 128 clips on 16 tracks over 64 bars.</summary>
    internal static string BigSequence()
    {
        StringBuilder seq = new("sequencer 1\n");
        for (int c = 1; c <= 8; c++) seq.Append(CultureInfo.InvariantCulture, $"channel ch{c} drum sample=samples/kick.wav\n");
        for (int p = 1; p <= 8; p++)
        {
            seq.Append(CultureInfo.InvariantCulture, $"pattern p{p} bars=4\n");
            for (int c = 1; c <= 8; c++) seq.Append(CultureInfo.InvariantCulture, $"  ch{c} x...x...x...x...\n");
        }

        seq.Append("playlist\n");
        for (int t = 1; t <= 16; t++)
        {
            for (int at = 1; at <= 64; at += 8) seq.Append(CultureInfo.InvariantCulture, $"  clip p{((t + at) % 8) + 1} track={t} at={at} for=4\n");
        }

        return seq.ToString();
    }

    /// <summary>Opens a project with the sequence and makes its view, laid out at 1600x900.</summary>
    internal static async Task<(StudioSession Session, string Folder)> Project()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-seqframe-" + Guid.NewGuid().ToString("N"));
        string project = Path.Combine(folder, "project");
        StudioSession session = await StudioSession.OpenAsync(project, RepoRoot());
        Directory.CreateDirectory(Path.Combine(project, "sequences"));
        File.WriteAllText(Path.Combine(project, "sequences", "big.seq"), BigSequence());
        return (session, folder);
    }

    internal static SequencerView View(StudioSession session)
    {
        SequencerView view = new(session, Path.Combine(session.ProjectRoot, "sequences", "big.seq"));
        view.Show(BigSequence());
        Grid host = new() { Width = 1600, Height = 900 };
        host.Children.Add(view);
        host.Measure(new Size(1600, 900));
        host.Arrange(new Rect(0, 0, 1600, 900));
        host.UpdateLayout();
        return view;
    }

    [Fact]
    public async Task One_frame_of_the_sequencer_while_its_playlist_plays_is_measured()
    {
        (StudioSession session, string folder) = await Project();
        double ms = 0, bytes = 0;
        try
        {
            WpfThread.Run(() =>
            {
                SequencerView view = View(session);
                for (int i = 0; i < 30; i++) Frame(view, 1 + (i / 30.0));
                const int frames = 240;
                double[] times = new double[frames];
                long before = GC.GetAllocatedBytesForCurrentThread();
                for (int i = 0; i < frames; i++)
                {
                    long start = Stopwatch.GetTimestamp();
                    Frame(view, 2 + (i * 0.01));   // about a frame of a song at 120 bpm: the line moves, the step under it changes now and then
                    times[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }

                bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)frames;
                Array.Sort(times);
                ms = times[frames / 2];
            });
        }
        finally
        {
            session.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }

        output.WriteLine(FormattableString.Invariant($"PERF-SEQUENCER 128 clips on 16 tracks: {ms:0.000} ms per frame (median of 240), {bytes:0} bytes per frame"));
        Assert.True(ms > 0);
    }

    private static void Frame(SequencerView view, double bar)
    {
        view.ShowPlayheadForPicture(bar);
        view.UpdateLayout();
    }
}
