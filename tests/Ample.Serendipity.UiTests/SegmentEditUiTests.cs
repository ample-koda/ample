using System.Drawing;
using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// Fix 4 of the live knobs, through UI Automation only: a song that plays in <c>pulse.mode quick</c> takes an edit of its text (Find and replace) while it plays;
/// the status line says from which place the edit is heard. It needs the Pulse start fix of #2499 (quick never left "Ready" before it).
/// The song is ample 1: ample 2 builds float takes, which the segment modes refuse (the live tree plays them instead).
/// </summary>
public sealed class SegmentEditUiTests
{
    private const string Song = """
        composition "segment-edit" { ample 1  tempo 120  master-seed 7 }

        settings { pulse.mode quick }

        midi-clip melody at 1 for 32 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        compressor comp {
          threshold -20
          ratio 4
          from lead.audio -> audio
        }

        delay echo {
          time 1/8
          loop { input 50% }
          from comp.audio -> audio
        }

        master final {
          from echo.audio -> audio
        }
        """;

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);

    [UiFact]
    public void An_edit_while_a_segment_mode_plays_is_heard_from_the_place_that_plays()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Mode: Pulse");
        studio.Menu("Play", "Play or pause");
        List<string> seen = [];
        bool Saw(string start)
        {
            string now = studio.StatusText();
            if (seen.Count == 0 || seen[^1] != now) seen.Add(now);
            return now.StartsWith(start, StringComparison.Ordinal);
        }

        bool playing = Retry.WhileFalse(() => Saw("Pulse (quick): playing"), TimeSpan.FromSeconds(90), Poll).Result;
        UiAssert.True(playing, "quick never played; status lines: " + string.Join(" | ", seen));

        // the edit goes through the editor's Find and replace (UI Automation only): any change of the text while a segment mode plays is taken over
        studio.Menu("Edit", "Find and replace…");
        studio.WaitFor("Find").Patterns.Value.Pattern.SetValue("threshold -20");
        studio.WaitFor("Replace with").Patterns.Value.Pattern.SetValue("threshold -30");
        studio.WaitFor("Replace all").Patterns.Invoke.Pattern.Invoke();

        seen.Clear();
        bool heard = Retry.WhileFalse(() => Saw("Pulse (quick): the edit is heard from "), TimeSpan.FromSeconds(90), Poll).Result;
        UiAssert.True(heard, "the edit was not taken while it played; status lines: " + string.Join(" | ", seen));

        // the section knobs of the delay while the song plays on (a picture for the pull request: the window made small enough for the screen first)
        studio.ChooseBlock("echo");
        studio.Need(Retry.WhileNull(() => studio.Main.FindFirstDescendant(studio.By.ByName("Section loop")), TimeSpan.FromSeconds(15), Poll).Result);
        if (studio.Main.Patterns.Window.IsSupported) studio.Main.Patterns.Window.Pattern.SetWindowVisualState(FlaUI.Core.Definitions.WindowVisualState.Normal);
        if (studio.Main.Patterns.Transform.IsSupported && studio.Main.Patterns.Transform.Pattern.CanResize.Value)
        {
            studio.Main.Patterns.Transform.Pattern.Move(0, 0);
            studio.Main.Patterns.Transform.Pattern.Resize(1180, 700);
        }

        Thread.Sleep(1500);   // two seconds of play after the edit, and the panel drawn at its new size
        studio.Picture(studio.Main, "segment-edit-section-knobs");
        studio.Menu("Play", "Stop");
    }

}
