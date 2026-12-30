using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Engine.Segments;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>
/// A real plugin in Pulse quick (S9 of plan/pulse/speed-plan.md): the plugin plays live, without a gap, through jumps, an edit, the end of the song and a Stop while it does not
/// answer. The sound goes through the voice of the Studio at the speed of a sound device, without a device. Every step is written at once, with the time, to quick-proof.log in
/// AMPLE_PLUGIN_TEST_DIR and to the test output.
/// </summary>
public sealed partial class ForeignPluginRealTests
{
    private const int Rate = 44100, Bar = 2 * Rate;   // 4 beats at tempo 120
    private const int Bars = 8;
    // Surge XT lets its oscillators drift, so the last echo falls below the limit of the master's tail a little earlier or later in every run (measured: 2 ms at most)
    private const long TailMargin = Rate / 10;

    private readonly Stopwatch clock = Stopwatch.StartNew();

    /// <summary>Skipped, with the reason, for each file of Surge XT that the test needs and that is not there.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class QuickFactAttribute : FactAttribute
    {
        public string Format { get; set; } = "vst3";

        public bool Instrument { get; set; }

        public bool Effect { get; set; }

        public override string? Skip
        {
            get => base.Skip ?? Missing();
            set => base.Skip = value;
        }

        private string? Missing()
        {
            if (Dir is null) return "AMPLE_PLUGIN_TEST_DIR is not set (plugins/ and glue/ inside)";
            string plugins = Path.Combine(Dir, "plugins");
            string[] want = [.. new[] { Instrument ? Tried + "." + Format : null, Effect ? "Surge XT Effects." + Format : null }.OfType<string>()];
            string[] none = [.. want.Where(f => !Directory.Exists(plugins) || !Directory.EnumerateFileSystemEntries(plugins, f, SearchOption.AllDirectories).Any())];
            return none.Length == 0 ? null : $"{string.Join(" and ", none)} not found in {plugins}";
        }
    }

    [QuickFact(Format = "vst3", Instrument = true)]
    public Task Quick_plays_Surge_XT_as_VST3_live() => QuickPlaysAsync("vst3", instrument: true, effect: false);

    [QuickFact(Format = "clap", Instrument = true)]
    public Task Quick_plays_Surge_XT_as_CLAP_live() => QuickPlaysAsync("clap", instrument: true, effect: false);

    [QuickFact(Format = "vst3", Effect = true)]
    public Task Quick_plays_Surge_XT_Effects_as_VST3_live() => QuickPlaysAsync("vst3", instrument: false, effect: true);

    [QuickFact(Format = "clap", Effect = true)]
    public Task Quick_plays_Surge_XT_Effects_as_CLAP_live() => QuickPlaysAsync("clap", instrument: false, effect: true);

    [QuickFact(Format = "vst3", Instrument = true, Effect = true)]
    public Task Quick_plays_both_as_VST3_live() => QuickPlaysAsync("vst3", instrument: true, effect: true);

    [QuickFact(Format = "clap", Instrument = true, Effect = true)]
    public Task Quick_plays_both_as_CLAP_live() => QuickPlaysAsync("clap", instrument: true, effect: true);

    [QuickFact(Format = "vst3", Instrument = true)]
    public Task A_knob_of_Surge_XT_as_VST3_turns_the_plugin_that_Quick_plays() => KnobReachesQuickAsync("vst3");

    [QuickFact(Format = "clap", Instrument = true)]
    public Task A_knob_of_Surge_XT_as_CLAP_turns_the_plugin_that_Quick_plays() => KnobReachesQuickAsync("clap");

    // a held note: the volume of the plugin is turned down in its window, and then the song says it is up again. One program does it all
    private Task KnobReachesQuickAsync(string format) => WithPluginAsync(
        "surge-xt",
        async plugin =>
        {
            PluginParam volume = plugin.Params.Single(p => p.Name == "Global Volume");
            SpecData spec = Ample.Docs.SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
            string text = FormattableString.Invariant($"plugin-instrument p {{\n  plugin \"{plugin.Id}\"\n  settings {{\n    {volume.Id} {volume.Max}\n  }}\n}}\n");
            byte[] notes = System.Text.Encoding.UTF8.GetBytes("{\"notes\":[{\"bar\":1,\"pitch\":60,\"beat\":0,\"beats\":16,\"velocity\":100}]}");
            RenderRequest request = new(Parser.Parse(text, spec).Blocks.Single(), spec.Templates["plugin-instrument"], Rate, Bar, 1, 4, new HashSet<int> { 1, 2, 3, 4 },
                new Dictionary<string, byte[]> { ["notes"] = notes }, 5, NoProject);
            HashSet<int> before = [.. Glues().Select(p => p.Id)];
            using IContinuousRun run = await new StandardRenderer(plugin).StartRunAsync(request, CancellationToken.None);
            run.Begin(request, 4 * Bar, 0);
            Heard(5);   // a Surge XT that just started is louder in its first piece (measured: 0.43, then 0.27)
            float loud = Heard(20);
            PluginFollow.Turned(NoProject, "p", volume.WireKey, volume.Min + ((volume.Max - volume.Min) * 0.3));
            Heard(5);   // it slides there
            float soft = Heard(10);
            Assert.True(run.Retune(request, same: true), "the plugin must be started again");
            run.Begin(request, 4 * Bar, 0);
            Heard(5);
            float again = Heard(20);
            Say(FormattableString.Invariant($"{format}: volume up {loud:0.000}, turned down {soft:0.000}, up by the song {again:0.000}"));
            Assert.True(loud > 5 * soft, "the knob does nothing");
            Assert.InRange(again / loud, 0.9, 1.1);
            Assert.Single(Glues(), p => !before.Contains(p.Id));

            float Heard(int pieces) => Enumerable.Range(0, pieces).Max(_ => run.Play(null, null).Max(Math.Abs));
        },
        format);

    private Task QuickPlaysAsync(string format, bool instrument, bool effect) => WithPluginsAsync(async (plugins, problems) =>
    {
        InstalledPlugin Find(string kind) => plugins.FirstOrDefault(p => p.Kind == kind && p.Foreign?.Format == format && p.Id.Contains("surge-xt", StringComparison.Ordinal))
            ?? throw new InvalidOperationException($"no {kind} of Surge XT as {format}: {string.Join(" | ", problems)} / {string.Join(", ", plugins.Select(p => $"{p.Id} ({p.Kind})"))}");
        string source = instrument ? $"plugin-instrument tone at 1 for {Bars} {{\n  plugin \"{Find("instrument").Id}\"\n" : $"piano tone at 1 for {Bars} {{\n";
        string after = effect ? $"plugin-effect room {{\n  plugin \"{Find("effect").Id}\"\n  from tone.audio -> audio\n}}\n" : string.Empty;
        // a plugin block ends with its bars, so what rings on after the song is the soft delay; it is too soft to hide a gap of the plugin (Heard asks half of the level)
        string Song(int fifth) => $"composition \"quick\" {{ ample 4  tempo 120  master-seed 7  features {{ plugins on }} }}\n"
            + $"midi-clip line at 1 for {Bars} {{\n  notes \"1:0:4:57:100 2:0:4:60:100 3:0:4:64:100 4:0:4:57:100 5:0:4:{fifth}:100 6:0:4:60:100 7:0:4:64:100 8:0:4:57:100\"\n}}\n"
            + $"{source}  from line.notes -> notes\n}}\n{after}delay later {{\n  time 300 ms\n  feedback 40 %\n  mix 20 %\n  from {(effect ? "room" : "tone")}.audio -> audio\n}}\n"
            + "master final {\n  from later.audio -> audio\n}\n";
        string[] live = [.. new[] { instrument ? "tone" : null, effect ? "room" : null }.OfType<string>()];

        string folder = Path.Combine(Path.GetTempPath(), "ample-quick-real-" + Guid.NewGuid().ToString("N"));
        IPluginInstrumentHost? host = PluginInstrumentRenderer.Host;
        HashSet<int> before = [.. Glues().Select(p => p.Id)];
        Process[] Mine() => [.. Glues().Where(p => !before.Contains(p.Id))];
        TrackerLiveRacks racks = new();
        try
        {
            StandardHost.Install();
            using StudioSession studio = await StudioSession.OpenAsync(Path.Combine(folder, "project"), Ample.Testing.RepoRoot.Folder);
            Say($"--- {format}: {string.Join(" and ", live)}");
            float[] want;   // built in a project of its own: a block that has its take plays that and not its plugin
            using (StudioSession other = await StudioSession.OpenAsync(Path.Combine(folder, "built"), Ample.Testing.RepoRoot.Folder)) want = await BuiltAsync(other, Song(57));
            Say($"build: {want.Length / (double)Rate:0.00} s, the song ends at {Bars * Bar / (double)Rate:0.00} s, peak {want.Max(Math.Abs):0.000}");
            Assert.True(want.Length > (Bars * Bar) + (Rate / 2), "nothing rings on after the song");
            Assert.True(SpinWait.SpinUntil(() => Mine().Length == 0, TimeSpan.FromSeconds(20)), "a plugin of the build still runs");

            // 1. live, with sound; 2. no gap
            ConcurrentQueue<string> log = new();
            PulseOptions options = PulseOptions.Default with { Mode = PulseMode.Quick };
            Task<PulseSession> OpenAsync(string song) => studio.OpenPulseAsync(song, options, log.Enqueue, CancellationToken.None, racks);
            PulseSession session = await OpenAsync(Song(57));
            foreach (string line in log) Say("log: " + line);
            foreach (string block in live) Assert.Contains(log, l => l.Contains($"{block} plays live with its plugin", StringComparison.Ordinal));
            Assert.Equal(live.Length, Mine().Length);
            Ear ear = new(session, options.BufferMilliseconds);
            Say($"1. live; first sound after {ear.Play(0, (2 * Bar) + Rate)} ms");
            Heard(ear, want, 0, 2 * Bar, "2. bars 1 and 2");

            // 3. two jumps
            Say($"3. jump to bar 7: sound after {ear.Play(6 * Bar, Rate)} ms");
            Heard(ear, want, (6 * Bar) + 4410, (6 * Bar) + Rate, "3. bar 7");
            Say($"3. jump back to bar 2: sound after {ear.Play(Bar + 1234, Bar)} ms");
            Heard(ear, want, Bar + 5644, (2 * Bar) + 1234, "3. bar 2");

            // 4. another note in bar 5 while the sound goes on. The sound before the edit plays on while the song after it opens, so for a while there are two of each plugin
            const int edited = 62;
            using CancellationTokenSource ready = new();
            Task playing = Task.Run(() => ear.Play(null, 3 * Bar, ready.Token));
            long asked = clock.ElapsedMilliseconds;
            PulseSession second = await OpenAsync(Song(edited));
            Say($"4. the edited song is open after {clock.ElapsedMilliseconds - asked} ms; {Mine().Length} programs run");
            Assert.InRange(Mine().Length, live.Length, 2 * live.Length);
            await ready.CancelAsync();
            await playing;
            Assert.Equal(0, ear.Missing);
            Ear next = new(second, options.BufferMilliseconds);
            long place = Math.Min(session.Input.Position, 4 * Bar);
            Say($"4. from {place / (double)Bar:0.00} bars on the new text; sound after {next.Play(place, (5 * Bar) - place)} ms");
            await Task.Run(session.Dispose);
            double had = Tone(want, 4 * Bar, edited), has = Tone(next.Sound, 4 * Bar, edited);
            Say($"4. note {edited} in bar 5: {had:0.00000} before, {has:0.00000} now; gap {next.Missing} frames");
            Assert.Equal(0, next.Missing);
            Assert.True(has > 5 * had, "the new note is not heard");

            // the plugins that the first song left go on with the next edit: no more programs
            PulseSession third = await OpenAsync(Song(65));
            await Task.Run(second.Dispose);
            Say($"4. after one more edit {Mine().Length} programs run");
            Assert.InRange(Mine().Length, live.Length, 2 * live.Length);

            // 5. the end
            Ear last = new(third, options.BufferMilliseconds) { Paced = false };
            last.Play((Bars - 1) * Bar, long.MaxValue);
            Say($"5. quick ends at {third.TailEnd / (double)Rate:0.000} s, the build at {want.Length / (double)Rate:0.000} s");
            Assert.NotNull(third.TailEnd);
            Assert.InRange(third.TailEnd.Value, want.Length - TailMargin, want.Length + TailMargin);

            // 6. Stop while the plugins do not answer, in the order of the Studio: the session in the background, the plugins that wait on this thread
            PulseSession hangs = await OpenAsync(Song(67));
            await Task.Run(third.Dispose);
            Process[] stuck = Mine();
            foreach (Process p in stuck) Assert.Equal(0, NtSuspendProcess(p.Handle));
            hangs.Input.Seek(6 * Bar);   // a place that was not made: the plugin is asked for it
            Ear silent = new(hangs, options.BufferMilliseconds);
            silent.Play(6 * Bar, 1, new CancellationTokenSource(1000).Token);
            long stop = clock.ElapsedMilliseconds;
            Task closing = Task.Run(hangs.Dispose);
            racks.Dispose();
            long window = clock.ElapsedMilliseconds - stop;
            Say($"6. Stop came back after {window} ms with {stuck.Length} programs that do not answer");
            await closing.WaitAsync(TimeSpan.FromSeconds(60));
            long closed = clock.ElapsedMilliseconds - stop;
            bool ended = SpinWait.SpinUntil(() => Mine().Length == 0, TimeSpan.FromSeconds(20));
            Say($"6. closed after {closed} ms; every program has ended after {clock.ElapsedMilliseconds - stop} ms: {ended}");
            Assert.True(window < 500, "Stop waited for a plugin");
            // 5 seconds for the piece the plugin was asked for, 1.5 to end each program
            Assert.InRange(closed, 0, 5000 + (live.Length * 1500) + 3000);
            Assert.True(ended, "a program of a plugin still runs");
        }
        finally
        {
            racks.Dispose();
            foreach (Process p in Mine()) p.Kill();   // only those this test started
            PluginInstrumentRenderer.Host = host;
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    });

    [DllImport("ntdll.dll")]
    private static extern int NtSuspendProcess(nint process);

    // the plugin programs this test program started: those of another run, or of a Studio, are not counted and not stopped
    private static Process[] Glues() => [.. Process.GetProcessesByName("ample-plugin-glue").Where(p => ParentOf(p) == Environment.ProcessId)];

    private static long ParentOf(Process process)
    {
        try
        {
            nint[] facts = new nint[6];   // PROCESS_BASIC_INFORMATION: the last one is the program that started it
            return NtQueryInformationProcess(process.Handle, 0, facts, facts.Length * nint.Size, out _) == 0 ? facts[5] : 0;
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return 0;   // it has ended, or it belongs to somebody else
        }
    }

    [DllImport("ntdll.dll")]
    private static extern int NtQueryInformationProcess(nint process, int kind, [Out] nint[] facts, int length, out int got);

    private void Say(string text)
    {
        string line = $"{clock.Elapsed.TotalSeconds,8:0.000} {text}";
        output.WriteLine(line);
        File.AppendAllText(Path.Combine(Dir!, "quick-proof.log"), $"{DateTime.Now:HH:mm:ss} {line}{Environment.NewLine}");
    }

    private static async Task<float[]> BuiltAsync(StudioSession studio, string song)
    {
        BuildOutcome outcome = await studio.BuildAsync(studio.FirstSong, song);
        Assert.True(outcome.Audio is not null, outcome.Message);
        using MemoryStream wav = new();
        await using (outcome.Audio) await outcome.Audio.CopyToAsync(wav);
        return FloatTake.Decode(wav.ToArray()).Left;
    }

    // every twentieth of a second: where the build has sound the ear has it too, at a like level (two runs of Surge XT are never the same samples), and no frame came too late
    private void Heard(Ear ear, float[] want, long from, long to, string what)
    {
        const int Window = Rate / 20;
        double least = double.MaxValue;
        int loud = 0;
        for (long at = from; at + Window <= to; at += Window)
        {
            double built = Level(want, at, Window);
            if (built < 0.003) continue;
            loud++;
            least = Math.Min(least, Level(ear.Sound, at, Window) / built);
        }

        Say($"{what}: {loud} windows with sound, the softest has {least:0.00} of the level of the build; {ear.Missing} frames came too late");
        Assert.True(loud > (to - from) / Window / 2, "the build is silent here");
        Assert.Equal(0, ear.Missing);
        Assert.True(least > 0.5, "a silent piece where the build has sound");
    }

    private static double Level(float[] sound, long at, int count) => Math.Sqrt(sound.AsSpan((int)at, count).ToArray().Average(v => (double)v * v));

    // how much of a note there is in the middle of a bar (Goertzel over one second)
    private static double Tone(float[] sound, long bar, int note)
    {
        double turn = 2 * Math.PI * 440 * Math.Pow(2, (note - 69) / 12.0) / Rate, re = 0, im = 0;
        for (int i = 0; i < Rate; i++)
        {
            double v = sound[bar + (Bar / 4) + i] * (0.5 - (0.5 * Math.Cos(2 * Math.PI * i / Rate)));
            re += v * Math.Cos(turn * i);
            im += v * Math.Sin(turn * i);
        }

        return Math.Sqrt((re * re) + (im * im)) / Rate;
    }

    // listens as the output of the Studio does: ten milliseconds at a time, at the speed of the sound, and keeps what it heard at its place in the song
    private sealed class Ear(PulseSession session, int reserve)
    {
        private const int Piece = Rate / 100;
        private readonly SegmentVoice voice = new(session.Input, session.SampleRate, session.SampleRate, 2, reserve);

        public float[] Sound { get; } = new float[session.Input.Length];

        public long Missing { get; private set; }

        public bool Paced { get; init; } = true;

        // plays from a place, or goes on; gives the milliseconds until the first sound
        public long Play(long? place, long frames, CancellationToken token = default)
        {
            Stopwatch watch = Stopwatch.StartNew();
            if (place is { } to) voice.Seek(to);
            float[] buffer = new float[2 * Piece];
            long got = 0, first = -1, rendered = 0, at = place ?? session.Input.Position;
            while (got < frames && !(got > 0 && session.Input.Finished) && !token.IsCancellationRequested)
            {
                Array.Clear(buffer);
                voice.Render(buffer, Piece);
                long moved = session.Input.Position - at;   // until the jump is taken over it still says the old place
                int n = moved is > 0 and <= Piece ? (int)moved : 0;
                for (int f = 0; f < n; f++) Sound[at + f] = buffer[2 * f];
                (at, got) = (at + n, got + n);
                if (n > 0 && first < 0) first = watch.ElapsedMilliseconds;
                if (first < 0)
                {
                    if (watch.Elapsed > TimeSpan.FromSeconds(60)) throw new TimeoutException(session.Failure ?? $"no sound at {at}");
                    Thread.Sleep(2);   // test-pattern-ok: it is the sound device, which asks again until a real plugin program has answered
                    continue;
                }

                rendered += Piece;
                if (n < Piece && !session.Input.Finished && got < frames && Paced) Missing += Piece - n;
                if (!Paced && n == 0) Thread.Sleep(1);   // test-pattern-ok: the same, without the speed of the sound
                // test-pattern-ok: a sound device takes the sound at its own speed, and a gap is only there at that speed; the test runs only with a real plugin
                while (Paced && first + (1000 * rendered / Rate) > watch.ElapsedMilliseconds) Thread.Sleep(1);
            }

            return first;
        }
    }
}
