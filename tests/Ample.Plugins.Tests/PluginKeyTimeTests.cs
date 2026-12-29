using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The time from a key to its sound with real plugins, in parts. It is a measurement and not a check, so it is skipped unless <c>AMPLE_PLUGIN_KEY_TIME</c> names a folder
/// with <c>plugins/</c> and <c>glue/</c>; the table goes to <c>key-time.md</c> there. The output device is a clock here: what a device and its driver add is not in it.
/// </summary>
[Collection("ProcessWide")]
public sealed class PluginKeyTimeTests
{
    private const int Rate = 44100, Presses = 40;
    private static readonly string? Dir = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_KEY_TIME");

    private static readonly string[] Columns =
    [
        "Plugin", "Format", "Device buffer", "Wait for a block", "Glue and plugin, one block", "Reported latency", "From the note to the first sound in the plugin", "Lead",
        "Key to sound", "Late buffers", "Silent for a second (of which the note never left)",
    ];

    private sealed class MeasureFactAttribute : FactAttribute
    {
        public override string? Skip
        {
            get => base.Skip ?? (Dir is null ? "a measurement: AMPLE_PLUGIN_KEY_TIME is not set (a folder with plugins/ and glue/)" : null);
            set => base.Skip = value;
        }
    }

    // notes when a block with a new note went to the plugin and how long each answer took
    private sealed class Timed(IPluginEffectBlocks inner) : IPluginEffectBlocks
    {
        public List<(long Sent, double Ms, bool On, int Onset)> Blocks { get; } = [];

        public int Latency => inner.Latency;

        public int Tail => inner.Tail;

        public bool SharedEditor => inner.SharedEditor;

        public IReadOnlyList<float[]> LastAux => inner.LastAux;

        public int AuxBuses => inner.AuxBuses;

        public Task<float[]> ProcessAsync(int frames, JsonArray events, CancellationToken cancellationToken) => ProcessAsync(frames, events, null, null, cancellationToken);

        public async Task<float[]> ProcessAsync(int frames, JsonArray events, float[]? input, float[]? key, CancellationToken cancellationToken)
        {
            bool on = events.ToJsonString().Contains("\"type\":\"on\"", StringComparison.Ordinal);
            long sent = Stopwatch.GetTimestamp();
            float[] audio = await inner.ProcessAsync(frames, events, input, key, cancellationToken).ConfigureAwait(false);
            double ms = Stopwatch.GetElapsedTime(sent).TotalMilliseconds;
            lock (Blocks) Blocks.Add((sent, ms, on, OnsetOf(audio)));
            return audio;
        }

        public Task ResetAsync(CancellationToken cancellationToken) => inner.ResetAsync(cancellationToken);

        public Task<byte[]?> GetStateAsync(CancellationToken cancellationToken) => inner.GetStateAsync(cancellationToken);

        public void Dispose() => inner.Dispose();
    }

    [MeasureFact]
    public async Task The_time_from_a_key_to_its_sound_in_parts()
    {
        string? folders = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS"), glue = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
        try
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(Dir!, "scan-folders.json"));
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(Dir!, "glue"));
            using IDisposable all = PluginApprovals.AllowAllHere();
            ForeignPlugins.SetFolders([Path.Combine(Dir!, "plugins")]);
            (IReadOnlyList<InstalledPlugin> found, IReadOnlyList<string> problems) = PluginCatalog.Scan();
            List<InstalledPlugin> plugins = [.. found.Where(p => p.Kind == "instrument" && p.Foreign is not null)];
            Assert.True(plugins.Count > 0, string.Join(" | ", problems));
            string file = Path.Combine(Dir!, "key-time.md");
            File.AppendAllText(file, "| " + string.Join(" | ", Columns) + " |\n|" + string.Concat(Columns.Select(_ => "---|")) + "\n");
            foreach (InstalledPlugin plugin in plugins)
            {
                foreach ((int buffer, bool small) in new[] { (128, false), (128, true), (480, false), (480, true) }) File.AppendAllText(file, await RowAsync(plugin, buffer, small) + "\n");
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", folders);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glue);
            PluginCatalog.Scan();
            PluginSharedKeys.ShortDelay = false;
        }
    }

    private static async Task<string> RowAsync(InstalledPlugin plugin, int buffer, bool small)
    {
        PluginSharedKeys.ShortDelay = small;
        PluginSetup setup = new(Rate, 512, 120, 1, new Dictionary<string, double>(), null) { Live = true };
        Timed timed = new(new ProcessBlocks(await PluginProcess.StartAsync(plugin, setup, TimeSpan.FromSeconds(60), CancellationToken.None)));
        using PluginLiveSession session = new(new PluginSessionKey("time", "p", plugin.PrintName, plugin.Version, "1"), timed);
        using PluginSharedKeys keys = new("time", "p", _ => session, Rate, 256);   // as the Studio makes them
        Assert.True(SpinWait.SpinUntil(() => keys.IsReady, TimeSpan.FromSeconds(20)));
        List<double> wait = [], total = [], answer = [], onset = [];
        List<int> lead = [];
        int silent = 0, unsent = 0, before = 0;
        float[] sound = new float[buffer * 2];
        double step = Stopwatch.Frequency * (double)buffer / Rate;
        long start = Stopwatch.GetTimestamp(), index = 0;

        // one buffer of the device at its time; the first sample that sounds, in stopwatch ticks, or -1
        long Next()
        {
            long at = start + (long)(index++ * step);
            while (Stopwatch.GetTimestamp() < at) Thread.SpinWait(50);
            keys.Render(sound, buffer);
            int first = Array.FindIndex(sound, x => Math.Abs(x) > 1e-5f);
            return first < 0 ? -1 : at + (long)(first / 2 * (double)Stopwatch.Frequency / Rate);
        }

        for (int press = 0; press < Presses; press++)
        {
            // silence first: the note before it is gone
            for (int quiet = 0; quiet < Rate / 4 / buffer;) quiet = Next() < 0 ? quiet + 1 : 0;
            lock (timed.Blocks) timed.Blocks.Clear();
            // a key comes at any moment inside a buffer
            long until = start + (long)((index - 1 + (((press * 0.618) % 1) * 0.95)) * step);
            while (Stopwatch.GetTimestamp() < until) Thread.SpinWait(50);
            long pressed = Stopwatch.GetTimestamp();
            keys.NoteOn(60, 110, pressed);
            long heard = -1;
            for (int i = 0; heard < 0 && i < Rate / buffer; i++) heard = Next();
            if (heard < 0)
            {
                silent++;
                lock (timed.Blocks) unsent += timed.Blocks.Any(b => b.On) ? 0 : 1;
                keys.NoteOff(60, Stopwatch.GetTimestamp());
                continue;
            }

            lock (timed.Blocks)
            {
                int on = timed.Blocks.FindIndex(b => b.On);
                if (on < 0)
                {
                    before++;   // the PC stood still for a moment: this is the end of the note before it, and the press is not counted
                    keys.NoteOff(60, Stopwatch.GetTimestamp());
                    continue;
                }

                total.Add(Ms(heard - pressed));
                lead.Add((int)keys.DelayFrames);
                wait.Add(Ms(timed.Blocks[on].Sent - pressed));
                int first = timed.Blocks.FindIndex(on, b => b.Onset >= 0);
                if (first >= 0) onset.Add((((first - on) * (small ? 64 : 128)) + timed.Blocks[first].Onset) * 1000.0 / Rate);
                answer.AddRange(timed.Blocks.Skip(on).Select(b => b.Ms));
            }

            for (int i = 0; i < Rate / 10 / buffer; i++) _ = Next();
            keys.NoteOff(60, Stopwatch.GetTimestamp());
        }

        Assert.True(total.Count > Presses / 2, plugin.Id + " sounds without a note, so its answer to a note cannot be timed");
        string size = string.Create(CultureInfo.InvariantCulture, $"{buffer} ({buffer * 1000.0 / Rate:0.0} ms), {(small ? "short" : "normal")}");
        string[] cells =
        [
            plugin.Name + " " + plugin.Version, plugin.Foreign!.Format, size, Text(wait), Text(answer), timed.Latency.ToString(CultureInfo.InvariantCulture), Text(onset),
            Text([.. lead.Select(l => l * 1000.0 / Rate)]), Text(total), keys.Underruns.ToString(CultureInfo.InvariantCulture), $"{silent} ({unsent}) of {Presses}, {before} not counted",
        ];
        return "| " + string.Join(" | ", cells) + " |";
    }

    private static int OnsetOf(float[] audio) => Array.FindIndex(audio, x => Math.Abs(x) > 1e-5f) is >= 0 and int at ? at / 2 : -1;

    private static double Ms(long ticks) => ticks * 1000.0 / Stopwatch.Frequency;

    // the middle one, and the one that 95 of 100 stay under
    private static string Text(List<double> values)
    {
        if (values.Count == 0) return "-";
        values.Sort();
        return string.Create(CultureInfo.InvariantCulture, $"{values[values.Count / 2]:0.0} ms (95%: {values[(int)(values.Count * 0.95)]:0.0})");
    }
}
