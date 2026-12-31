using System.IO;
using Ample.Audio.Live;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// What is chosen stays chosen, and a take keeps the sound it was heard with (2026-12-24: a take on strings became the own sound of the keyboard, because the block is in a closed group).
/// </summary>
public sealed class ChosenBlockTests
{
    private const string Empty = "composition \"new\" { ample 3  tempo 120  master-seed 1 }\n";

    private const string Song = """
        composition "bloom" { ample 3  tempo 142  master-seed 1 }

        midi-clip bloom_n at 1 for 8 {
          notes 1:0:1:50:90
        }

        gm strings {
          program 48
          gain -7
          from bloom_n.notes -> notes
        }

        gm choir {
          program 52
          from bloom_n.notes -> notes
        }

        mixer mix {
          from strings.audio -> audio1
          from choir.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }

        view {
          group bloom {
            title "Bloom"
            member bloom_n
            member strings
            member choir
          }
        }

        """;

    private static readonly LiveSound Phone = new(null, new LiveSoundFontChoice("pack:musescore-general", 0, 124, false), "Telephone Ring");

    private static LiveSound On(string block, int program) =>
        new(new BlockNode { Type = "gm", Name = block, RawName = block }, new LiveSoundFontChoice("pack:musescore-general", 0, program, false), block);

    // with the General MIDI pack, whatever this machine has: another test that plays without it says so for the whole process
    private static TakeSounds Sounds(int own) => new(own) { Font = s => LiveSounds.Written(s, packMissing: false) };

    private static async Task With(string text, Action<SongDocument> test)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-chosen-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SongDocument doc = new(session, Path.Combine(folder, "bloom.amplet"), text.ReplaceLineEndings("\n"));
                WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
                test(doc);
                doc.Close();
            });
        }

        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // the journal of the project is still being written: the folder stays in the temp folder
        }
    }

    // the edit is in the song and the board was shown again
    private static void Checked(SongDocument doc, Action edit)
    {
        int checks = 0;
        void Count(IReadOnlyList<Diagnostic> _) => checks++;
        doc.Checked += Count;
        edit();
        WpfThread.PumpUntil(() => checks > 0, 0, 60_000);
        doc.Checked -= Count;
    }

    [Fact]
    public Task A_block_in_a_closed_group_stays_chosen_while_the_song_changes() => With(Song, doc =>
    {
        doc.SelectBlock("strings");
        for (int i = 1; i <= 10; i++)
        {
            string gain = "-" + (i + 7);
            Checked(doc, () => doc.SetParameter("strings", "gain", gain));
            Assert.Equal(("strings", "strings"), (doc.ChosenBlock, doc.SelectedNode?.Name));
        }

        Checked(doc, () => doc.EditSong((text, _) => SongEditResult.Of(text.Replace("tempo 142", "tempo 140", StringComparison.Ordinal)), "Source"));
        Assert.Equal("strings", doc.ChosenBlock);
        Checked(doc, () => doc.EditSong((text, _) => SongEditResult.Of(text.Replace("gm strings {", "gm strings", StringComparison.Ordinal)), "Half typed"));
        Assert.Equal("strings", doc.ChosenBlock);   // the song cannot be read for a moment
        Checked(doc, doc.Undo);
        Assert.Equal("strings", doc.SelectedNode?.Name);
    });

    [Fact]
    public Task The_choice_goes_along_with_a_new_name_and_ends_with_the_block() => With(Song, doc =>
    {
        List<string?> told = [];
        doc.SelectBlock("strings");
        doc.SelectionChanged += told.Add;
        Checked(doc, () => Assert.Null(doc.RenameBlock("strings", "violins")));
        Assert.Equal("violins", doc.ChosenBlock);
        Assert.Equal(["violins"], told);
        Checked(doc, () => doc.EditSong(
            (text, _) => SongEditResult.Of(text.Replace("  from violins.audio -> audio1\n", string.Empty, StringComparison.Ordinal)
                .Replace("    member violins\n", string.Empty, StringComparison.Ordinal)
                .Replace("gm violins {\n  program 48\n  gain -7\n  from bloom_n.notes -> notes\n}\n", string.Empty, StringComparison.Ordinal)), "Deleted"));
        Assert.Null(doc.ChosenBlock);
        Assert.Equal([null], told[1..]);
    });

    [Fact]
    public Task Opening_and_closing_the_group_and_another_choice_are_followed() => With(Song, doc =>
    {
        doc.SelectBlock("strings");
        doc.OpenGroup("bloom");
        Assert.Equal("strings", doc.ChosenBlock);
        doc.SelectBlock("choir");
        doc.OpenGroup(null);
        Assert.Equal("choir", doc.ChosenBlock);
        Assert.Equal("choir", Chosen(doc, "bloom"));   // a click on the closed group is for the board, the keys play on
        Assert.Equal("mix", Chosen(doc, "mix"));
        Assert.Null(Chosen(doc, null));

        static string? Chosen(SongDocument song, string? block)
        {
            song.SelectBlock(block);
            return song.ChosenBlock;
        }
    });

    // the line that a group was made was gone at once: the choice of its card wrote the line of the keys over it
    [Fact]
    public Task A_group_that_is_made_is_said_together_with_what_the_keys_play() => With(Song[..Song.IndexOf("view {", StringComparison.Ordinal)], doc =>
    {
        Checked(doc, () => doc.SetParameter("choir", "gain", "-3"));   // the board has its cards after a check
        doc.SelectBlock("strings");
        string last = string.Empty;
        doc.StatusChanged += line => last = line;
        doc.GroupForPicture();
        Assert.Equal("Made Group 1 of 2 blocks. The keys still play strings.", last);
        Assert.Equal("strings", doc.ChosenBlock);
    });

    [Fact]
    public Task Blocks_that_are_pasted_are_chosen_and_the_keys_follow() => With(Song, doc =>
    {
        Checked(doc, () => doc.SetParameter("choir", "gain", "-3"));   // the board has its cards after a check
        doc.SelectBlock("mix");
        Checked(doc, () => Assert.True(doc.RunBoardCommand("board-duplicate")));
        Assert.StartsWith("mix", doc.ChosenBlock, StringComparison.Ordinal);
        Assert.NotEqual("mix", doc.ChosenBlock);
    });

    // the whole way: played on strings, a knob in between, nothing chosen at Keep and the own sound at Telephone Ring
    [Fact]
    public Task A_take_on_strings_is_kept_on_strings_whatever_is_chosen_at_Keep() => With(Song, doc =>
    {
        KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } }) { OwnProgram = 124 };
        doc.SelectBlock("strings");
        long now = System.Diagnostics.Stopwatch.GetTimestamp(), beat = System.Diagnostics.Stopwatch.Frequency / 2;
        panel.Takes.Hear(Played.On(now - (3 * beat), 60) with { Block = "strings", Sound = On("strings", 48) });
        panel.Takes.Hear(Played.Off(now - (2 * beat), 60) with { Block = "strings" });
        Assert.True(panel.KeepPlayed());
        Checked(doc, () => doc.SetParameter("choir", "gain", "-3"));
        doc.SelectBlock(null);
        panel.ChooseBars(0, 1);
        Assert.Equal("Played on strings", panel.PlayedOnText);
        Assert.Equal("Into strings, with its clip", panel.KeepLines.Does);
        Assert.NotEqual(string.Empty, panel.KeepReviewed());
        Assert.DoesNotContain("124", doc.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("telephone", doc.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("merge(played-notes.notes)", doc.Text, StringComparison.Ordinal);
        panel.Closed();
    });

    private const string Twilight = """
        composition "twilight" { ample 3  tempo 120  master-seed 1 }

        midi-clip old_notes at 5 for 4 {
          notes 1:0:1:50:90
        }

        synth harm at 5 for 4 {
          from old_notes.notes -> notes
          wave saw
          attack 31 ms
        }

        reverb bloom_space {
          from harm.audio -> audio
        }

        synth other {
          wave sine
        }

        mixer mix {
          inputs 2
          gains "-6.5 0"
          pan "l30 c"
          from bloom_space.audio -> audio1
          from other.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }

        """;

    // the instrument of a sound set: everything of it comes along, its old notes do not
    [Theory]
    [InlineData(Empty)]
    [InlineData(Song)]
    public Task An_instrument_of_another_song_comes_along_with_its_effects_and_its_place_in_the_mix(string into) => With(into, doc =>
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        TakeOrigin origin = new("C:/songs/05-Twilight.amplet", Twilight.ReplaceLineEndings("\n"), t => Parser.Parse(t, spec));
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) };
        TakeSounds sounds = new(124) { From = "05-Twilight.amplet", Origin = origin };
        Assert.Null(doc.StuckOnTake([part], null, sounds));
        Assert.StartsWith("New clip + harm of 05-Twilight > ", TakeWords.WithSound(doc.PlansOfTake([part], null, sounds)), StringComparison.Ordinal);
        string text = doc.Text;
        TakeWritten written = new(null, null, [], []);
        Checked(doc, () => written = doc.KeepTake([part], false, 2, null, sounds));
        Assert.Null(written.Error);
        AmpleDocument now = Parser.Parse(doc.Text, spec);
        Assert.DoesNotContain(now.Diagnostics, d => d.Severity == Severity.Error);
        BlockNode harm = now.Blocks.Single(b => b.Name == "harm"), space = now.Blocks.Single(b => b.Name == "bloom_space");
        Assert.Equal(("synth", "played-notes"), (harm.Type, Assert.Single(harm.Froms).Block));
        Assert.Empty(harm.Parts);   // not in the bars it had there
        Assert.Equal("31 ms", harm.Parameters.Single(p => p.Name == "attack").Value);
        Assert.Equal("harm", Assert.Single(space.Froms).Block);
        BlockNode mix = now.Blocks.Single(b => b.Type == "mixer" && b.Froms.Any(f => f.Block == "bloom_space"));
        Assert.Contains("-6.5", mix.Parameters.Single(p => p.Name == "gains").Value, StringComparison.Ordinal);
        Assert.DoesNotContain(now.Blocks, b => b.Name is "old_notes" or "other" || b.Type == "gm" && !into.Contains(b.Name, StringComparison.Ordinal));
        Assert.Equal("harm", doc.ChosenBlock);

        // the next take goes into the same block, also when it was changed: no second copy
        (string from, string name, string type) = Assert.Single(written.Brought);
        Assert.Equal(("harm", "harm", "synth"), (from, name, type));
        TakeSounds again = sounds with { Brought = [new BroughtBlock("e", "harm", "b", "harm", "synth")] };
        AmpleDocument changed = Parser.Parse(doc.Text.Replace("attack 31 ms", "attack 5 ms", StringComparison.Ordinal), spec);
        TakeWritten second = new TakeWriter(t => Parser.Parse(t, spec), spec, () => new ParseOptions()).Write(changed.Text, [part], null, false, 2, null, again);
        Assert.Null(second.Error);
        Assert.Empty(second.Brought);
        Assert.Single(Parser.Parse(second.Text!, spec).Blocks, b => b.Type == "synth" && b.Parameters.Any(p => p.Value == "5 ms"));
        Assert.DoesNotContain("harm-2", second.Text, StringComparison.Ordinal);
        TakeSounds stranger = sounds with { Brought = [new BroughtBlock("e", "harm", "b", "harm", "gm")] };
        Assert.Equal("harm", stranger.Brings(now, part));   // another block took the name
        Checked(doc, doc.Undo);   // one step
        Assert.Equal(text, doc.Text);
    });

    // a knob of an instrument that comes along is written on the copy; a block with the same name as another one is not touched
    [Fact]
    public Task The_knobs_of_an_instrument_that_comes_along_go_to_its_copy() => With(Song.Replace("choir", "harm", StringComparison.Ordinal), doc =>
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        TakeOrigin origin = new("C:/songs/05-Twilight.amplet", Twilight.ReplaceLineEndings("\n"), t => Parser.Parse(t, spec));
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) };
        TakeSounds sounds = new(124) { From = "05-Twilight.amplet", Origin = origin };
        KnobLane Turned(string block) => new(block, "gain", [new KnobPoint(0, -9, 0), new KnobPoint(4, -3, 0)]);
        KeptKnobs knobs = new([Turned("harm"), Turned("strings")], null) { Elsewhere = true };
        TakeWritten written = new(null, null, [], []);
        Checked(doc, () => written = doc.KeepTake([part], false, 2, null, sounds, knobs));
        Assert.Null(written.Error);
        AmpleDocument now = Parser.Parse(doc.Text, spec);
        Assert.Equal("harm-2", Assert.Single(written.Brought).Name);
        Assert.Equal("harm-2", Assert.Single(written.Curves).Block);
        Assert.Contains("1:-9", now.Blocks.Single(b => b.Name == "harm-2").Parameters.Single(p => p.Name == "gain").Value, StringComparison.Ordinal);
        Assert.DoesNotContain(now.Blocks.Single(b => b.Name == "harm").Parameters, p => p.Name == "gain");
        Assert.Equal("-7", now.Blocks.Single(b => b.Name == "strings").Parameters.Single(p => p.Name == "gain").Value);
        Assert.Contains("gain of strings is not kept: that block is in the other song.", written.Remarks);
    });

    [Fact]
    public Task A_take_knows_the_song_as_it_was_at_the_first_note() => With(Song, doc =>
    {
        SongDocument? shown = doc;
        TakeSession takes = new() { ShownSong = () => shown };
        string text = doc.Text;
        takes.Hear(Played.On(System.Diagnostics.Stopwatch.GetTimestamp(), 60) with { Sound = On("strings", 48) });
        takes.Pump();
        Checked(doc, () => doc.SetParameter("strings", "gain", "-20"));
        shown = null;   // another song, or none, is shown when it is kept
        Assert.True(takes.KeepPlayed());
        Assert.Equal((text, "bloom"), (takes.Pending!.Origin?.Text, takes.Pending.Origin?.Name));
        Assert.Same(doc, takes.PendingSong);
        takes.StopPumping();
    });

    [Fact]
    public Task A_take_kept_in_an_empty_song_brings_its_sound_and_the_board_shows_it() => With(Empty, doc =>
    {
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = TakenSound.Of(On("strings", 49)) };
        TakeSounds sounds = Sounds(124) with { From = "first.amplet" };
        TakeWritten written = new(null, null, [], []);
        Checked(doc, () => written = doc.KeepTake([part], false, 2, null, sounds));
        Assert.Null(written.Error);
        Assert.Contains("program 49", doc.Text, StringComparison.Ordinal);
        Assert.Equal("gm", doc.SelectedNode?.Type);   // the keys play on with the same sound
        Assert.Contains(written.Clips[0].Clip, doc.ChosenBlocks);
        string text = doc.Text;
        written = doc.KeepTake([part with { Sound = new TakenSound("pluck", "pluck", null) }], false, 2, null, sounds);
        Assert.Equal((null, "pluck is in first: Keep there, or Clip only."), (written.Text, written.Error));
        Assert.Equal(text, doc.Text);
        Checked(doc, doc.Undo);
        Assert.Equal(Empty, doc.Text);
    });

    [Fact]
    public void A_take_that_changes_its_sound_is_split_at_the_change_and_each_part_keeps_its_own()
    {
        Take take = Played.Take(
        [
            Played.Of(0, LiveMidiKind.Bend, 0, 9000),
            Played.On(100, 60) with { Block = "strings", Sound = On("strings", 48) }, Played.On(600, 62) with { Block = "strings", Sound = On("strings", 48) },
            Played.Off(1000, 60), Played.On(1100, 64) with { Sound = Phone }, Played.Off(1300, 62), Played.Off(1500, 64),
        ], 2000);
        Assert.Equal([("strings", 2), ("Telephone Ring", 1)], take.Parts.Select(p => (p.Sound!.Block ?? p.Sound.Name, p.Notes.Count)));
        Assert.Equal(9000, take.Parts[1].Lanes.Single(l => l.Number == TakeLane.Bend).Initial);   // the wheel stood there already
        Assert.True(take.Parts[0].Notes[1].Length > 0.5, "the note of the first part ends when its key goes up, after the change");
        Assert.Equal("Played on strings and Telephone Ring", TakeWords.PlayedOn(TakeEdit.Keep(take, new TakeChoice())));
    }

    [Fact]
    public void Without_the_General_MIDI_pack_a_take_says_the_built_in_sound_that_was_heard()
    {
        LiveSound never = new(null, new LiveSoundFontChoice(GmVoice.DefaultFile, 0, 113, false), "never played in a test");
        Assert.Equal(("built-in piano", string.Empty), (LiveSounds.Written(never, packMissing: true).Name, LiveSounds.Written(never, packMissing: true).File));
        Assert.Equal((GmVoice.DefaultFile, 113), (LiveSounds.Written(never, packMissing: false).File, LiveSounds.Written(never, packMissing: false).Program));
    }

    [Fact]
    public void What_the_take_remembers_counts_and_a_block_that_is_gone_is_said()
    {
        SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument song = Parser.Parse(Song, spec);
        TakeWriter writer = new(t => Parser.Parse(t, spec), spec, () => new ParseOptions());
        TakeSounds sounds = Sounds(124);
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = TakenSound.Of(On("strings", 48)) };
        Assert.Equal("strings", sounds.Of(song, part).Block);
        // the own sound of the moment it was played, not the one of now
        Assert.Equal((null, 124), Own(Sounds(0).Of(song, part with { Sound = TakenSound.Of(Phone) })));
        KeptPart gone = part with { Sound = TakenSound.Of(On("violins", 40)) };
        (_, TakePlan plan) = writer.PlanOf(song, gone, null, null, sounds);
        Assert.Equal(("Violin > mix", null), (plan.Words, plan.Differs));   // the same sound: nothing to warn for
        KeptPart synth = part with { Sound = new TakenSound("pluck", "pluck", null) };
        Assert.Equal("pluck is not in this song any more: Clip only.", writer.StuckOn(song, [synth], null, null, sounds));   // never the own sound in its place
        // a chosen clip that something else plays does not take the notes
        Assert.NotEqual("bloom_n", writer.PlanOf(song, part with { Sound = TakenSound.Of(Phone) }, "bloom_n", null, sounds).Clip);

        // in another song a block of the same name is not the block that sounded
        TakeSounds other = sounds with { From = "05-Twilight.amplet" };
        KeptPart ensemble = part with { Sound = TakenSound.Of(On("strings", 49)) };
        Assert.Equal((null, 49), Own(other.Of(song, ensemble)));
        Assert.Null(writer.StuckOn(song, [ensemble], null, null, other));
        Assert.Equal("Without the settings and the effects of strings: its song was not found.", other.Lost(song, ensemble));
        Assert.Equal("pluck is in 05-Twilight: Keep there, or Clip only.", writer.StuckOn(song, [ensemble, synth], null, null, other));

        static (string?, int) Own((string? Block, TakeFont Font) heard) => (heard.Block, heard.Font.Program);
    }
}
