using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using CurvePoint = Ample.Serendipity.MidiLive.CurvePoint;   // the language has points of a curve by bar too

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>M25 LK5 and LK6: a take in the text of a song. Every song that comes out is read again and must have no error.</summary>
public sealed class TakeWriterTests
{
    private const string Head = "composition \"t\" { ample 3 tempo 120 master-seed 1 }\n\n";
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    [Fact]
    public void Melody_and_drums_go_into_two_clips()
    {
        TakeWritten written = Write(Head, [Part([Note(0, 1, 60)]), Part([Note(0, 0.5, 36)], LiveTarget.Drums)]);
        Assert.Equal(["played-notes", "drums-notes"], written.Clips.Select(c => c.Clip));
        AmpleDocument song = Parse(written.Text!);
        Assert.Equal("1:0:1:60:100", Value(song, "played-notes", "notes"));
        Assert.Equal("1:0:0.5:36:100", Value(song, "drums-notes", "notes"));
    }

    [Fact]
    public void The_chosen_clip_takes_the_part_that_fits_it()
    {
        string text = Head + "midi-clip line {\n  notes 1:3:1:50:90\n}\n\nmidi-clip beat {\n  notes 1:0:1:36:90\n}\n\ndrum-voice kit {\n  from beat.notes -> notes\n}\n";
        KeptPart[] both = [Part([Note(0, 1, 60)]), Part([Note(1, 0.5, 38)], LiveTarget.Drums)];
        Assert.Equal(["line", "drums-notes"], Write(text, both, "line").Clips.Select(c => c.Clip));
        TakeWritten drums = Write(text, both, "beat");
        Assert.Equal(["played-notes", "beat"], drums.Clips.Select(c => c.Clip));
        Assert.Equal("1:0:1:36:90 1:1:0.5:38:100", Value(Parse(drums.Text!), "beat", "notes"));
    }

    [Fact]
    public void The_line_says_when_the_built_sound_does_not_play_the_pressure_or_the_drums()
    {
        KeptNote pressed = Note(0, 1, 60) with { Marks = ";pressure=50" };
        const string silent = "The pressure is in the notes, but the built sound does not play it: that takes a synth or sampler with a route from pressure.";
        string plain = Head + "synth lead {\n  osc 1 {\n    wave saw\n  }\n}\n";
        string routed = Head + "synth lead {\n  osc 1 {\n    wave saw\n  }\n  mod 1 {\n    from pressure\n    to amp.level\n    amount 50 %\n  }\n}\n";
        KeptPart part = Part([pressed]) with { Block = "lead" };
        Assert.Contains(silent, new TakeWriter(Parse, Spec).Write(plain, [part], null, false, 2).Remarks);
        Assert.DoesNotContain(silent, new TakeWriter(Parse, Spec).Write(routed, [part], null, false, 2).Remarks);
        Assert.Contains("The pressure was simplified: up to 12 % off.", Write(Head, [Part([pressed with { PressureError = 12.4 }])]).Remarks);
        Assert.Contains(Write(Head, [Part([Note(0, 1, 36)], LiveTarget.Drums)]).Remarks, r => r.StartsWith("A drums block does not play", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("  notes 1:0:1:50:90\n  ppq 480\n")]
    [InlineData("  melody c4:1 d4:1\n")]
    [InlineData("  notes src.notes |> transpose(12)\n")]
    public void A_clip_that_notes_would_break_or_silence_is_left_alone(string body)
    {
        string text = Head + "midi-clip src {\n  notes 1:0:1:50:90\n}\n\nmidi-clip line {\n" + body + "}\n";
        TakeWritten written = Write(text, [Part([Note(0, 1, 60)])], "line");
        Assert.Equal("played-notes", written.Clips[0].Clip);
        Assert.Contains(body, written.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_note_over_a_bar_line_is_tied_pieces_with_a_tie_of_their_own()
    {
        string text = Head + "midi-clip line {\n  notes 1:0:1:50:90;tie=7\n}\n";
        TakeWritten written = Write(text, [Part([Note(3, 6, 60) with { Marks = ";pressure=50" }], to: 12)], "line");
        // from beat 3 to beat 9: one beat in bar 1, bar 2 whole, one beat in bar 3; the pressure stands on the first piece
        Assert.Equal("1:0:1:50:90;tie=7 1:3:1:60:100;pressure=50;tie=8 2:0:4:60:100;tie=8 3:0:1:60:100;tie=8", Value(Parse(written.Text!), "line", "notes"));
        Assert.Null(Parse(written.Text!).Blocks[0].Parameters.FirstOrDefault(p => p.Name == "bars"));   // 8 when it is not written: long enough
    }

    [Fact]
    public void A_take_in_a_later_meter_stands_in_the_bars_of_the_clip()
    {
        // the clip starts in bar 13 (beat 44) of a song that is in 3/4 from bar 9: a note from beat 46 of two beats is one beat in its bar 1 and one in bar 2
        TakeWritten written = Write(SongMapStudioTests.Song, [Part([Note(46, 2, 60)], from: 44, to: 50) with { InSong = true }], "line");
        Assert.Equal("1:0:1:60:100 1:2:1:60:100;tie=1 2:0:1:60:100;tie=1", Value(Parse(written.Text!), "line", "notes"));
    }

    [Fact]
    public void The_clip_gets_longer_when_the_take_is_and_never_shorter()
    {
        string text = Head + "midi-clip line {\n  notes 1:0:1:50:90\n  bars 2\n}\n";
        Assert.Equal("3", Value(Parse(Write(text, [Part([Note(8, 1, 60)], to: 12)], "line").Text!), "line", "bars"));
        Assert.Equal("2", Value(Parse(Write(text, [Part([Note(0, 1, 60)])], "line").Text!), "line", "bars"));
        TakeWritten far = Write(Head, [Part([Note(2048, 1, 60)], to: 2052)]);   // bar 513
        Assert.Null(far.Text);
        Assert.Contains("512", far.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Replace_takes_out_what_begins_in_the_bars_of_the_take_and_add_does_not()
    {
        // the tied note begins in bar 1 and stays whole; the one of bar 2 goes
        string text = Head + "midi-clip line {\n  notes 1:3:1:50:90;tie=1 2:0:1:50:90;tie=1 2:2:1:52:90 3:0:1:53:90\n}\n";
        KeptPart[] bar2 = [Part([Note(5, 1, 60)], from: 4, to: 8)];
        Assert.Equal("1:3:1:50:90;tie=1 2:0:1:50:90;tie=1 2:1:1:60:100 3:0:1:53:90", Value(Parse(Write(text, bar2, "line", replace: true).Text!), "line", "notes"));
        Assert.Equal(5, Value(Parse(Write(text, bar2, "line").Text!), "line", "notes").Split(' ').Length);
    }

    [Fact]
    public void The_same_take_written_again_replaces_what_it_wrote()
    {
        TakeWritten first = Write(Head, [Part([Note(0.1, 1, 60)])]);
        TakeWritten again = new TakeWriter(Parse, Spec).Write(first.Text!, [Part([Note(0, 1, 60)])], null, false, 2, first.Clips);
        Assert.Equal("1:0:1:60:100", Value(Parse(again.Text!), "played-notes", "notes"));
        Assert.Single(Parse(again.Text!).Blocks);
    }

    [Fact]
    public void A_take_in_the_song_goes_to_the_place_of_the_clip()
    {
        string text = Head + "midi-clip line at 17 for 8 {\n  notes 1:0:1:50:90\n}\n";
        KeptPart part = Part([Note(72, 1, 60)], from: 72, to: 76) with { InSong = true };   // bar 19
        Assert.Equal("1:0:1:50:90 3:0:1:60:100", Value(Parse(Write(text, [part], "line").Text!), "line", "notes"));
        KeptPart before = Part([Note(8, 1, 60)], from: 8, to: 12) with { InSong = true };   // bar 3: the clip does not play there
        Assert.Equal("played-notes", Write(text, [before], "line").Clips[0].Clip);
    }

    [Fact]
    public void Wheel_modulation_pedal_and_a_free_controller_become_the_curves_of_the_clip()
    {
        KeptPart part = Part([Note(0, 4, 60)]) with
        {
            Lanes =
            [
                new KeptLane(TakeLane.Bend, 8192, [(1, 16383), (2, 8192)]), new KeptLane(1, 0, [(2, 127)]), new KeptLane(64, 0, [(1, 127), (3, 0)]),
                new KeptLane(74, 20, [(2, 100)]),
            ],
        };
        AmpleDocument song = Parse(Write(Head, [part], bend: 12).Text!);
        Assert.Equal("auto(1:0 hold, 1.25:100 hold, 1.5:0)", Value(song, "played-notes", "bend"));
        Assert.Equal("12", Value(song, "played-notes", "bend_range"));
        Assert.Equal("auto(1:0 hold, 1.5:100)", Value(song, "played-notes", "modwheel"));
        Assert.Equal("auto(1:0 hold, 1.25:100 hold, 1.75:0)", Value(song, "played-notes", "sustain"));
        Assert.Equal("74=auto(1:20 hold, 1.5:100)", Value(song, "played-notes", "cc"));
        foreach (string name in new[] { "modwheel", "sustain", "cc" }) Assert.Null(ClipControlSyntax.Problem(name, Value(song, "played-notes", name)));
    }

    [Theory]
    [InlineData("gm", "cc", "11=auto(1:127 hold, 1.5:90)")]   // the controller as it was played
    [InlineData("synth", "expression", "auto(1:0 hold, 1.5:-5.98)")]   // 40 log10(90 / 127) is -5.98
    [InlineData("", "expression", "auto(1:0 hold, 1.5:-6)")]   // who plays it is not known: whole dB is read by all
    public void A_level_is_written_as_fine_as_the_block_that_plays_it_reads(string type, string name, string value)
    {
        string player = type == "gm" ? "gm lead {\n}\n" : type == "synth" ? "synth lead {\n  wave sine\n}\n" : string.Empty;
        KeptPart part = Part([Note(0, 4, 60)]) with { Block = type.Length > 0 ? "lead" : null, Lanes = [new KeptLane(11, 127, [(2, 90)])] };
        TakeWritten written = new TakeWriter(Parse, Spec).Write(Head + player, [part], null, false, 2);
        Assert.Equal(value, Value(Parse(written.Text!), "played-notes", name));
    }

    [Fact]
    public void A_small_bend_is_written_as_it_was_played_in_the_range_of_the_wheel()
    {
        // an eighth of the way up is 8192 + 1024: 12.5 percent of 12 semitones
        KeptPart part = Part([Note(0, 4, 60)]) with { Lanes = [new KeptLane(TakeLane.Bend, 8192, [(1, 9216), (2, 8192)])] };
        AmpleDocument song = Parse(Write(Head, [part], bend: 12).Text!);
        Assert.Equal("12", Value(song, "played-notes", "bend_range"));
        Assert.Equal("auto(1:0 hold, 1.25:12.5 hold, 1.5:0)", Value(song, "played-notes", "bend"));
    }

    private static readonly TakeSounds Sounds = new(4) { Font = s => new TakeFont(s.Font!.Drum ? "General MIDI kit" : "Electric Piano 1", s.Font.File, 0, s.Font.Program, s.Font.Drum, 6) };

    private static AmpleDocument Heard(string text, KeptPart[] parts, string? chosen = null, IReadOnlyList<WrittenClip>? before = null)
    {
        TakeWritten written = new TakeWriter(Parse, Spec).Write(text, parts, chosen, false, 2, before, Sounds);
        Assert.Null(written.Error);
        AmpleDocument song = Parse(written.Text!);
        Assert.DoesNotContain(song.Diagnostics, d => d.Severity == Severity.Error);
        return song;
    }

    private static (string? Clip, string Words) Plan(string text, KeptPart part, string? chosen = null)
    {
        (string? clip, TakePlan plan) = new TakeWriter(Parse, Spec).PlanOf(Parse(text), part, chosen, null, Sounds);
        return (clip, TakeWords.WithSound([(clip, plan)]));
    }

    private static string Feeds(AmpleDocument song, string block) => string.Join(' ', song.Blocks.First(b => b.Name == block).Froms.Select(f => f.Block));

    [Fact]
    public void Keys_and_pads_without_a_block_get_their_sounds_and_a_mix()
    {
        AmpleDocument song = Heard(Head, [Part([Note(0, 1, 60)]), Part([Note(0, 0.5, 36)], LiveTarget.Drums)]);
        Assert.Equal(("played-notes", "drums-notes"), (Feeds(song, "electric-piano-1"), Feeds(song, "general-midi-kit")));
        Assert.Equal(("4", "raw", "6 dB"), (Value(song, "electric-piano-1", "program"), Value(song, "electric-piano-1", "level"), Value(song, "electric-piano-1", "gain")));
        Assert.Equal(("mix", "electric-piano-1 general-midi-kit"), (Feeds(song, "master"), Feeds(song, "mix")));
        Assert.Equal((null, "New clip + Electric Piano 1 > new master"), Plan(Head, Part([Note(0, 1, 60)])));
    }

    [Fact]
    public void The_block_that_was_played_gets_the_take_in_its_own_clip_or_merged_with_it()
    {
        const string lead = "synth lead {\n  wave sine\n  from line.notes -> notes\n}\n";
        KeptPart part = Part([Note(0, 1, 60)]) with { Block = "lead" };
        string plain = Head + "midi-clip line {\n  notes 1:3:1:50:90\n}\n\n" + lead;
        Assert.Equal(("line", "Into line"), Plan(plain, part));
        Assert.Equal("1:0:1:60:100 1:3:1:50:90", Value(Heard(plain, [part]), "line", "notes"));
        // two instruments play the clip: the other one keeps its notes
        string shared = plain + "\nbass low {\n  from line.notes -> notes\n}\n";
        Assert.Equal((null, "Into lead, with its clip"), Plan(shared, part));
        AmpleDocument song = Heard(shared, [part]);
        Assert.Equal(("1:3:1:50:90", "line", "lead-notes"), (Value(song, "line", "notes"), Feeds(song, "low"), Feeds(song, "lead")));
        Assert.Equal("line.notes |> merge(played-notes.notes)", Value(song, "lead-notes", "notes"));
        // a locked clip is not written into
        Assert.Null(Plan(plain.Replace("line {", "line lock {", StringComparison.Ordinal), part).Clip);
        // a take with a curve would bend the notes that are there: a copy of the block
        KeptPart bent = part with { Lanes = [new KeptLane(TakeLane.Bend, 8192, [(1, 16383)])] };
        Assert.Equal((null, "New clip + copy of lead"), Plan(plain, bent));
    }

    [Fact]
    public void A_new_clip_stands_at_the_bar_it_was_played_and_an_old_place_gets_as_long_as_the_take()
    {
        // bar 9 starts at beat 32; the take ends in bar 10
        KeptPart part = Part([Note(33, 1, 60), Note(37, 1, 62)], from: 32, to: 40) with { InSong = true };
        AmpleDocument song = Heard(Head, [part]);
        Part place = Assert.Single(song.Blocks.First(b => b.Name == "played-notes").Parts);
        Assert.Equal((9, 2, "1:1:1:60:100 2:1:1:62:100"), (place.At, place.Length, Value(song, "played-notes", "notes")));
        string placed = Head + "midi-clip line at 9 for 1 {\n  notes 1:0:1:50:90\n}\n\nsynth lead {\n  wave sine\n  from line.notes -> notes\n}\n";
        Part longer = Assert.Single(Heard(placed, [part with { Block = "lead" }]).Blocks.First(b => b.Name == "line").Parts);
        Assert.Equal((9, 2), (longer.At, longer.Length));
        // before the clip: it stays, and the block plays both
        KeptPart before = Part([Note(8, 1, 60)], from: 8, to: 12) with { InSong = true, Block = "lead" };   // bar 3
        AmpleDocument both = Heard(placed, [before]);
        Assert.Equal("line.notes |> shift(6bars) |> merge(played-notes.notes)", Value(both, "lead-notes", "notes"));
        Assert.Equal(3, both.Blocks.First(b => b.Name == "played-notes").Parts.Single().At);
    }

    [Theory]
    [InlineData(false, "played-notes")]
    [InlineData(true, "drums-notes")]
    public void A_take_on_a_drums_block_plays_its_kit_and_leaves_the_block_alone(bool onPads, string clip)
    {
        const string beat = "drums beat {\n  kit 808\n  pattern \"kick:x...\"\n}\n";
        KeptPart part = Part([Note(0, 1, 38)], onPads ? LiveTarget.Drums : LiveTarget.Melody) with { Block = "beat" };
        Assert.Equal((null, "New clip + kit of beat"), Plan(Head + beat, part, "beat"));
        AmpleDocument song = Heard(Head + beat, [part], "beat");
        Assert.Empty(song.Blocks.First(b => b.Name == "beat").Froms);
        Assert.Equal((clip, "808", string.Empty), (Feeds(song, "beat-take"), Value(song, "beat-take", "kit"), Value(song, "beat-take", "pattern")));
        Assert.Equal("1:0:1:38:100", Value(song, clip, "notes"));
    }

    [Fact]
    public void The_same_take_kept_again_makes_no_second_sound()
    {
        TakeWriter writer = new(Parse, Spec);
        TakeWritten first = writer.Write(Head, [Part([Note(0.1, 1, 60)])], null, false, 2, null, Sounds);
        AmpleDocument again = Heard(first.Text!, [Part([Note(0, 1, 60)])], null, first.Clips);
        Assert.Equal((4 - 1, "1:0:1:60:100"), (again.Blocks.Count, Value(again, "played-notes", "notes")));   // the clip, its sound and the master
    }

    [Fact]
    public void The_clip_only_is_written_without_a_connection()
    {
        KeptPart lead = Part([Note(0, 1, 60)]) with { Block = "lead" };
        AmpleDocument song = Parse(Write(Head + "synth lead {\n  wave sine\n}\n", [lead]).Text!);
        Assert.Empty(song.Blocks.First(b => b.Name == "lead").Froms);
        Assert.Equal("New clip, not connected", TakeWords.ClipOnly([null]));
    }

    [Fact]
    public void An_effect_the_keys_left_out_is_named_for_the_block_that_was_played()
    {
        LiveEffectsReport report = new("lead", "fast", [new LiveLeftOut("room", "reverb", 20, "adds 20.0 ms")], 20, 0);
        TakeSounds sounds = Sounds with { Effects = () => report };
        KeptPart part = Part([Note(0, 1, 60)]);
        Assert.Contains("the keys left out that effect", sounds.LeftOut([part with { Block = "lead" }]), StringComparison.Ordinal);
        Assert.Null(sounds.LeftOut([part with { Block = "other" }]));
        Assert.Null((Sounds with { Effects = () => report with { InSong = true } }).LeftOut([part with { Block = "lead" }]));
    }

    [Fact]
    public void An_instrument_without_a_pedal_gets_the_notes_as_long_as_the_pedal_held_them()
    {
        string text = Head + "synth lead {\n  wave sine\n}\n";
        KeptPart part = Part([Note(0, 1, 60), Note(2, 0.5, 60), Note(3.5, 0.5, 62)]) with { Block = "lead", Lanes = [new KeptLane(64, 0, [(0.5, 127), (3, 0)])] };
        TakeWritten written = Write(text, [part]);
        AmpleDocument song = Parse(written.Text!);
        // the first until the key is struck again at 2, the second until the pedal comes up at 3, the third was played without the pedal
        Assert.Equal("1:0:2:60:100 1:2:1:60:100 1:3.5:0.5:62:100", Value(song, "played-notes", "notes"));
        Assert.Equal(string.Empty, Value(song, "played-notes", "sustain"));
        Assert.Contains("The pedal is in the length of the notes.", written.Remarks);
    }

    [Fact]
    public void A_take_changes_a_curve_only_inside_its_own_bars()
    {
        string text = Head + "midi-clip line {\n  notes 1:0:1:50:90 4:0:1:50:90\n  modwheel auto(1:0, 5:80)\n}\n";
        KeptPart part = Part([Note(4, 1, 60)], from: 4, to: 8) with { Lanes = [new KeptLane(1, 127, [])] };
        // the line is at 20 at bar 2 and at 40 at bar 3; in between the wheel stood at 100
        Assert.Equal("auto(1:0, 1.99975:20 hold, 2:100 hold, 3:40, 5:80)", Value(Parse(Write(text, [part], "line").Text!), "line", "modwheel"));
    }

    [Fact]
    public void A_curve_the_take_cannot_go_into_stays_and_is_named()
    {
        string text = Head + "midi-clip line {\n  notes 1:0:1:50:90\n  modwheel lfo(4, 0, 100)\n}\n";
        TakeWritten written = Write(text, [Part([Note(0, 1, 60)]) with { Lanes = [new KeptLane(1, 0, [(1, 90)])] }], "line");
        Assert.Equal("lfo(4, 0, 100)", Value(Parse(written.Text!), "line", "modwheel"));
        Assert.Contains("The modwheel of the clip stays as it is written.", written.Remarks);
    }

    [Fact]
    public void Two_bend_ranges_become_the_larger_one()
    {
        string text = Head + "midi-clip line {\n  notes 3:0:1:50:90\n  bend auto(1:0 hold, 3:100)\n}\n";   // 2 semitones when it is not written
        KeptPart part = Part([Note(0, 1, 60)]) with { Lanes = [new KeptLane(TakeLane.Bend, 8192, [(1, 0), (2, 8192)])] };
        AmpleDocument song = Parse(Write(text, [part], "line", bend: 12).Text!);
        Assert.Equal("12", Value(song, "line", "bend_range"));
        Assert.Equal("auto(1:0 hold, 1.25:-100 hold, 1.5:0 hold, 3:16.67)", Value(song, "line", "bend"));   // 2 of 12 semitones is 16.67 %
    }

    [Theory]
    [InlineData("bend", 16383, 10000)]   // a bend counts in hundredths of a percent
    [InlineData("bend", 0, -10000)]
    [InlineData("bend", 10923, 3334)]   // 2731 of 8192 is 33.337 percent
    [InlineData("bend", 8192, 0)]
    [InlineData("bend", 12288, 5000)]
    [InlineData("percent", 127, 100)]
    [InlineData("percent", 64, 50)]
    [InlineData("onoff", 63, 0)]
    [InlineData("onoff", 64, 100)]
    [InlineData("pan", 0, -100)]
    [InlineData("pan", 64, 0)]
    [InlineData("pan", 127, 100)]
    [InlineData("db", 127, 0)]
    [InlineData("db", 64, -12)]   // 40 log10(64 / 127) is -11.9
    [InlineData("db", 0, -96)]
    [InlineData("raw", 93, 93)]
    public void A_midi_value_has_its_place_in_the_unit_of_the_clip(string unit, int value, int expected) => Assert.Equal(expected, ClipCurve.Value(value, unit));

    [Fact]
    public void A_glide_is_a_line_and_a_thousand_moves_stay_a_bounded_text()
    {
        KeptLane glide = new(74, 0, [.. Enumerable.Range(1, 100).Select(i => (i * 0.02, i))]);   // straight up in two beats
        Assert.Equal([new CurvePoint(0, 0, false), new CurvePoint(2, 100, true)], ClipCurve.With([], glide, "raw", 0, 4, false));
        KeptLane wild = new(74, 0, [.. Enumerable.Range(1, 20_000).Select(i => (i * 0.01, i * 37 % 128))]);
        Assert.InRange(ClipCurve.With([], wild, "raw", 0, 200, false).Count, 2, 1002);
    }

    private static KeptNote Note(double start, double length, int pitch) => new(start, length, pitch, 100);

    private static KeptPart Part(KeptNote[] notes, LiveTarget target = LiveTarget.Melody, double from = 0, double to = 4) => new(target, null, notes, [], from, to, false);

    private static TakeWritten Write(string text, KeptPart[] parts, string? chosen = null, bool replace = false, double bend = 2)
    {
        TakeWritten written = new TakeWriter(Parse, Spec).Write(text, parts, chosen, replace, bend);
        if (written.Text is { } made) Assert.DoesNotContain(Parse(made).Diagnostics, d => d.Severity == Severity.Error);
        return written;
    }

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    private static string Value(AmpleDocument song, string block, string name) =>
        song.Blocks.First(b => b.Name == block).Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim('"') ?? string.Empty;
}
