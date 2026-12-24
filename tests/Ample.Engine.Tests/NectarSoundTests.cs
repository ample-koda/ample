using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// What a person hears of the clips of Nectar, in a build: a clip that plays the pattern again sounds as the first one (issues 6 and 20), a second part of an old song stays silent, and a clip that
/// begins inside a bar plays the same sound that much later (issue 52).
/// </summary>
[Trait("Category", "Engine")]
public sealed class NectarSoundTests
{
    private const string Notes = "  notes 1:0:1:45:96 2:0:1:41:96 3:0:1:48:96 4:0:1:43:96\n";

    private static string Song(string clip, string player, string from = "riff", string more = "") =>
        "composition \"n\" { ample 4  takes 16  tempo 120  master-seed 7 }\n"
        + $"midi-clip riff {clip}"
        + $"synth bass {player} {{\n  gain -12 dB\n  from {from}.notes -> notes\n}}\n" + more
        + "mixer band {\n  inputs 1\n  from bass.audio -> audio1\n}\n"
        + "master master {\n  tail off\n  from band.audio -> audio\n}\n";

    private static async Task<short[][]> Band(string song)
    {
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });   // as a build reads it: the pipelines worked out
        using EngineRig rig = await EngineRig.CreateAsync();
        return P.Take(rig, await rig.Engine.BuildAsync(doc), "band");
    }

    private static bool Sounds(short[][] take, long from, long to) => Enumerable.Range((int)from, (int)(to - from)).Any(i => Math.Abs((int)take[0][i]) > 50);

    // How many frames of two stretches of a take differ by more than a number of steps of 16 bits.
    private static int Apart(short[][] take, long first, long second, long length, int steps = 0) =>
        Enumerable.Range(0, (int)length).Count(i => Math.Abs(take[0][first + i] - take[0][second + i]) > steps || Math.Abs(take[1][first + i] - take[1][second + i]) > steps);

    // The low pass of the synth counts in whole numbers and rounds down, so after a note and a silence it rests at -1 and not at 0 (AudioEffects.LowPassFirst). A clip that comes again begins
    // from that -1, the first one from 0: one step apart, until the filter has forgotten it. At its 8 kHz that takes a few frames; 64 is ample. Both are right, and nothing else may differ.
    private const int Forgotten = 64;

    [Fact]
    public async Task A_clip_that_begins_again_sounds_as_the_first_one_and_an_old_second_part_is_silent()
    {
        short[][] again = await Band(Song("at 1 for 4, 15 for 4 {\n" + Notes + "  placements restart\n}\n", "at 1 for 4, 15 for 4"));
        Assert.True(Sounds(again, 14L * P.Bar, 15L * P.Bar), "bar 15 sounds");
        // the first notes, well before the end of the clip: a synth may still ring there
        Assert.Equal(0, Apart(again, 0, 14L * P.Bar, Forgotten, steps: 1));
        Assert.Equal(0, Apart(again, Forgotten, (14L * P.Bar) + Forgotten, (3L * P.Bar) - Forgotten));

        // with the filter open (it is left out from 19 kHz on) there is nothing to remember: every sample is the same
        short[][] open = await Band(Song("at 1 for 4, 15 for 4 {\n" + Notes + "  placements restart\n}\n", "at 1 for 4, 15 for 4")
            .Replace("gain -12 dB", "gain -12 dB\n  cutoff 20000 Hz", StringComparison.Ordinal));
        Assert.True(Sounds(open, 14L * P.Bar, 15L * P.Bar), "bar 15 sounds");
        Assert.Equal(0, Apart(open, 0, 14L * P.Bar, 3L * P.Bar));

        short[][] old = await Band(Song("at 1 for 4 {\n" + Notes + "}\n", "at 1 for 4, 15 for 4"));
        Assert.True(Sounds(old, 0, P.Bar), "bar 1 sounds");
        Assert.False(Sounds(old, 14L * P.Bar, 18L * P.Bar), "a second part of an old song goes on in the notes, and there are none");
    }

    [Fact]
    public async Task A_clip_that_begins_inside_a_bar_is_the_same_sound_two_beats_later()
    {
        const string placed = "midi-clip riff-clips at 1 for 5 {\n  notes riff.notes |> bars(1..=4) |> shift(0bars, of=clip) |> shift(2beats, of=clip)\n}\n";
        short[][] whole = await Band(Song("at 1 for 4 {\n" + Notes + "}\n", "at 1 for 4")), later = await Band(Song("at 1 for 4 {\n" + Notes + "}\n", "at 1 for 5", "riff-clips", placed));
        Assert.False(Sounds(later, 0, (P.Bar / 2) - 1), "nothing before the clip");
        // both begin from silence, with the filter at rest: every sample is the same
        Assert.Equal(0, Enumerable.Range(0, 3 * (int)P.Bar).Count(i => whole[0][i] != later[0][i + ((int)P.Bar / 2)]));
    }

    [Fact]
    public async Task A_mark_changes_no_sound()
    {
        string Shifted(string mark) => Song("at 1 for 4 {\n" + Notes + "}\n", "at 1 for 5", "late", $"midi-clip late at 1 for 5 {{\n  notes riff.notes |> shift(2beats{mark})\n}}\n");
        short[][] plain = await Band(Shifted(string.Empty)), marked = await Band(Shifted(", of=clip"));
        Assert.Equal(0, P.Differ(plain, marked, 0, plain[0].Length));
    }

    [Theory]
    [InlineData("kick")]
    [InlineData("clap")]
    [InlineData("hat")]
    [InlineData("snare")]
    public async Task Every_voice_of_a_new_rack_is_heard(string voice)
    {
        string song = "composition \"n\" { ample 4  takes 16  tempo 120  master-seed 7 }\n"
            + $"drums beat at 1 for 1 {{\n  kit ample-circuit\n  pattern {voice}:x...............\n}}\n"
            + "mixer band {\n  inputs 1\n  from beat.audio -> audio1\n}\nmaster master {\n  tail off\n  from band.audio -> audio\n}\n";
        Assert.True(Sounds(await Band(song), 0, P.Bar / 4), voice);
    }
}
