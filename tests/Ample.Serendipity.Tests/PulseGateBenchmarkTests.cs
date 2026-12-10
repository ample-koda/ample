using System.Diagnostics;
using System.IO;
using System.Text;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Where the time to the first Pulse sound goes when the project builds something else (the build gate): the pass alone with an empty and a full cache,
/// and the pass started while a full build of the song (Build, Fuse after an edit) is running. Set AMPLE_GATE_BENCH=1 to run it; it prints numbers only.
/// </summary>
[Trait("Category", "Benchmark")]
public sealed class PulseGateBenchmarkTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Fact]
    public async Task The_pulse_pass_and_a_running_build()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_GATE_BENCH") != "1") return;
        int voices = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_GATE_VOICES"), out int v) && v > 0 ? v : 8;
        int bars = int.TryParse(Environment.GetEnvironmentVariable("AMPLE_GATE_BARS"), out int b) && b > 0 ? b : 64;
        string folder = Path.Combine(Path.GetTempPath(), "ample-gatebench-" + Guid.NewGuid().ToString("N"));
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
            string song = Song(voices, bars, 1);
            AmpleDocument parsed = session.Parse(song);
            Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
            IReadOnlyCollection<(string Block, string Output)> notes = FuseChainHost.NotesOf(parsed);

            Stopwatch clock = Stopwatch.StartNew();
            PulsePass? pass = await session.PulsePassAsync(session.FirstSong, song, notes);
            Say($"GATE pass alone, empty cache: {clock.ElapsedMilliseconds} ms ({pass?.Notes.Count} note outputs)");

            clock.Restart();
            pass = await session.PulsePassAsync(session.FirstSong, song, notes);
            Say($"GATE pass alone, full notes: {clock.ElapsedMilliseconds} ms");

            clock.Restart();
            BuildOutcome full = await session.BuildAsync(session.FirstSong, song);
            Say($"GATE full build alone, empty cache: {clock.ElapsedMilliseconds} ms ({full.Message})");
            full.Audio?.Dispose();

            // another text (a seed): the build renders again, the pass is started while it runs
            foreach (int seed in new[] { 2, 3 })
            {
                string next = Song(voices, bars, seed);
                IReadOnlyCollection<(string, string)> nextNotes = FuseChainHost.NotesOf(session.Parse(next));
                Stopwatch whole = Stopwatch.StartNew();
                Task<BuildOutcome> building = Task.Run(() => session.BuildAsync(session.FirstSong, next));
                await Task.Delay(300);
                Stopwatch passClock = Stopwatch.StartNew();
                PulsePass? during = await Task.Run(() => session.PulsePassAsync(session.FirstSong, next, nextNotes));
                long passMs = passClock.ElapsedMilliseconds;
                BuildOutcome outcome = await building;
                outcome.Audio?.Dispose();
                Say($"GATE seed {seed}: pass started 300 ms into a full build took {passMs} ms; the build took {whole.ElapsedMilliseconds} ms "
                    + $"({outcome.Message}); notes {during?.Notes.Count}");
            }
        }
        finally
        {
            try
            {
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    private void Say(string line) => output.WriteLine(line);

    // voices synths with their own clip and reverb, summed by one mixer; the seed changes what every voice renders
    private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;

    internal static string Song(int voices, int bars, int seed)
    {
        StringBuilder s = new();
        s.AppendLine(Inv, $"composition \"gate\" {{ ample 1  tempo 120  master-seed {seed} }}");
        for (int i = 1; i <= voices; i++)
        {
            int pitch = 48 + ((i * 5) + seed) % 24;
            s.AppendLine(Inv, $"midi-clip c{i} at 1 for {bars} {{");
            s.AppendLine(Inv, $"  notes 1:0:2:{pitch}:100 2:0:2:{pitch + 7}:90 3:0:1:{pitch + 4}:110 4:2:2:{pitch + 12}:100");
            s.AppendLine("}");
            s.AppendLine(Inv, $"synth s{i} {{");
            s.AppendLine(Inv, $"  from c{i}.notes -> notes");
            s.AppendLine("}");
            s.AppendLine(Inv, $"reverb r{i} {{");
            s.AppendLine(Inv, $"  from s{i}.audio -> audio");
            s.AppendLine("}");
        }

        s.AppendLine("mixer mix {");
        s.AppendLine(Inv, $"  inputs {voices}");
        for (int i = 1; i <= voices; i++) s.AppendLine(Inv, $"  from r{i}.audio -> audio{i}");
        s.AppendLine("}");
        s.AppendLine("master final {");
        s.AppendLine("  from mix.audio -> audio");
        s.AppendLine("}");
        return s.ToString();
    }
}
