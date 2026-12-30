using System.IO;
using FlaUI.Core.Tools;
using Xunit.Abstractions;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Play in <c>pulse.mode quick</c> through the Play menu: the segment engine opens the song and the status line says it plays. Before the fix the start read the
/// song's text from a pool thread, which threw inside a task nobody awaited: the status stayed on "Ready" and nothing played, in exact, dynamic and quick alike.
/// The song is ample 1: an ample 2 song has float takes, which the segment modes refuse (it plays in the live tree).
/// </summary>
[StudioCloses]
public sealed class PulseQuickPlayUiTests(ITestOutputHelper output)
{
    private const string Song = """
        composition "quick-play" { ample 1  tempo 120  master-seed 7 }

        settings { pulse.mode quick }

        midi-clip melody at 1 for 16 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        master final {
          from lead.audio -> audio
        }
        """;

    [UiFact(plays: true)]
    public void Play_in_pulse_quick_through_the_menu_plays_the_song_through_the_segment_engine()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Play mode", "Pulse");
        studio.Menu("Play", "Play or pause");
        List<string> seen = [];
        string Now()
        {
            string said = string.Join(" / ", studio.Main.FindAllDescendants().Select(e => e.Properties.Name.ValueOrDefault ?? string.Empty)
                .Where(n => n.StartsWith("Playing", StringComparison.Ordinal) || n.StartsWith("Stopped", StringComparison.Ordinal)
                    || n.Contains("Pulse", StringComparison.Ordinal)).Distinct());
            string windows = string.Join(", ", studio.Automation.GetDesktop().FindAllChildren(studio.By.ByProcessId(studio.ProcessId)).Select(w => w.Name + "(" + w.ClassName + ")"));
            return studio.StatusText() + " | " + said + " | windows: " + windows;
        }

        bool playing = Retry.WhileFalse(
            () =>
            {
                string now = Now();
                if (seen.Count == 0 || seen[^1] != now) seen.Add(now);
                return studio.StatusText().StartsWith("Pulse (quick): playing", StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(90),
            TimeSpan.FromMilliseconds(500)).Result;
        foreach (string line in seen) output.WriteLine(line);
        UiAssert.True(playing, "quick never played; seen: " + string.Join(" || ", seen));
        studio.Menu("Play", "Stop");
    }
}
