using System.IO;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// F5.1: the meter on a block's card, through UI Automation only. The card of a compressor says nothing about a meter before the song plays, says "meter live" with
/// its level while Pulse jam plays it live, and goes quiet again after Stop (never the last value).
/// </summary>
[StudioCloses]
public sealed class CardMeterUiTests
{
    private const string Song = """
        composition "card-meter" { ample 2  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 16 {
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

        master final {
          from comp.audio -> audio
        }
        """;

    private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(200);

    [UiFact(plays: true)]
    public void A_card_shows_its_meter_while_the_song_plays_live_and_nothing_after_Stop()
    {
        using StudioApp first = StudioApp.Start();   // kept until the end: disposing it removes the scratch folder
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song);

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        AutomationElement card = studio.Need(Retry.WhileNull(
            () => board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).FirstOrDefault(c => c.Name == "comp"),
            TimeSpan.FromSeconds(20), Poll).Result);
        string Status() => card.Properties.ItemStatus.ValueOrDefault ?? string.Empty;
        UiAssert.True(!Status().Contains("meter", StringComparison.Ordinal), "a meter before play: " + Status());

        studio.Menu("Play", "Play mode", "Pulse");
        studio.Menu("Play", "Play or pause");
        bool live = Retry.WhileFalse(() => Status().Contains("meter live; out ", StringComparison.Ordinal), TimeSpan.FromSeconds(90), Poll).Result;
        UiAssert.True(live, $"the card of comp never showed a live meter: '{Status()}', status '{studio.StatusText()}'");

        studio.Menu("Play", "Stop");
        bool quiet = Retry.WhileFalse(() => !Status().Contains("meter", StringComparison.Ordinal), TimeSpan.FromSeconds(10), Poll).Result;
        UiAssert.True(quiet, $"the card still shows a meter after Stop: '{Status()}'");
    }

    private const string BranchSong = """
        composition "card-meter-branch" { ample 2  tempo 120  master-seed 7 }

        component demo.fx.echo version 1.0.0 {
          id "com.demo.echo"
          input audio: Audio
          property feedback: Percent = 30%
          output audio: Audio
          process {
            emit audio
              |> delay(time=250ms, feedback=feedback)
          }
        }

        midi-clip melody at 1 for 16 {
          notes 1:0:4:60:110 2:0:4:62:110 3:0:4:64:110 4:0:4:65:110 5:0:4:67:110 6:0:4:69:110 7:0:4:71:110 8:0:4:72:110
        }

        synth lead {
          from melody.notes -> notes
        }

        synth bass {
          from melody.notes -> notes
        }

        demo.fx.echo space {
          from lead.audio -> audio
        }

        compressor comp {
          threshold -20
          ratio 4
          from bass.audio -> audio
        }

        mixer mix {
          from space.audio -> audio1
          from comp.audio -> audio2
        }

        master final {
          from mix.audio -> audio
        }
        """;

    /// <summary>Z118: the card of a component instance on a mixer input shows the meter of its part that is heard last; a picture with AMPLE_STUDIO_UITEST_SHOTS.</summary>
    [UiFact(plays: true)]
    public void The_card_of_an_instance_on_a_mixer_input_shows_its_meter_while_the_song_plays_live()
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), BranchSong);

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        AutomationElement board = studio.BlockBoard();
        AutomationElement Card(string name) => studio.Need(Retry.WhileNull(
            () => board.FindAllChildren(studio.By.ByControlType(FlaUI.Core.Definitions.ControlType.ListItem)).FirstOrDefault(c => c.Name == name),
            TimeSpan.FromSeconds(20), Poll).Result);
        AutomationElement space = Card("space"), comp = Card("comp");
        string Status(AutomationElement card) => card.Properties.ItemStatus.ValueOrDefault ?? string.Empty;

        studio.Menu("Play", "Play mode", "Pulse");
        studio.Menu("Play", "Play or pause");
        bool live = Retry.WhileFalse(
            () => Status(space).Contains("meter live; out ", StringComparison.Ordinal) && Status(comp).Contains("meter live; out ", StringComparison.Ordinal),
            TimeSpan.FromSeconds(90), Poll).Result;
        studio.Picture(studio.Main, "card-meter-instance-in-a-branch");
        UiAssert.True(live, $"no live meter: space '{Status(space)}', comp '{Status(comp)}', status '{studio.StatusText()}'");
        studio.Menu("Play", "Stop");
    }

}
