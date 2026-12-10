using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Threading;

namespace Ample.Serendipity.Tests;

/// <summary>Perf review #9: the time of one write of a mixer pan into a big song, with the editor shown (run with AMPLE_PERF=1; the numbers go to the output).</summary>
[Trait("Category", "Benchmark")]
public sealed class MixerNotchBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    // eight mixers of twelve lanes, each lane a clip and a synth, into one mixer and the master: about 1,900 lines
    private static string BigSong()
    {
        StringBuilder s = new("composition \"big\" { ample 2  tempo 120  master-seed 1 }\n\n");
        for (int m = 1; m <= 8; m++)
        {
            for (int k = 1; k <= 12; k++)
            {
                string n = $"m{m}l{k}";
                s.Append(CultureInfo.InvariantCulture, $"midi-clip c{n} at 1 for 8 {{\n  notes \"1:0:1:{48 + k}:100 2:0:1:{50 + k}:90 3:0:2:{52 + k}:80\"\n}}\n\n");
                s.Append(CultureInfo.InvariantCulture, $"synth s{n} {{\n  wave saw\n  gain -12 dB\n  from c{n}.notes -> notes\n}}\n\n");
            }

            s.Append(CultureInfo.InvariantCulture, $"mixer m{m} {{\n  pan {string.Join(' ', Enumerable.Repeat("c", 12))}\n");
            for (int k = 1; k <= 12; k++) s.Append(CultureInfo.InvariantCulture, $"  from sm{m}l{k}.audio -> audio{k}\n");
            s.Append("}\n\n");
        }

        s.Append("mixer all {\n");
        for (int m = 1; m <= 8; m++) s.Append(CultureInfo.InvariantCulture, $"  from m{m}.audio -> audio{m}\n");
        s.Append("}\n\nmaster master {\n  from all.audio -> audio\n}\n");
        return s.ToString();
    }

    [Fact]
    public async Task One_pan_write_into_a_big_song()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_PERF") != "1") return;
        string project = Path.Combine(Path.GetTempPath(), "ample-notch-" + Guid.NewGuid().ToString("N")[..8]);
        using StudioSession session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());
        string song = BigSong();
        List<double> ms = [];
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                SongDocument doc = new(session, Path.Combine(project, "big.amplet"), song);
                Window win = new() { Width = 1200, Height = 900, Content = doc };
                win.Show();
                WpfThread.PumpUntil(() => doc.Parsed is not null);
                for (int i = 1; i <= 12; i++)
                {
                    string pans = string.Join(' ', Enumerable.Range(0, 12).Select(k => k == 0 ? i.ToString(CultureInfo.InvariantCulture) : "c"));
                    Stopwatch sw = Stopwatch.StartNew();
                    doc.SetParameter("m4", "pan", pans);   // what one notch wrote before (a whole turn writes it once now)
                    win.Dispatcher.Invoke(() => { }, DispatcherPriority.Background);   // layout and render of the editor
                    ms.Add(sw.Elapsed.TotalMilliseconds);
                }

                win.Close();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
        ms.Sort();
        output.WriteLine($"lines {song.Split('\n').Length}; one pan write: median {ms[ms.Count / 2]:F1} ms, max {ms[^1]:F1} ms, all {string.Join(" ", ms.Select(m => m.ToString("F1", CultureInfo.InvariantCulture)))}");
    }
}
