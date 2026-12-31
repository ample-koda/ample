using System.Runtime.InteropServices;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>When the first clip is cut, deleted or moved, the clips that stay sound as they did: the same samples on the same bars (clip.arrange).</summary>
public sealed class ClipArrangeSoundTests
{
    private const int Beat = 22050;   // samples of a beat at tempo 120
    private const string Melody = "  melody \"a2:4 f2:4 c3:2 r:2 r:4 e3:4 g2:4 d3:2 r:2 r:4 b2:4 a3:4 e2:2 r:2 r:4\"\n  bars 12\n";
    private const string List = "  notes 1:0:2:45:96 2:0:3:41:90 3:1:1:48:80 5:0:3:52:96 6:0:2:43:70 7:2:1:50:99 9:0:2:47:90 10:0:1:57:90 11:1:1:40:90\n";
    private const string Chords = "  chords Am F C G Em Dm F C Dm Em F C\n  bars 12\n";
    private const string Pipe = "  notes tune.notes |> transpose(2)\n  bars 12\n";
    private const string Ticks = "  ppq 480\n  bars 12\n  notes 1:0:960:45:96 2:0:960:41:90 5:0:960:52:96 6:0:480:43:70 9:0:960:47:90 10:0:480:57:90\n";
    private const string Three = "1 for 3 as a, 5 for 3 as b, 9 for 3 as c";
    private const string Tune = "\nmidi-clip tune {\n" + List + "}\n";
    private const string Other = "\nsynth other at 1 for 12 {\n  wave sine\n  from riff.notes -> notes\n}\n";

    private static string Song(string notes, string places = Three, string head = "", string clip = "", string more = "") =>
        "composition \"t\" { ample 4  tempo 120" + head + "  master-seed 1 }\n\nmidi-clip riff " + clip + "{\n" + notes + "}\n" + more + "\n"
        + "synth lead at " + places + " {\n  wave saw\n  from riff.notes -> notes\n}\n\n"
        + "mixer mix {\n  from lead.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static async Task<float[]> Sound(string text) => [.. (await ClipPasteSoundTests.Bars(text)).SelectMany(b => MemoryMarshal.Cast<byte, float>(b).ToArray())];

    // the beats of a clip, but its first half bar: there the end of what was played before it can still be heard
    private static void Same(float[] was, double from, float[] now, double to, double beats)
    {
        int a = (int)(from * Beat), b = (int)(to * Beat), length = (int)(beats * Beat), skip = 2 * Beat;
        Assert.True(was.Length >= a + length && now.Length >= b + length, $"The sound is too short: {was.Length}, {now.Length}.");
        Assert.Contains(was[a..(a + length)], x => Math.Abs(x) > 0.01);
        float most = 0;
        for (int i = skip; i < length; i++) most = Math.Max(most, Math.Abs(was[a + i] - now[b + i]));
        Assert.True(most <= 0.0005f, $"beat {to} is not beat {from} of the song before: {most}");
    }

    private static async Task<string?> Check(string song, ClipBarsWish[] wishes, (double From, double To, double Beats)[] same)
    {
        SongEditResult made = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", wishes);
        Assert.True(made.Ok, made.Error);
        Task<float[]> was = Sound(song), now = Sound(made.Text!);
        foreach ((double from, double to, double beats) in same) Same(await was, from, await now, to, beats);
        return made.Summary;
    }

    /// <summary>The notes in every way they can be written, and whether a block reads them now that was not there.</summary>
    public static TheoryData<string, string, string, bool> Kinds => new()
    {
        { Melody, "", "", false },
        { List, "", "", false },
        { List, "at 1 for 12 ", "", false },
        { Chords, "", "", false },
        { Pipe, "", Tune, false },
        { Ticks, "", "", false },
        { Melody, "", Other, true },
        { List, "at 1 for 12 ", Other, true },
        { Pipe, "", Tune + Other, true },
        { Ticks, "", Other, true },
    };

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_clips_that_stay_sound_as_they_did(string notes, string placed, string more, bool said)
    {
        string song = Song(notes, clip: placed, more: more);
        // the first is taken away; the first and the one in the middle
        Assert.Equal(said, await Check(song, [new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12)]) is not null);
        Assert.Equal(said, await Check(song, [new(2, 9, 3)], [(32, 32, 12)]) is not null);
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task The_first_clip_takes_its_notes_along(string notes, string placed, string more, bool said)
    {
        _ = said;
        string song = Song(notes, clip: placed, more: more);
        await Check(song, [new(0, 13, 3, true), new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12), (0, 48, 12)]);   // behind the others
        await Check(song, [new(0, 2, 3, true), new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12), (0, 4, 12)]);      // a bar later
        await Check(song, [new(0, 2, 2), new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12), (4, 4, 8)]);       // its start is dragged: that only hides bars
    }

    [Theory]
    [InlineData(List, "")]
    [InlineData(Melody, "")]
    [InlineData(Pipe, Tune)]
    [InlineData(List, Other)]
    public async Task The_clips_that_stay_sound_as_they_did_past_another_meter(string notes, string more)
    {
        // bars 5 to 8 have three beats: bar 5 begins at beat 16, bar 9 at beat 28
        string song = Song(notes, head: "  meter 3/4 at 5  meter 4/4 at 9", more: more);
        await Check(song, [new(1, 5, 3), new(2, 9, 3)], [(16, 16, 9), (28, 28, 12)]);
        await Check(song, [new(2, 9, 3)], [(28, 28, 12)]);
    }

    [Theory]
    [InlineData(List, "")]
    [InlineData(Pipe, Tune)]
    [InlineData(List, Other)]
    public async Task A_line_that_does_not_begin_at_bar_1_past_another_meter(string notes, string more)
    {
        // the meter changes behind the clips, and in the bars of the clips: there it stays as it was, or the message says that it did not
        string far = Song(notes, "5 for 3 as a, 9 for 3 as b, 13 for 3 as c", "  meter 3/4 at 30", more: more);
        await Check(far, [new(1, 9, 3), new(2, 13, 3)], [(32, 32, 12), (48, 48, 12)]);
        string near = Song(notes, "5 for 3 as a, 9 for 3 as b, 13 for 3 as c", "  meter 3/4 at 9  meter 4/4 at 13", more: more);
        SongEditResult made = ClipRepeats.Without(near, ClipPasteSoundTests.Context, "lead", 0);
        Assert.Contains("now plays what", made.Summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_first_clip_that_goes_to_another_meter_leaves_the_others_as_they_are()
    {
        string song = Song(List, head: "  meter 3/4 at 13  meter 4/4 at 17");
        Assert.NotNull(await Check(song, [new(0, 13, 3, true), new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12)]));
    }

    [Theory]
    [InlineData("1 for 12", "synth lead at 5 for 8 {")]
    [InlineData("1 for 6, 9 for 4", "synth lead at 5 for 2, 9 for 4 {")]
    [InlineData("1 for 4, 5 for 4, 9 for 4", "synth lead at 5 for 4, 9 for 4 {")]
    public async Task The_first_clip_of_the_notes_themselves_goes(string places, string lead)
    {
        string song = Song("  notes 1:0:2:45:96 5:0:3:52:96 9:0:2:47:90\n", places, clip: "at 1 for 4, 5 for 4, 9 for 4 ");
        SongEditResult made = ClipRepeats.Without(song, ClipPasteSoundTests.Context, "riff", 0);
        Assert.True(made.Ok, made.Error);
        Assert.Contains(lead, made.Text, StringComparison.Ordinal);
        Assert.Equal(places.StartsWith("1 for 4", StringComparison.Ordinal) ? null : "lead now begins at bar 5, with the first clip of riff.", made.Summary);
        float[] was = await Sound(song), now = await Sound(made.Text!);
        Same(was, 16, now, 16, 8);
        Same(was, 32, now, 32, 16);
        Assert.DoesNotContain(now[..(16 * Beat)], x => Math.Abs(x) > 0.0005);
    }

    [Fact]
    public async Task Two_instruments_that_play_the_notes_both_go_along()
    {
        string song = Song(List, "1 for 12", clip: "at 1 for 4, 5 for 4, 9 for 4 ", more: Other);
        SongEditResult made = ClipRepeats.Without(song, ClipPasteSoundTests.Context, "riff", 0);
        Assert.Equal("other now begins at bar 5, with the first clip of riff. lead now begins at bar 5, with the first clip of riff.", made.Summary);
        float[] was = await Sound(song), now = await Sound(made.Text!);
        Same(was, 16, now, 16, 12);
        Same(was, 32, now, 32, 12);
    }

    [Fact]
    public async Task The_first_clip_of_a_melody_that_repeats_goes_from_the_notes_themselves()
    {
        string song = Song("  loop on\n  melody \"a2:4 f2:4\"\n", "1 for 12", clip: "at 1 for 3, 6 for 3, 9 for 3 ");
        SongEditResult made = ClipRepeats.Without(song, ClipPasteSoundTests.Context, "riff", 0);
        float[] was = await Sound(song), now = await Sound(made.Text!);
        Assert.Contains("The notes of riff are written out as a list, because its clips have other bars now.", made.Summary, StringComparison.Ordinal);
        Same(was, 20, now, 20, 12);
        Same(was, 32, now, 32, 12);
    }

    [Fact]
    public async Task Clips_that_begin_again_still_do()
    {
        string song = Song("  placements restart\n  notes 1:0:2:45:96 2:0:3:41:90 3:1:1:48:80\n", clip: "at 1 for 3, 5 for 3, 9 for 3 ");
        Assert.Null(await Check(song, [new(1, 5, 3), new(2, 9, 3)], [(16, 16, 12), (32, 32, 12)]));
    }

    [Theory]
    [MemberData(nameof(Kinds))]
    public async Task A_first_clip_that_was_cut_is_pasted_again(string notes, string placed, string more, bool said)
    {
        _ = said;
        string song = Song(notes, clip: placed, more: more);
        SongEditResult cut = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", [new(1, 5, 3), new(2, 9, 3)]);
        Assert.True(cut.Ok, cut.Error);

        // on its own bar the song is what it was
        SongEditResult back = ClipEdits.Paste(cut.Text!, ClipPasteSoundTests.Context, "lead", 1, song, 0, cut: true);
        Assert.True(back.Ok, back.Error);
        Assert.Equal(song, back.Text);

        // on other bars it sounds as it did, also the second time, and the clips that stayed as well
        SongEditResult once = ClipEdits.Paste(cut.Text!, ClipPasteSoundTests.Context, "lead", 13, song, 0, cut: true);
        Assert.True(once.Ok, once.Error);
        SongEditResult twice = ClipEdits.Paste(once.Text!, ClipPasteSoundTests.Context, "lead", 17, once.Text!, 2, cut: true);
        Assert.True(twice.Ok, twice.Error);
        float[] was = await Sound(song), now = await Sound(twice.Text!);
        Same(was, 16, now, 16, 12);
        Same(was, 32, now, 32, 12);
        Same(was, 0, now, 48, 12);
        Same(was, 0, now, 64, 12);
    }

    [Fact]
    public void A_cut_clip_is_not_pasted_when_the_notes_changed_since()
    {
        string song = Song(Melody), cut = ClipRepeats.Arrange(song, ClipPasteSoundTests.Context, "lead", [new(1, 5, 3), new(2, 9, 3)]).Text!;
        string other = cut.Replace("e3:4", "f3:4", StringComparison.Ordinal);
        Assert.NotEqual(cut, other);
        SongEditResult made = ClipEdits.Paste(other, ClipPasteSoundTests.Context, "lead", 1, song, 0, cut: true);
        Assert.False(made.Ok);
        Assert.Contains("changed since the clip was cut", made.Error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_first_clip_goes_to_another_line_and_the_others_sound_as_they_did(bool bus)
    {
        string song = Song(List, more: "\nsynth pad at 20 for 1 {\n  wave sine\n}\n\nbus room {\n  from pad.audio -> audio1\n}\n")
            .Replace("from lead.audio -> audio1", "from lead.audio -> audio1\n  from room.audio -> audio2", StringComparison.Ordinal);
        SongEditResult made = ClipEdits.ToLine(song, ClipPasteSoundTests.Context, new ClipMove("lead", 0, "lead", bus ? "room" : null, bus ? null : "pad", false));
        Assert.True(made.Ok, made.Error);
        float[] was = await Sound(song), now = await Sound(made.Text!);
        Same(was, 16, now, 16, 12);
        Same(was, 32, now, 32, 12);
        if (bus) Same(was, 0, now, 0, 12);
    }
}
