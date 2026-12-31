using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Live;
using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// A kept take sounds as it was heard (M25): every case builds the song that <see cref="TakeHome"/> makes, and looks at the notes the block gets and at the sound of the
/// master. At 120 a bar of four beats is two seconds.
/// </summary>
public sealed class TakeHomeTests
{
    private const string Head = "composition \"t\" { ample 4 tempo 120 master-seed 1 }\n\n";
    private const string Lead = "synth lead {\n  wave sine\n}\n\n";
    private const string Line = "midi-clip line {\n  notes 1:0:1:50:90\n  bars 1\n}\n\n";
    private static readonly TakeFont Piano = new("Acoustic Grand Piano", "font.sf2", 0, 5, false);
    private static readonly TakeFont Drums = new("General MIDI kit", "rich.sf2", 0, 5, true);
    private static readonly SongEditContext Context = new(EngineRig.Spec, EngineRig.Parse, () => new ParseOptions());

    private static string Clip(string notes = "1:0:1:60:100", string place = "", int bars = 1) => $"midi-clip played-notes {place}{{\n  notes {notes}\n  bars {bars}\n}}\n";

    private static PlayedTake Take(string? block, TakeFont? font = null, int at = 1, int bars = 1, bool curves = false) =>
        new(font?.Drum == true, block, font ?? Piano, at, bars, at > 1, curves);

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "font.sf2"), Sf2Songs.Plain());
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "rich.sf2"), Sf2Songs.Rich());
        return rig;
    }

    private sealed record Kept(AmpleDocument Song, string Text, TakePlan Plan, BuildReport Report, EngineRig Rig)
    {
        public byte[] Data(string block, string role)
        {
            if (block == "master") return Rig.Master(Report);
            using Stream s = Rig.Bank.OpenData(Rig.Bank.GetTake(Report.Blocks.Single(b => b.Block == block).TakeId!).Data.First(d => d.Role == role || role == "audio").DataId);
            using MemoryStream m = new();
            s.CopyTo(m);
            return m.ToArray();
        }

        // the notes a block gets: bar, beat, pitch
        public IReadOnlyList<(int Bar, double Beat, int Pitch)> NotesOf(string block)
        {
            FromLine from = Song.Blocks.Single(b => b.Name == block).Froms.Single(f => f.Output == "notes");
            using JsonDocument notes = JsonDocument.Parse(Data(from.Block, "notes"));
            return [.. notes.RootElement.GetProperty("notes").EnumerateArray()
                .Select(n => (n.GetProperty("bar").GetInt32(), n.GetProperty("beat").GetDouble(), n.GetProperty("pitch").GetInt32())).Order()];
        }

        // the level is said with the peak of every block in every bar, so a red test tells where the sound stops
        public void Sounds(string block, double least, double from = 0, double to = double.PositiveInfinity) =>
            Assert.True(Peak(block, from, to) > least, string.Join('\n', Song.Blocks.Where(b => b.Type != "midi-clip").Select(b =>
                b.Name + ": " + string.Join(' ', Enumerable.Range(0, 6).Select(bar => Peak(b.Name, bar * 2, (bar * 2) + 2).ToString("0.0000", System.Globalization.CultureInfo.InvariantCulture)))))
                + "\n" + Text);

        public double Peak(string block, double from = 0, double to = double.PositiveInfinity)
        {
            byte[] wav = Data(block, "audio");
            float[] left = FloatTake.Is(wav) ? FloatTake.Decode(wav).Left : [.. ChannelAudio.Decode(wav).Buffer.Left.Select(s => s / 32768f)];
            int first = (int)(from * 44100), last = (int)Math.Min(left.Length, to * 44100);   // the rate of a build
            double peak = 0;
            for (int i = first; i < last; i++) peak = Math.Max(peak, Math.Abs(left[i]));
            return peak;
        }
    }

    private static async Task<Kept> Keep(EngineRig rig, string text, PlayedTake take, string clip = "played-notes")
    {
        AmpleDocument before = EngineRig.Parse(text);
        TakePlan plan = TakeHome.PlanOf(before, EngineRig.Spec, clip, take);
        SongEditResult made = TakeHome.Connect(text, Context, clip, take);
        Assert.Null(made.Error);
        AmpleDocument song = EngineRig.Parse(made.Text!);
        Assert.True(song.Diagnostics.All(d => d.Severity != Severity.Error), string.Join('\n', song.Diagnostics.Select(d => d.Message)) + "\n" + made.Text);
        BuildReport report = await rig.Engine.BuildAsync(Parser.Parse(made.Text!, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true }));   // as a build reads it: formulas worked out
        Assert.All(report.Blocks, b => Assert.True(b.Status is "rendered" or "cached", $"{b.Block}: {b.Status} {b.Message}\n{made.Text}"));
        return new Kept(song, made.Text!, plan, report, rig);
    }

    private static string? Value(AmpleDocument song, string block, string name) =>
        song.Blocks.Single(b => b.Name == block).Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"');

    private static LiveKit KitOf(EngineRig rig, BlockNode block) => LiveKitMaker.Of(
        block, EngineRig.Spec.Templates[block.Type], new Ample.Audio.Streaming.StreamTiming(1, 96000, 48000, 48000, 4, 4, false, false), 1, rig.ProjectRoot, null, 48000)!;

    private static string From(AmpleDocument song, string block, int at = 0) => song.Blocks.Single(b => b.Name == block).Froms[at].Block;

    [Fact]
    public async Task The_own_sound_becomes_a_gm_block_and_a_song_without_a_master_gets_one()
    {
        using EngineRig rig = await RigAsync();
        Kept kept = await Keep(rig, Head + Clip(), Take(null, Piano with { Bank = 0, Gain = 3.24 }));
        Assert.Equal((TakeWay.Font, "Acoustic Grand Piano > new master"), (kept.Plan.Way, kept.Plan.Words));
        Assert.Equal(("font.sf2", "5", "raw", "3.2 dB"), (
            Value(kept.Song, "acoustic-grand-piano", "file"), Value(kept.Song, "acoustic-grand-piano", "program"),
            Value(kept.Song, "acoustic-grand-piano", "level"), Value(kept.Song, "acoustic-grand-piano", "gain")));
        Assert.Equal([(1, 0, 60)], kept.NotesOf("acoustic-grand-piano"));
        kept.Sounds("master", 0.001);
    }

    [Fact]
    public async Task The_own_sound_is_as_loud_in_the_song_as_under_the_keys() => await OwnSoundIsAsLoud(even: false);

    [Fact]
    public async Task The_even_own_sound_is_as_loud_in_the_song_as_under_the_keys() => await OwnSoundIsAsLoud(even: true);

    private static async Task OwnSoundIsAsLoud(bool even)
    {
        using EngineRig rig = await RigAsync();
        long time = 0;
        LiveSoundFont live = LiveSoundFont.Load(new LiveSoundFontChoice("font.sf2", 0, 5, false, Even: even), EngineRig.Spec.Templates["gm"], rig.ProjectRoot, 48000, 48000)!;
        live.NoteOn(1, 60, 100, 0);
        float[] buffer = new float[960];
        double heard = 0;
        for (; time < 24000;)
        {
            time += 480;
            Array.Clear(buffer);   // a live sound is added to what is there
            live.Render(buffer, 480, 2, time);
            for (int i = 0; i < buffer.Length; i += 2) heard = Math.Max(heard, Math.Abs(buffer[i]));
        }

        Kept kept = await Keep(rig, Head + Clip(), Take(null, Piano with { Gain = live.RawGain }));
        // the gain is written with one decimal, so at most 0.05 dB off, and whole 16-bit steps
        Assert.True(Math.Abs(20 * Math.Log10(kept.Peak("acoustic-grand-piano") / heard)) < 0.1, $"{kept.Peak("acoustic-grand-piano")} in the song, {heard} live\n{kept.Text}");
    }

    [Fact]
    public async Task A_free_block_gets_the_clip_and_its_way_to_the_master()
    {
        using EngineRig rig = await RigAsync();
        Kept kept = await Keep(rig, Head + Lead + Clip(), Take("lead"));
        Assert.Equal((TakeWay.Connect, "lead"), (kept.Plan.Way, kept.Plan.Words));
        Assert.Equal([(1, 0, 60)], kept.NotesOf("lead"));
        kept.Sounds("master", 0.01);
    }

    [Fact]
    public async Task A_block_with_a_clip_plays_both_and_the_old_clip_stays_as_it_was()
    {
        using EngineRig rig = await RigAsync();
        string song = Head + Line + Lead.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal)
            + "master master {\n  from lead.audio -> audio\n}\n\n";
        Kept kept = await Keep(rig, song + Clip(place: "at 3 for 1 "), Take("lead", at: 3));
        Assert.Equal((TakeWay.Merge, "lead, with its clip"), (kept.Plan.Way, kept.Plan.Words));
        Assert.Contains(Line, kept.Text, StringComparison.Ordinal);
        Assert.Equal("line.notes |> merge(played-notes.notes |> shift(2bars))", Value(kept.Song, "lead-notes", "notes"));
        Assert.Equal([(1, 0, 50), (3, 0, 60)], kept.NotesOf("lead"));
        kept.Sounds("master", 0.01, 0, 0.4);
        Assert.True(kept.Peak("master", 2.5, 3.5) < 0.001);
        kept.Sounds("master", 0.01, 4, 4.4);   // bar 3, where it was played
    }

    [Fact]
    public async Task A_second_take_on_the_same_block_is_merged_as_well()
    {
        using EngineRig rig = await RigAsync();
        string first = Head + Line + Lead.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal) + Clip();
        string text = TakeHome.Connect(first, Context, "played-notes", Take("lead")).Text!;
        Kept kept = await Keep(rig, text + "\nmidi-clip more {\n  notes 2:0:1:72:100\n  bars 2\n}\n", Take("lead", bars: 2), "more");
        Assert.Equal([(1, 0, 50), (1, 0, 60), (2, 0, 72)], kept.NotesOf("lead"));
        kept.Sounds("master", 0.01, 2, 2.4);
    }

    // a clip with curves, a loop or more places cannot be merged: a copy of the block plays the take, through the same effects
    [Theory]
    [InlineData("  sustain on\n", false)]
    [InlineData("  loop on\n", false)]
    [InlineData("", true)]
    public async Task A_clip_that_cannot_be_merged_leaves_the_block_alone_and_a_copy_plays_the_take(string more, bool curves)
    {
        using EngineRig rig = await RigAsync();
        string song = Head + Line.Replace("  bars 1\n", "  bars 1\n" + more, StringComparison.Ordinal)
            + Lead.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal)
            + "reverb room {\n  from lead.audio -> audio\n}\n\nmaster master {\n  from room.audio -> audio\n}\n\n";
        Kept kept = await Keep(rig, song + Clip("2:0:1:60:100", bars: 2), Take("lead", bars: 2, curves: curves));
        Assert.Equal((TakeWay.Second, "copy of lead"), (kept.Plan.Way, kept.Plan.Words));
        Assert.Equal((1, 0, 50), kept.NotesOf("lead")[0]);
        Assert.Equal([(2, 0, 60)], kept.NotesOf("lead-take"));
        Assert.Equal(("lead-both", "lead", "lead-take"), (From(kept.Song, "room"), From(kept.Song, "lead-both"), From(kept.Song, "lead-both", 1)));
        kept.Sounds("master", 0.01, 2, 2.4);
        Assert.InRange(kept.Peak("lead-both", 0, 0.4) / kept.Peak("lead", 0, 0.4), 0.99, 1.01);   // the level that was there
    }

    [Fact]
    public async Task A_block_that_has_no_place_there_gets_a_copy_that_has()
    {
        using EngineRig rig = await RigAsync();
        string song = Head + "synth lead at 1 for 2 {\n  wave sine\n}\n\nmaster master {\n  from lead.audio -> audio\n}\n\nmidi-clip line at 1 for 1 {\n  notes 1:0:1:50:90\n}\n\n";
        song = song.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal);
        Kept kept = await Keep(rig, song + Clip(place: "at 5 for 1 "), Take("lead", at: 5));
        Assert.Equal(TakeWay.Second, kept.Plan.Way);
        kept.Sounds("master", 0.01, 8, 8.4);
    }

    [Fact]
    public async Task New_audio_goes_to_the_mixer_of_the_song_on_a_free_lane_or_a_new_one()
    {
        using EngineRig rig = await RigAsync();
        string song = Head + Line + Lead.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal)
            + "synth two {\n  wave sine\n  from line.notes -> notes\n}\n\nmixer mix {\n  inputs 2\n  gains -6 -3\n  from lead.audio -> audio1\n  from two.audio -> audio2\n}\n\n"
            + "limiter loud {\n  from mix.audio -> audio\n}\n\nmaster master {\n  from loud.audio -> audio\n}\n\n";
        Kept kept = await Keep(rig, song + Clip("3:0:1:60:100", bars: 3), Take(null, bars: 3));
        Assert.Equal("Acoustic Grand Piano > mix", kept.Plan.Words);
        Assert.Equal(("3", "-6 -3 0"), (Value(kept.Song, "mix", "inputs"), Value(kept.Song, "mix", "gains")));
        Assert.Equal("acoustic-grand-piano", From(kept.Song, "mix", 2));
        kept.Sounds("master", 0.001, 4, 4.4);
    }

    [Fact]
    public async Task A_master_that_plays_one_block_gets_a_mixer()
    {
        using EngineRig rig = await RigAsync();
        string song = Head + Line + Lead.Replace("  wave sine\n", "  wave sine\n  from line.notes -> notes\n", StringComparison.Ordinal)
            + "master master {\n  from lead.audio -> audio\n}\n\n";
        Kept kept = await Keep(rig, song + Clip("2:0:1:60:100", bars: 2), Take(null, bars: 2));
        Assert.Equal("Acoustic Grand Piano > new mixer", kept.Plan.Words);
        Assert.Equal(("mix", "lead", "acoustic-grand-piano"), (From(kept.Song, "master"), From(kept.Song, "mix"), From(kept.Song, "mix", 1)));
        kept.Sounds("master", 0.01, 0, 0.4);
        kept.Sounds("master", 0.001, 2, 2.4);
    }

    [Fact]
    public async Task Pads_without_drums_get_the_kit_that_sounded()
    {
        using EngineRig rig = await RigAsync();
        Kept kept = await Keep(rig, Head + Clip("1:0:1:70:100"), Take(null, Drums));
        Assert.Equal("9", Value(kept.Song, "general-midi-kit", "channel"));
        kept.Sounds("master", 0.001);
    }

    [Fact]
    public async Task The_kit_of_a_drums_block_plays_the_take_at_the_level_of_the_pads()
    {
        using EngineRig rig = await RigAsync();
        string song = Head + "drums beat {\n  kit 909\n  pattern \"snare:x...\"\n  bars 1\n}\n\nmaster master {\n  from beat.audio -> audio\n}\n\n";
        Kept kept = await Keep(rig, song + Clip("2:0:0.5:36:127", bars: 2), Take("beat", Drums, bars: 2) with { KitGain = LiveKitMaker.NotesGain(EngineRig.Parse(song).Blocks[0], null) });
        Assert.Equal((TakeWay.Kit, "kit of beat"), (kept.Plan.Way, kept.Plan.Words));
        // hits that cut each other are played by a pattern, not by notes
        AmpleDocument chokes = EngineRig.Parse(song.Replace("  bars 1\n", "  bars 1\n  choke open:hat\n", StringComparison.Ordinal));
        Assert.Equal(TakeWay.Pattern, TakeHome.PlanOf(chokes, EngineRig.Spec, null, Take("beat", Drums)).Way);
        Assert.Equal("909", Value(kept.Song, "beat-take", "kit"));
        kept.Sounds("master", 0.05, 2, 2.4);
        LiveKit live = KitOf(rig, EngineRig.Parse(song).Blocks.Single(b => b.Name == "beat"));
        live.NoteOn(1, 36, 127, 0);
        float[] buffer = new float[960];
        double heard = 0;
        for (long time = 480; time <= 24000; time += 480)
        {
            Array.Clear(buffer);   // a live sound is added to what is there
            live.Render(buffer, 480, 2, time);
            for (int i = 0; i < buffer.Length; i += 2) heard = Math.Max(heard, Math.Abs(buffer[i]));
        }

        // the mix of both holds the level of the kit: a note has none
        double lane = double.Parse(Value(kept.Song, "beat-both", "gains")!.Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(lane, -12, -4);
        Assert.InRange((20 * Math.Log10(kept.Peak("beat-take") / heard)) + lane, -0.2, 0.2);
    }

    // 64 steps: a sixteenth is four of them; 100 of 127 is strength 7; the second hit is a quarter of a step late, the third half a step
    [Fact]
    public async Task A_kit_of_samples_plays_the_take_as_a_pattern_and_again_after_another_quantize()
    {
        using EngineRig rig = await RigAsync();
        string kit = Path.Combine(rig.ProjectRoot, "samples", "mine");
        Directory.CreateDirectory(kit);
        File.WriteAllBytes(Path.Combine(kit, "kick.wav"), Wav.Encode([.. Enumerable.Range(0, 2000).Select(i => (short)(i % 50 < 25 ? 12000 : -12000))], 44100));
        File.WriteAllBytes(Path.Combine(kit, "snare.wav"), Wav.Encode([.. Enumerable.Range(0, 2000).Select(i => (short)(i % 20 < 10 ? 12000 : -12000))], 44100));
        string song = Head + "drums beat {\n  kit samples/mine\n  pattern \"kick:x...\"\n  bars 1\n  swing 20\n}\n\nmaster master {\n  from beat.audio -> audio\n}\n\n";
        PlayedTake take = Take("beat", Drums, at: 3) with { Hits = [new(1, 0, "kick", 100), new(1, 4.25 / 64, "snare", 127), new(1, 8.5 / 64, "kick", 1)] };
        Kept kept = await Keep(rig, song + Clip("1:0:0.25:36:100", "at 3 for 1 "), take);
        Assert.Equal((TakeWay.Pattern, "kit of beat"), (kept.Plan.Way, kept.Plan.Words));
        Assert.Equal("This kit plays a pattern: 64 steps a bar, each hit within 4 ms.", kept.Plan.Differs);
        string pattern = Value(kept.Song, "beat-take", "pattern")!;
        Assert.StartsWith("kick:x7.......x1>>.......", pattern, StringComparison.Ordinal);
        Assert.Contains(" snare:....x9>.....", pattern, StringComparison.Ordinal);
        Assert.Null(Value(kept.Song, "beat-take", "swing"));
        kept.Sounds("master", 0.05, 4, 4.1);
        SongEditResult again = TakeHome.Connect(kept.Text, Context, "played-notes", take with { Hits = [new(1, 0.5, "kick", 127)] });
        AmpleDocument changed = EngineRig.Parse(again.Text!);
        Assert.Equal("kick:" + new string('.', 32) + "x9" + new string('.', 31), Value(changed, "beat-take", "pattern"));
        Assert.Equal(kept.Song.Blocks.Count, changed.Blocks.Count);
    }

    // an own sound on a pad is a voice of the map, named after its note
    [Fact]
    public void An_own_sound_of_a_pad_goes_along_in_the_map_of_the_copy()
    {
        string song = Head + "drums beat {\n  kit 909\n  map \"note-100:samples/kit1/door\"\n  pattern \"kick:x...\"\n}\n\n" + Clip("1:0:1:100:127");
        PlayedTake take = Take("beat", Drums) with { Hits = [new(1, 0, "note-100", 127)] };
        Assert.Equal(TakeWay.Pattern, TakeHome.PlanOf(EngineRig.Parse(song), EngineRig.Spec, "played-notes", take).Way);
        AmpleDocument made = EngineRig.Parse(TakeHome.Connect(song, Context, "played-notes", take).Text!);
        Assert.Equal(("note-100:samples/kit1/door", "note-100:x9" + new string('.', 63)), (Value(made, "beat-take", "map"), Value(made, "beat-take", "pattern")));
    }

    // a song without drums with a sound file on a pad: the block is silent until a take is kept, then the hits sound as under the pads, beside the General MIDI kit
    [Fact]
    public async Task The_sound_files_of_the_pads_are_silent_until_a_take_is_kept_and_then_as_loud_as_they_were()
    {
        using EngineRig rig = await RigAsync();
        string folder = Path.Combine(rig.ProjectRoot, "samples", "pads-pads");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "door.wav"), Wav.Encode([.. Enumerable.Range(0, 8000).Select(i => (short)(i % 50 < 25 ? 12000 : -12000))], 44100));
        string song = PadSoundEdits.Set(Head, Context, null, 100, "samples/pads-pads", "door").Text!;
        AmpleDocument alone = EngineRig.Parse(song + "\nmaster out {\n  from pads.audio -> audio\n}\n");
        BuildReport silent = await rig.Engine.BuildAsync(alone);
        Assert.All(silent.Blocks, b => Assert.True(b.Status is "rendered" or "cached", $"{b.Block}: {b.Status} {b.Message}"));
        Assert.Equal(0, new Kept(alone, song, new TakePlan(TakeWay.Plays, string.Empty), silent, rig).Peak("pads"));

        PlayedTake hits = Take("pads", Drums) with { Hits = [new(1, 0.5, "note-100", 127)] };
        string first = TakeHome.Connect(song + "\n" + Clip("1:2:0.25:100:127").Replace("played-notes", "pads-notes", StringComparison.Ordinal), Context, "pads-notes", hits).Text!;
        Kept kept = await Keep(rig, first + "\n" + Clip("1:0:1:70:100"), Take(null, Drums with { Gain = 0 }));
        kept.Sounds("general-midi-kit", 0.001, 0, 0.4);
        kept.Sounds("pads-take", 0.05, 1, 1.15);
        Assert.Equal(0, kept.Peak("pads-take", 0, 0.9));
        kept.Sounds("master", 0.05, 1, 1.15);
        using LiveKit live = KitOf(rig, kept.Song.Blocks.Single(b => b.Name == "pads"));
        live.NoteOn(1, 100, 127, 0);
        float[] buffer = new float[960];
        double heard = 0;
        for (long time = 480; time <= 12000; time += 480)
        {
            Array.Clear(buffer);
            live.Render(buffer, 480, 2, time);
            for (int i = 0; i < buffer.Length; i += 2) heard = Math.Max(heard, Math.Abs(buffer[i]));
        }

        Assert.InRange(20 * Math.Log10(kept.Peak("pads-take") / heard), -0.2, 0.2);
    }

    [Fact]
    public async Task A_block_that_takes_no_notes_leaves_the_own_sound_and_says_so()
    {
        using EngineRig rig = await RigAsync();
        AmpleDocument song = EngineRig.Parse(Head + "sequencer beat {\n}\n");
        TakePlan plan = TakeHome.PlanOf(song, EngineRig.Spec, null, Take("beat"));
        Assert.Equal((TakeWay.Font, "beat (sequencer) plays no clip: the take plays Acoustic Grand Piano."), (plan.Way, plan.Differs));
    }

    [Fact]
    public void A_clip_that_plays_something_is_not_connected_again()
    {
        string song = Head + Line + "synth lead {\n  from line.notes -> notes\n}\n";
        Assert.Equal(TakeWay.Plays, TakeHome.PlanOf(EngineRig.Parse(song), EngineRig.Spec, "line", Take("lead")).Way);
        Assert.Equal(song, TakeHome.Connect(song, Context, "line", Take("lead")).Text);
    }
}
