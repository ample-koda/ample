using System.Diagnostics;
using System.Globalization;
using System.IO;
using Ample.Language;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Notes added to a clip while it plays, just before they are due, at the speed of a device with the rings. Runs only with AMPLE_JAM_OUT (a folder). Without
/// AMPLE_JAM_SONG a small song is used; with it, AMPLE_JAM_CLIP names the clip and AMPLE_JAM_PITCH the note added.
/// </summary>
public sealed class FuseNoteJamTests(ITestOutputHelper output)
{
    private const int Buffer = 441, Rate = 44100;

    private static string Env(string name, string fallback) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : fallback;

    private const string Small = """
        composition "jam" { ample 1  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 16 {
          notes 1:0:0.5:57:100
        }

        midi-clip beat at 1 for 16 {
          notes 1:0:1:45:70 3:0:1:45:70 5:0:1:45:70 7:0:1:45:70 9:0:1:45:70
        }

        synth lead {
          wave saw
          from melody.notes -> notes
        }

        synth low {
          wave triangle
          from beat.notes -> notes
        }

        delay echo {
          time 375 ms
          feedback 35 %
          from lead.audio -> audio
        }

        mixer mix {
          inputs 2
          from echo.audio -> audio1
          from low.audio -> audio2
        }

        master final {
          from mix.audio -> audio
        }
        """;

    [Fact]
    public async Task Notes_added_just_before_they_are_due()
    {
        string outFolder = Env("AMPLE_JAM_OUT", string.Empty);
        if (outFolder.Length == 0) return;
        Directory.CreateDirectory(outFolder);
        string? given = Environment.GetEnvironmentVariable("AMPLE_JAM_SONG") is { Length: > 0 } g ? g : null;
        DirectoryInfo? root = new(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "Ample.sln"))) root = root.Parent;
        string temp = Path.Combine(Path.GetTempPath(), "ample-jam-" + Guid.NewGuid().ToString("N"));
        using StudioSession session = await StudioSession.OpenAsync(given is null ? Path.Combine(temp, "project") : Path.GetDirectoryName(given)!, root!.FullName);
        string song = given is null ? Small : await File.ReadAllTextAsync(given), path = given ?? session.FirstSong;
        string clip = Env("AMPLE_JAM_CLIP", "melody"), pitch = Env("AMPLE_JAM_PITCH", "76");
        AmpleDocument parsed = session.ParseForPlay(song);
        FusePlan plan = FusePlan.For(parsed, session.Spec, parsed.Blocks.First(b => b.Type == "master").Name)!;
        double beat = 60.0 / parsed.Project!.Tempo, barSeconds = 4 * beat;

        // the song with notes added at times in seconds (written on the clip, whose own start is bar 1)
        string With(IEnumerable<double> at)
        {
            string added = string.Concat(at.Select(t =>
            {
                double beats = Math.Round(t / beat, 3);   // rounded first: 3.9999 of a bar must be the next bar's 0, never beat 4
                int bar = (int)(beats / 4);
                return string.Create(CultureInfo.InvariantCulture, $" {bar + 1}:{beats - (4 * bar):0.###}:0.5:{pitch}:115");
            }));
            int block = song.IndexOf("midi-clip " + clip + " ", StringComparison.Ordinal);
            int line = song.IndexOf("notes", song.IndexOf('{', block), StringComparison.Ordinal);
            int quote = song.IndexOfAny(['"', '\n', '\r'], line);
            int end = song[quote] == '"' ? song.IndexOf('"', quote + 1) : quote;   // inside the quotes, or at the end of the line
            return song.Insert(end, added);
        }

        // the run: `seconds` long; at each (when, notes) the notes known so far are written, as an edit
        async Task<float[]> Play(string start, double seconds, params (double When, double[] Notes)[] edits)
        {
            List<Stream> opened = [];
            AmpleDocument first = session.ParseForPlay(start);
            FuseChainVoice voice = (await FuseChainHost.SubVoiceAsync(session, path, start, first, plan, Rate, 2, opened))!;
            try
            {
                Assert.True(voice.Prime(0));
                float[] all = new float[(int)(seconds * Rate / Buffer) * Buffer * 2], buffer = new float[Buffer * 2];
                Stopwatch clock = Stopwatch.StartNew();
                int next = 0;
                List<double> known = [];
                Task? editing = null;
                for (int k = 0; k < all.Length / (Buffer * 2); k++)
                {
                    while (clock.Elapsed.TotalSeconds < (k * (double)Buffer / Rate) - 0.02) Thread.Sleep(1);
                    while (clock.Elapsed.TotalSeconds < k * (double)Buffer / Rate) Thread.SpinWait(100);
                    if (next < edits.Length && k * (double)Buffer / Rate >= edits[next].When)
                    {
                        known.AddRange(edits[next++].Notes);
                        string now = With(known);
                        editing = Task.Run(async () =>
                        {
                            long began = Stopwatch.GetTimestamp();
                            AmpleDocument edited = session.ParseForPlay(now);
                            Assert.True(edited.Diagnostics.All(d => d.Severity != Severity.Error), "the added notes do not read; the end of the line: " + now.Split((char)10).First(l => l.Contains(":115", StringComparison.Ordinal))[^300..]);
                            double read = Stopwatch.GetElapsedTime(began).TotalMilliseconds;
                            (bool done, string why) = await FuseChainHost.RenoteAsync(session, path, now, edited, plan, voice, [clip], Rate);
                            Assert.True(done, why);
                            output.WriteLine($"  edit: read {read:0} ms, notes and instrument {Stopwatch.GetElapsedTime(began).TotalMilliseconds - read:0} ms");
                        });
                    }

                    Array.Clear(buffer);
                    voice.Render(buffer, Buffer);
                    buffer.CopyTo(all, k * Buffer * 2);
                }

                if (editing is not null) await editing;
                output.WriteLine($"  underruns {voice.Branches().Sum(r => r.Underruns)}");
                return all;
            }
            finally
            {
                voice.RetireAll();
                foreach (Stream s in opened) s.Dispose();
            }
        }

        // one note, written `lead` before it is due: against the run without it, when does it sound
        double due = 4.0;
        float[] still = await Play(song, 6);
        foreach (int leadMs in new[] { 50, 100, 200, 300, 500, 1000 })
        {
            float[] run = await Play(song, 6, (due - (leadMs / 1000.0), [due]));
            int first = -1;
            for (int i = (int)((due - 1.2) * Rate) * 2; i < run.Length; i++)
            {
                if (Math.Abs(run[i] - still[i]) > 200f / 32768)
                {
                    first = i / 2;
                    break;
                }
            }

            output.WriteLine(first < 0
                ? $"written {leadMs} ms ahead: not heard"
                : $"written {leadMs} ms ahead: heard {(first - (due * Rate)) * 1000 / Rate:0} ms after it is due");
        }

        // a jam to listen to: from 4 s on, every beat one note is written 0.4 s before it is due
        (double, double[])[] jam = [.. Enumerable.Range(0, 24).Select(i => (9.5 + i) * beat).Select(t => (t - 0.4, new[] { t }))];   // between the beats, to be heard
        DemoBeep.Save(Path.Combine(outFolder, "zonder-jam.wav"), await Play(song, 20), []);
        // a beep where the jamming starts (the first edit) and one where it ends (the last)
        DemoBeep.Save(Path.Combine(outFolder, "jam-noten-0.4s-vooraf.wav"), await Play(song, 20, jam), [jam[0].Item1, jam[^1].Item1]);
    }
}
