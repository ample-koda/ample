using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Audio.Live;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// The table of <c>plan/sound-levels.md</c>: how loud every sound of the keys is, live and after Keep and a build. It runs only when AMPLE_LEVELS_OUT names the file
/// to write (it reads the General MIDI pack of the machine and builds songs).
/// </summary>
public sealed class LevelsTable : IAsyncLifetime
{
    private const int Rate = 48000;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-levels-" + Guid.NewGuid().ToString("N"));
    private StudioSession? session;

    /// <summary>What was measured of a sound.</summary>
    internal sealed record Heard(double? Lufs, double Peak);

    /// <summary>Runs the table when it is asked for.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class AskedFactAttribute : FactAttribute
    {
        public AskedFactAttribute()
        {
            if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPLE_LEVELS_OUT"))) Skip = "writes a table: set AMPLE_LEVELS_OUT to the file";
        }
    }

    public async Task InitializeAsync()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_LEVELS_OUT") is { Length: > 0 }) session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
    }

    public Task DisposeAsync()
    {
        session?.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        return Task.CompletedTask;
    }

    /// <summary>Plays each note alone for a second, and lets it ring for one more.</summary>
    internal static Heard Play(LiveEngine engine, IReadOnlyList<int> notes, int rate, long ticksPerSecond = 0, int velocity = SoundLevel.Velocity)
    {
        long second = ticksPerSecond == 0 ? rate : ticksPerSecond, time = second;
        List<double?> loud = [];
        double peak = 0;
        float[] piece = new float[960];
        foreach (int note in notes)
        {
            double[] l = new double[rate], r = new double[rate];
            engine.NoteOn(1, note, velocity, time);
            for (int at = 0; at < rate * 2; at += 480)
            {
                if (at == rate) engine.NoteOff(1, note, time);
                time += 480 * second / rate;
                Array.Clear(piece);
                engine.Render(piece, 480, 2, time);
                if (at >= rate) continue;
                for (int i = 0; i < 480; i++) (l[at + i], r[at + i]) = (piece[i * 2], piece[(i * 2) + 1]);
            }

            engine.AllOff(time);
            loud.Add(SoundLevel.Momentary(l, r, rate));
            peak = Math.Max(peak, Math.Max(l.Max(Math.Abs), r.Max(Math.Abs)));
        }

        return new Heard(SoundLevel.Of(loud), 20 * Math.Log10(Math.Max(peak, 1e-9)));
    }

    /// <summary>The parameters of a <c>gm</c> block at a gain, as Keep writes them.</summary>
    internal static IReadOnlyList<(string Name, string Value)> BlockOf(LiveSoundFontChoice font, double gain) =>
    [
        ("file", font.File), ("program", font.Program.ToString(CultureInfo.InvariantCulture)), ("channel", font.Drum ? "9" : "0"), ("level", "raw"),
        ("gain", gain.ToString("0.##", CultureInfo.InvariantCulture)),
    ];

    private static string Row(string name, params Heard?[] all) =>
        "| " + name + " | " + string.Join(" | ", all.Select(h => h is null ? "- | -" : string.Create(CultureInfo.InvariantCulture, $"{h.Lufs:0.0} | {h.Peak:0.0}"))) + " |";

    [AskedFact]
    public async Task Write()
    {
        string path = Environment.GetEnvironmentVariable("AMPLE_LEVELS_OUT")!;
        void Say(string line) => File.AppendAllText(path, line + "\n");
        Say("## Own sound: peak of a reference note (now), and even");
        for (int p = -1; p < 128; p++)
        {
            LiveSoundFontChoice choice = (p < 0 ? LiveSounds.Kit() : LiveSounds.Own(p)).Font!;
            IReadOnlyList<int> notes = p < 0 ? SoundLevel.Hits : SoundLevel.Notes;
            if (LiveSoundFont.Load(choice, Spec.Templates["gm"], string.Empty, Rate, Rate) is not { } now) throw new InvalidOperationException("no General MIDI pack");
            Stopwatch clock = Stopwatch.StartNew();
            LiveSoundFont even = LiveSoundFont.Load(choice with { Even = true }, Spec.Templates["gm"], string.Empty, Rate, Rate)!;
            string took = clock.ElapsedMilliseconds.ToString(CultureInfo.InvariantCulture);
            Say(Row(p < 0 ? "kit" : $"{p} {GmPrograms.NameOf(p)}", Play(now, notes, Rate), Play(even, notes, Rate)) + $" {now.RawGain:0.0} | {even.RawGain:0.0} | {took} ms |");
        }

        const string Clip = "midi-clip tune at 1 for 6 {\n  notes 1:0:2:48:90 3:0:2:60:90 5:0:2:72:90\n}\n\n";   // at 120 a beat is half a second: each a second, alone
        const string Hits = "midi-clip tune at 1 for 6 {\n  notes 1:0:2:36:90 3:0:2:38:90 5:0:2:42:90\n}\n\n";
        static string Synth(string wave, int a, int d, int s, int r, int detune, int cutoff, int gain) =>
            $"  wave {wave}\n  attack {a} ms\n  decay {d} ms\n  sustain {s}\n  release {r} ms\n  detune {detune}\n  cutoff {cutoff} Hz\n  gain {gain} dB\n";
        (string Name, string Type, string Values)[] sounds =
        [
            ("synth", "synth", string.Empty), ("bass", "bass", string.Empty), ("piano", "piano", string.Empty), ("guitar", "guitar", string.Empty),
            ("mda-piano", "mda-piano", string.Empty), ("mda-epiano", "mda-epiano", string.Empty), ("mda-dx10", "mda-dx10", string.Empty), ("opl", "opl", string.Empty),
            ("modal", "modal", string.Empty), ("physical", "physical", string.Empty), ("macro", "macro", string.Empty), ("delay-llama", "delay-llama", string.Empty),
            ("gm 0, level auto", "gm", "  program 0\n"), ("gm 48, level auto", "gm", "  program 48\n"), ("gm 33, level auto", "gm", "  program 33\n"),
            ("gm 80, level auto", "gm", "  program 80\n"), ("gm kit, level auto", "gm", "  channel 9\n"), ("drums", "drums", string.Empty),
            ("Warm pad", "synth", Synth("saw", 300, 400, 70, 900, 12, 1800, -14)), ("Soft strings", "synth", Synth("saw", 180, 300, 80, 700, 18, 3200, -14)),
            ("Pluck", "synth", Synth("saw", 2, 220, 0, 180, 0, 5200, -8)), ("Bright lead", "synth", Synth("square", 5, 120, 75, 160, 8, 9000, -12)),
            ("Sine bass", "synth", Synth("sine", 4, 160, 80, 120, 0, 2000, -6)), ("Square bass", "synth", Synth("square", 3, 200, 55, 120, 0, 900, -10)),
            ("Bell", "synth", Synth("triangle", 1, 1400, 0, 1200, 4, 12000, -10)), ("Organ", "synth", Synth("triangle", 8, 50, 100, 80, 6, 6000, -10)),
            ("Noise hit", "synth", Synth("noise", 1, 90, 0, 60, 0, 9000, -12)),
        ];
        sounds = [.. sounds, .. Ample.Audio.Engine.DrumKits.VoiceKits.SelectMany(k => new[] { ($"drums {k}, a 7", "drums", $"  kit {k}\n"), ($"drum-voice {k}", "drum-voice", $"  kit {k}\n") })];
        Say("## Blocks: live, the build of the same notes");
        foreach ((string name, string type, string values) in sounds)
        {
            bool kit = type is "drums" or "drum-voice" || name.Contains("kit", StringComparison.Ordinal);
            string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + (kit ? Hits : Clip) + $"{type} s {{\n{values}  from tune.notes -> notes\n}}\n";
            try
            {
                AmpleDocument doc = session!.Parse(song);
                LiveSound sound = LiveSounds.Choose(kit ? LiveTarget.Drums : LiveTarget.Melody, doc, "s", 0);
                LiveEngine? engine = LiveSounds.Make(sound, new LiveSource(doc, Spec, session.ProjectRoot, Rate));
                int velocity = type == "drums" ? 99 : SoundLevel.Velocity;   // the 7 of a pattern is 7 of 9: 99 of 127
                Heard? live = engine is null ? null : Play(engine, kit ? SoundLevel.Hits : SoundLevel.Notes, Rate, Stopwatch.Frequency, velocity);
                (engine as IDisposable)?.Dispose();
                Heard built;
                if (type == "drums")
                {
                    // its hits are its pattern: one voice a song, in every bar
                    List<Heard> lanes = [];
                    foreach (string lane in new[] { "kick", "snare", "hat" })
                    {
                        lanes.Add(await Built($"composition \"t\" {{ ample 4  tempo 120  master-seed 1 }}\n\ndrums s {{\n{values}  bars 6\n  pattern \"{lane}:7...............\"\n}}\n", "s"));
                    }

                    built = new Heard(SoundLevel.Of(lanes.Select(l => l.Lufs)), lanes.Max(l => l.Peak));
                }
                else
                {
                    built = await Built(song, "s");
                }

                Say(Row(name, live, built));
            }
            catch (Exception ex)
            {
                Say($"| {name} | {ex.GetType().Name}: {ex.Message.Split('\n')[0]} |");
            }
        }

        Say("## Own sound: live, Keep with level raw and the gain, with level auto");
        foreach (int p in new[] { -1, 0, 4, 24, 33, 40, 48, 56, 73, 80, 88, 115 })
        {
            LiveSoundFontChoice choice = (p < 0 ? LiveSounds.Kit() : LiveSounds.Own(p)).Font!;
            LiveSoundFont now = LiveSoundFont.Load(choice, Spec.Templates["gm"], string.Empty, Rate, Rate)!;
            string start = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n" + (p < 0 ? Hits : Clip) + "gm s {\n";
            string raw = start + string.Concat(BlockOf(choice, now.RawGain).Select(v => $"  {v.Name} {v.Value}\n")) + "  from tune.notes -> notes\n}\n";
            string auto = start + $"  file {choice.File}\n  program {choice.Program}\n{(p < 0 ? "  channel 9\n" : string.Empty)}  from tune.notes -> notes\n}}\n";
            try
            {
                Say(Row(p < 0 ? "kit" : $"{p} {GmPrograms.NameOf(p)}", Play(now, p < 0 ? SoundLevel.Hits : SoundLevel.Notes, Rate), await Built(raw, "s"), await Built(auto, "s")));
            }
            catch (Exception ex)
            {
                Say($"| {p} | {ex.GetType().Name}: {ex.Message.Split('\n')[0]} |");
            }
        }

        Say("## Songs: the loudest 400 ms and the peak of the last block");
        foreach (string example in new[] { "07-twinkle", "11-electro-synth", "24-tutorial-song", "25-piano-roll-tour", "synth-2" })
        {
            string text = await File.ReadAllTextAsync(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "docs", "examples", example, "song.amplet"));
            try
            {
                string last = session!.Parse(text).Blocks.Last(b => b.Type == "master").Name;
                Say(Row(example, await Built(text, last, whole: true)));
            }
            catch (Exception ex)
            {
                Say($"| {example} | {ex.GetType().Name}: {ex.Message.Split('\n')[0]} |");
            }
        }
    }

    // the notes stand at 0, 4 and 8 seconds, one second each; a whole song is measured as one
    private async Task<Heard> Built(string song, string block, bool whole = false)
    {
        (WaveSource? sound, string message) = await session!.BuildBlockAsync(session.FirstSong, song, block);
        if (sound is null) throw new InvalidOperationException(message);
        using Stream wav = session.OpenBlockSound(sound, CancellationToken.None);
        using NAudio.Wave.WaveFileReader reader = new(wav);
        NAudio.Wave.ISampleProvider samples = NAudio.Wave.WaveExtensionMethods.ToSampleProvider(reader);
        int rate = reader.WaveFormat.SampleRate, channels = reader.WaveFormat.Channels;
        float[] all = new float[(int)(reader.SampleCount * channels)];
        int got = 0, n;
        while (got < all.Length && (n = samples.Read(all, got, all.Length - got)) > 0) got += n;
        int frames = got / channels;
        double[] Side(int c, int from, int count)
        {
            double[] side = new double[count];
            for (int i = 0; i < count && from + i < frames; i++) side[i] = all[((from + i) * channels) + Math.Min(c, channels - 1)];
            return side;
        }

        (int From, int Count)[] parts = whole ? [(0, frames)] : [.. Enumerable.Range(0, 3).Select(i => (i * 4 * rate, rate))];
        List<double?> loud = [];
        double peak = 0;
        foreach ((int from, int count) in parts)
        {
            double[] l = Side(0, from, count), r = Side(1, from, count);
            loud.Add(SoundLevel.Momentary(l, r, rate));
            peak = Math.Max(peak, Math.Max(l.Max(Math.Abs), r.Max(Math.Abs)));
        }

        return new Heard(SoundLevel.Of(loud), 20 * Math.Log10(Math.Max(peak, 1e-9)));
    }
}
