using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Ample.Language;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Listening demos of knobs turned during playback, through the live tree and the Turn the Studio uses, rendered at the speed of a device (10 ms buffers).
/// Runs only with AMPLE_DEMO_OUT (a folder). Beeps mark where a turn starts and ends. Each file: 20 s from the start, a second of silence, 20 s from the middle.
/// </summary>
public sealed class FuseKnobDemoTests(ITestOutputHelper output)
{
    private const int Buffer = 441, Rate = 44100, Heard = 20, TurnAt = 10, Glide = 6;

    private static string Song()
    {
        StringBuilder lead = new(), pad = new();
        int[][] chords = [[57, 60, 64], [53, 57, 60], [48, 52, 55], [55, 59, 62]];
        for (int bar = 1; bar <= 32; bar++)
        {
            int[] c = chords[(bar - 1) % 4];
            lead.Append(CultureInfo.InvariantCulture, $" {bar}:0:0.5:{c[0] + 12}:110 {bar}:1.5:0.5:{c[2] + 12}:95 {bar}:3:0.5:{c[1] + 12}:100");
            foreach (int n in c) pad.Append(CultureInfo.InvariantCulture, $" {bar}:0:4:{n}:60");
        }

        return $$"""
            composition "knobs" { ample 1  tempo 120  master-seed 7 }

            midi-clip melody at 1 for 32 {
              notes{{lead}}
            }

            midi-clip chords at 1 for 32 {
              notes{{pad}}
            }

            synth lead {
              wave saw
              from melody.notes -> notes
            }

            delay echo {
              time 375 ms
              feedback 35 %
              from lead.audio -> audio
            }

            filter sweep {
              cutoff 9000
              from echo.audio -> audio
            }

            synth pad {
              wave triangle
              from chords.notes -> notes
            }

            volume level {
              gain -6
              from pad.audio -> audio
            }

            mixer mix {
              inputs 2
              from sweep.audio -> audio1
              from level.audio -> audio2
            }

            master final {
              from mix.audio -> audio
            }
            """;
    }

    // a knob: the block, the line of the song it changes, and the value at a share 0..1 of the way
    private sealed record Knob(string Name, string Block, string Was, Func<double, string> At);

    private static readonly Knob[] Knobs =
    [
        new("echo-feedback-35-naar-85", "echo", "feedback 35 %", k => string.Create(CultureInfo.InvariantCulture, $"feedback {35 + (int)(50 * k)} %")),
        new("filter-9000-naar-400", "sweep", "cutoff 9000", k => string.Create(CultureInfo.InvariantCulture, $"cutoff {(int)(9000 * Math.Pow(400.0 / 9000, k))}")),
        new("pad-volume-min6-naar-plus6", "level", "gain -6", k => string.Create(CultureInfo.InvariantCulture, $"gain {-6 + (int)(12 * k)}")),
    ];

    // the knobs of a song given with AMPLE_DEMO_SONG: a copy to which these three blocks were added (never the song itself)
    private static readonly Knob[] Added =
    [
        new("echo-op-lead-35-naar-85", "demo_echo", "feedback 35 %", k => string.Create(CultureInfo.InvariantCulture, $"feedback {35 + (int)(50 * k)} %")),
        new("filter-op-alles-12000-naar-400", "demo_filter", "cutoff 12000", k => string.Create(CultureInfo.InvariantCulture, $"cutoff {(int)(12000 * Math.Pow(400.0 / 12000, k))}")),
        new("pad-volume-0-naar-min18", "demo_pad", "gain 0.0", k => string.Create(CultureInfo.InvariantCulture, $"gain {-(int)(18 * k)}")),
        // knobs the song has itself: its limiter and a level of its band mixer (the pads, the first of the line)
        new("eigen-limiter-ceiling-min0.3-naar-min18", "ceiling", "ceiling -0.3 dB", k => string.Create(CultureInfo.InvariantCulture, $"ceiling {-0.3 - (int)(18 * k):0.0} dB")),
        new("eigen-mixer-pads-0-naar-min30", "band", "gains 0 -4", k => string.Create(CultureInfo.InvariantCulture, $"gains {-(int)(30 * k)} -4")),
        new("eigen-mixer-kick-min1-naar-uit", "band", "gains 0 -4 -4 -1", k => string.Create(CultureInfo.InvariantCulture, $"gains 0 -4 -4 {-1 - (int)(59 * k)}")),
    ];

    [Fact]
    public async Task Make_the_demos()
    {
        if (Environment.GetEnvironmentVariable("AMPLE_DEMO_OUT") is not { Length: > 0 } outFolder) return;
        Directory.CreateDirectory(outFolder);
        string folder = Path.Combine(Path.GetTempPath(), "ample-demo-" + Guid.NewGuid().ToString("N"));
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Ample.sln"))) root = root.Parent;
        string? given = Environment.GetEnvironmentVariable("AMPLE_DEMO_SONG") is { Length: > 0 } g ? g : null;
        using StudioSession session = await StudioSession.OpenAsync(given is null ? Path.Combine(folder, "project") : Path.GetDirectoryName(given)!, root!.FullName);
        string song = given is null ? Song() : await File.ReadAllTextAsync(given), songPath = given ?? session.FirstSong;
        Knob[] knobs = given is null ? Knobs : Added;
        AmpleDocument parsed = session.ParseForPlay(song);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
        FusePlan plan = FusePlan.For(parsed, session.Spec, parsed.Blocks.First(b => b.Type == "master").Name)!;
        output.WriteLine("live: " + string.Join(", ", plan.AllLive()));
        long middle = given is null ? 16L * 2 * Rate : (long)(52 * 4 * 60.0 / 136 * Rate);   // bar 17: 16 bars of 2 s
        // one thread, no rings: every run gives the same samples, so a difference is the knob. AMPLE_DEMO_RINGS=1 renders at device speed with rings, to count underruns
        bool rings = Environment.GetEnvironmentVariable("AMPLE_DEMO_RINGS") == "1";
        FuseWorkers.Enabled = rings;

        async Task<float[]> Play(long from, Knob? knob, bool glide)
        {
            List<Stream> opened = [];
            FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, songPath, song, parsed, plan, Rate, 2, opened))!;
            try
            {
                Assert.True(voice.Prime(from), "the place cannot be primed");
                float[] all = new float[Heard * Rate * 2], buffer = new float[Buffer * 2];
                Stopwatch clock = Stopwatch.StartNew();
                int step = -1;
                for (int k = 0; (k + 1) * Buffer <= Heard * Rate; k++)
                {
                    // asked on time, as a device asks: a sleep alone lasts up to 15 ms on Windows, and two buffers then come at once
                    while (rings && clock.Elapsed.TotalSeconds < (k * (double)Buffer / Rate) - 0.02) Thread.Sleep(1);
                    while (rings && clock.Elapsed.TotalSeconds < k * (double)Buffer / Rate) Thread.SpinWait(100);
                    for (int wait = 0; !rings && !voice.Ready() && wait < 2000; wait++) Thread.Sleep(1);
                    double at = (k * (double)Buffer / Rate) - TurnAt;
                    if (knob is not null && at >= 0)
                    {
                        int now = glide ? Math.Min(Glide * 20, (int)(at * 20)) : Glide * 20;   // a glide: a new value every 50 ms
                        if (now != step)
                        {
                            step = now;
                            string draft = song.Replace(knob.Was, knob.At(now / (Glide * 20.0)), StringComparison.Ordinal);
                            BlockNode node = session.ParseForPlay(draft).Blocks.First(b => b.Name == knob.Block);
                            Assert.True(voice.Turn(node, FuseParameters.Of(node, session.Spec), "auto"), "the turn did not reach " + knob.Block);
                        }
                    }

                    Array.Clear(buffer);
                    voice.Render(buffer, Buffer);
                    buffer.CopyTo(all, k * Buffer * 2);
                }

                output.WriteLine($"rings {voice.Branches().Count}, underruns {voice.Branches().Sum(r => r.Underruns)}, from {from}; per ring: "
                    + string.Join(" ", voice.Branches().Select(r => string.Create(CultureInfo.InvariantCulture, $"{r.Voice.SourceBlock}:{r.Underruns}({r.SecondsPerFrame * Rate:0.00}x)"))));
                return all;
            }
            finally
            {
                voice.RetireAll();
                foreach (Stream s in opened) s.Dispose();
            }
        }

        float[] start = await Play(0, null, false), half = await Play(middle, null, false);
        if (Environment.GetEnvironmentVariable("AMPLE_DEMO_CHECK") == "1")
        {
            float[] again = await Play(0, null, false);
            output.WriteLine($"two untouched runs differ before the turn in {Before(start, again)} samples");
            return;
        }

        Save(Path.Combine(outFolder, "niet-gedraaid.wav"), start, half, null);
        string only = Environment.GetEnvironmentVariable("AMPLE_DEMO_ONLY") ?? string.Empty;
        foreach (Knob knob in knobs.Where(x => x.Name.StartsWith(only, StringComparison.Ordinal)))
        {
            foreach (bool glide in new[] { false, true })
            {
                float[] a = await Play(0, knob, glide), b = await Play(middle, knob, glide);
                string name = knob.Name + (glide ? "-glijdend" : "-ineens");
                output.WriteLine($"{name}: change heard {After(start, a)} (start), {After(half, b)} (middle); different before the turn: {Before(start, a) + Before(half, b)} samples");
                Save(Path.Combine(outFolder, name + ".wav"), a, b, glide ? [TurnAt, TurnAt + Glide] : [TurnAt]);
            }
        }
    }

    private static string After(float[] still, float[] turned)
    {
        for (int i = TurnAt * Rate * 2; i < still.Length; i++)
        {
            if (Math.Abs(still[i] - turned[i]) > 30f / 32768) return string.Create(CultureInfo.InvariantCulture, $"{((i / 2) - (TurnAt * Rate)) * 1000.0 / Rate:0} ms");
        }

        return "not at all";
    }

    private static int Before(float[] still, float[] turned) => Enumerable.Range(0, TurnAt * Rate * 2).Count(i => Math.Abs(still[i] - turned[i]) > 30f / 32768);

    // both parts after each other, a second of silence between them; a single change is "beep beep", a glide a beep where it starts and one where it ends
    private static void Save(string path, float[] start, float[] half, int[]? turn)
    {
        List<double> beeps = [];
        foreach (double offset in new[] { 0.0, Heard + 1.0 })
        {
            if (turn is null) break;
            beeps.Add(offset + turn[0]);
            beeps.Add(offset + (turn.Length > 1 ? turn[1] : turn[0] + 0.14));
        }

        DemoBeep.Save(path, [.. start, .. new float[Rate * 2], .. half], beeps);
    }
}
