using System.IO;
using FlaUI.Core.Tools;

namespace Ample.Serendipity.UiTests;

/// <summary>
/// The curves of RoomCurves (a distortion's mix, a delay's time and feedback, a reverb's size and decay) in the Studio window: Pulse play through the Play menu
/// plays the song, and a block with such a curve plays from its take (the build follows the curve), with either curves word; without a curve it runs live.
/// </summary>
[StudioCloses]
public sealed class RoomCurvesUiTests
{
    private static string Song(bool curves, string word)
    {
        string line = word.Length > 0 ? "  curves " + word + "\n" : string.Empty;
        string mix = curves ? "auto(1:10, 3:90)" : "40 %", time = curves ? "auto(1:80, 3:300)" : "200 ms", size = curves ? "auto(1:20, 3:95)" : "60";
        return "composition \"room ui\" { ample 4  tempo 120  master-seed 7 }\n\n"
            + "midi-clip melody at 1 for 4 {\n  notes 1:0:1:60:110 1:2:1:67:100 2:0:2:72:120 3:0:2:64:110\n}\n\n"
            + "synth lead {\n  wave saw\n  from melody.notes -> notes\n}\n\n"
            + "distortion dirt {\n  drive 18 dB\n  mix " + mix + "\n" + line + "  from lead.audio -> audio\n}\n\n"
            + "delay echo {\n  time " + time + "\n  mix 40 %\n" + line + "  from dirt.audio -> audio\n}\n\n"
            + "reverb room {\n  size " + size + "\n  mix 40 %\n" + line + "  from echo.audio -> audio\n}\n\n"
            + "master final {\n  from room.audio -> audio\n}\n";
    }

    [UiFact(plays: true)]
    public void Pulse_play_plays_a_block_with_a_curve_from_its_take() => Play(curves: true, word: string.Empty);

    [UiFact(plays: true)]
    public void Pulse_play_plays_a_block_with_a_curve_from_its_take_with_the_old_reading() => Play(curves: true, word: "ample-legacy-v0.3.0");

    [UiFact(plays: true)]
    public void Pulse_play_runs_the_same_blocks_live_without_a_curve() => Play(curves: false, word: string.Empty);

    private static void Play(bool curves, string word)
    {
        using StudioApp first = StudioApp.Start();
        first.WaitForTab("song.amplet");
        string scratch = first.ScratchFolder;
        first.CloseApp();
        File.WriteAllText(Path.Combine(scratch, "project", "song.amplet"), Song(curves, word));

        using StudioApp studio = StudioApp.Start(scratch);
        studio.WaitForTab("song.amplet");
        studio.Menu("Play", "Play mode", "Pulse");
        studio.Menu("Play", "Play or pause");
        List<string> seen = [];
        System.Text.RegularExpressions.Match? counts = null;
        bool said = Retry.WhileFalse(
            () =>
            {
                string now = studio.StatusText();
                if (seen.Count == 0 || seen[^1] != now) seen.Add(now);
                counts = System.Text.RegularExpressions.Regex.Match(now, @"^Pulse: (\d+) blocks live \((\d+) approximations\), (\d+) from takes");
                return counts.Success || now.StartsWith("Not live", StringComparison.Ordinal);
            },
            TimeSpan.FromSeconds(120),
            TimeSpan.FromMilliseconds(250)).Result;
        string all = string.Join(" || ", seen);
        UiAssert.True(said && counts!.Success, "no Pulse line; seen: " + all);
        int live = int.Parse(counts!.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
        int fromTakes = int.Parse(counts.Groups[3].Value, System.Globalization.CultureInfo.InvariantCulture);
        System.Text.RegularExpressions.Match building = System.Text.RegularExpressions.Regex.Match(seen[^1], @"; (\d+) take\(s\) build");
        int takes = fromTakes + (building.Success ? int.Parse(building.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) : 0);
        // without curves lead, dirt, echo and room run live under the master; with them room (a curve on its size) plays its take, which holds echo, dirt and
        // lead too (the build follows the curves), so only the master is live
        UiAssert.True(live == (curves ? 1 : 4) && takes == (curves ? 1 : 0), $"{live} live, {takes} takes: {seen[^1]}");

        studio.Menu("Play", "Stop");
    }
}
