using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Segments;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A jump with a real plugin: nothing of the place before it is heard at the new one, the plugin is not started again, and many jumps take no more memory. The song is
/// longer than what quick keeps of a plugin (60 s): in the short song of the other tests no jump ever cleared the plugin. The times and the memory go to quick-proof.log.
/// </summary>
public sealed partial class ForeignPluginRealTests
{
    private const int HighNote = 82, LowNote = 45;
    private static readonly int[] Jumps = [200, 60, 120, 300];

    [QuickFact(Format = "vst3", Instrument = true)]
    public Task A_held_note_ends_at_a_jump_in_a_long_song_as_VST3() => LongSongAsync("vst3");

    [QuickFact(Format = "clap", Instrument = true)]
    public Task A_held_note_ends_at_a_jump_in_a_long_song_as_CLAP() => LongSongAsync("clap");

    // the instrument of the jumps, as its file is called
    private static readonly string Tried = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_TEST_INSTRUMENT") ?? "Surge XT";

    // a sound can lie an octave off its note: the first one of Dexed has nearly nothing at the note itself
    private static double Heard(float[] sound, long bar, int note) => Tone(sound, bar, note - 12) + Tone(sound, bar, note) + Tone(sound, bar, note + 12);

    // the first 20 bars hold a high note, the bars after them a low one
    private Task LongSongAsync(string format) => WithPluginsAsync(async (plugins, problems) =>
    {
        InstalledPlugin tone = plugins.FirstOrDefault(p => p.Kind == "instrument" && p.Foreign?.Format == format && p.Id.Contains(ForeignPlugins.Slug(Tried), StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"no {Tried} as {format}: {string.Join(" | ", problems)}");
        const int Long = 330;
        string notes = string.Join(' ', Enumerable.Range(1, Long).Select(b => FormattableString.Invariant($"{b}:0:4:{(b <= 20 ? HighNote : LowNote)}:100")));
        string song = "composition \"jumps\" { ample 4  tempo 120  master-seed 7  features { plugins on } }\n"
            + $"midi-clip line at 1 for {Long} {{\n  notes \"{notes}\"\n}}\n"
            + $"plugin-instrument tone at 1 for {Long} {{\n  plugin \"{tone.Id}\"\n  from line.notes -> notes\n}}\nmaster final {{\n  from tone.audio -> audio\n}}\n";
        string folder = Path.Combine(Path.GetTempPath(), "ample-jump-real-" + Guid.NewGuid().ToString("N"));
        IPluginInstrumentHost? host = PluginInstrumentRenderer.Host;
        TrackerLiveRacks racks = new();
        try
        {
            StandardHost.Install();
            using StudioSession studio = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Ample.Testing.RepoRoot.Folder);
            PulseOptions options = PulseOptions.Default with { Mode = PulseMode.Quick };
            List<string> log = [];
            using PulseSession session = await studio.OpenPulseAsync(song, options, line => { lock (log) log.Add(line); }, CancellationToken.None, racks);
            lock (log) Assert.Contains(log, l => l.Contains("tone plays live with its plugin", StringComparison.Ordinal));
            Ear ear = new(session, options.BufferMilliseconds);
            ear.Play(8 * Bar, 2 * Bar);
            double played = Heard(ear.Sound, 8 * Bar, HighNote);
            Assert.True(played > 0.001, $"the high note is not heard; peak {ear.Sound.Max(Math.Abs):0.00000}");
            foreach (int bar in Jumps)
            {
                long ms = ear.Play(bar * Bar, 2 * Bar);
                double high = Heard(ear.Sound, bar * Bar, HighNote), low = Heard(ear.Sound, bar * Bar, LowNote);
                Say($"jump as {format} to bar {bar + 1}: sound after {ms} ms; high note {high:0.00000} (was {played:0.00000}), low {low:0.00000}; {ear.Missing} frames too late");
                Assert.True(high < played / 100, "the note from before the jump plays on");
                Assert.True(low > 0.001, "the new place is silent");
            }

            Assert.Equal(0, ear.Missing);
        }
        finally
        {
            racks.Dispose();
            PluginInstrumentRenderer.Host = host;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    // every plugin of the test folder: it sounds, a reset makes it silent, it sounds again after every one of 31 resets, and they take no memory.
    // Whether it is the same sound is not asked here
    [RealPluginFact]
    public Task Every_plugin_is_silent_after_a_reset_and_keeps_its_memory() => WithPluginsAsync(async (plugins, problems) =>
    {
        const int Piece = 2048;
        List<string> wrong = [];
        foreach (string problem in problems) Say("left out: " + problem);
        foreach (InstalledPlugin plugin in plugins.Where(p => p.Foreign is not null))
        {
            string name = $"{plugin.Name} ({plugin.Foreign!.Format}, {plugin.Kind})";
            HashSet<int> before = [.. Glues().Select(p => p.Id)];
            using PluginProcess running = await PluginProcess.StartAsync(
                plugin, new PluginSetup(Rate, Piece, 120, 7, new Dictionary<string, double>(), null), TimeSpan.FromSeconds(60), CancellationToken.None);
            Process program = Glues().Single(p => !before.Contains(p.Id));
            float[]? noise = plugin.Kind == "effect" ? [.. Enumerable.Range(0, 2 * Piece).Select(i => (float)Math.Sin(i * i * 0.37) / 3)] : null;
            float[]? nothing = noise is null ? null : new float[2 * Piece];
            double softest = double.MaxValue, worst = 0;
            List<double> times = [];
            long memory = 0;
            for (int round = 0; round < 32; round++)
            {
                double loud = 0;
                for (int i = 0; i < 43; i++)
                {
                    JsonArray events = i == 0 && noise is null ? [PluginRender.NoteEvent(0, true, 60, 100), PluginRender.NoteEvent(0, true, 67, 100)] : [];
                    loud = Math.Max(loud, Peak(await running.ProcessAsync(Piece, events, noise, null, CancellationToken.None)));
                }

                softest = Math.Min(softest, loud);
                Stopwatch watch = Stopwatch.StartNew();
                await running.ResetAsync(CancellationToken.None);
                double left = Peak(await running.ProcessAsync(Piece, [], nothing, null, CancellationToken.None));
                times.Add(watch.Elapsed.TotalMilliseconds);
                for (int i = 0; i < 43; i++) left = Math.Max(left, Peak(await running.ProcessAsync(Piece, [], nothing, null, CancellationToken.None)));
                worst = Math.Max(worst, left);
                if (round == 1) memory = Memory(program);
            }

            double grown = (Memory(program) - memory) / 30.0 / (1 << 20);
            times.Sort();
            string sounds = $"peak {softest:0.000} in the softest round, after a reset {worst:0.000000}; a reset takes {times[times.Count / 2]:0} ms (longest {times[^1]:0})";
            Say($"{name}: {sounds}; {grown:0.0} MB more per reset");
            if (softest < 0.001) wrong.Add(name + " made no sound in a round");
            if (worst > 0.001) wrong.Add($"{name} still sounds after a reset");
            if (grown > 3) wrong.Add($"{name} takes {grown:0.0} MB more per reset");
        }

        Assert.True(wrong.Count == 0, string.Join(" | ", wrong));
    });

    private static double Peak(float[] sound)
    {
        Assert.True(Array.TrueForAll(sound, float.IsFinite), "a sample is no number");
        return sound.Max(v => (double)Math.Abs(v));
    }

    private static long Memory(Process program)
    {
        program.Refresh();
        return program.PrivateMemorySize64;
    }
}
