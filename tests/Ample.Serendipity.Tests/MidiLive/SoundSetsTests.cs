using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Sound sets: which songs can be a set, how they are read and listed, what the state does, and what is kept with a take. Nothing opens a window.</summary>
public sealed class SoundSetsTests : IDisposable
{
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string root = Directory.CreateTempSubdirectory("ample-sets-").FullName;

    public SoundSetsTests()
    {
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        File.WriteAllText(Path.Combine(root, ".ample", "project.json"), "{}");
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions());

    private string Song(string name, string text = "ample 3\n\ngm harm {\n  program 5\n}\n")
    {
        string path = Path.Combine(root, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    [Theory]
    [InlineData("C:/p/a.amplet", true)]
    [InlineData("C:/p/A.AMPLET", true)]
    [InlineData("a.amplet", false)]
    [InlineData("C:/p/a.txt", false)]
    [InlineData("C:/p/a.amplet.exe", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Only_amplet_files_are_songs(string? path, bool expected) => Assert.Equal(expected, SoundSets.IsSongPath(path));

    [Fact]
    public void The_walk_finds_songs_and_skips_dot_folders_and_other_files()
    {
        Song("a.amplet");
        Song("sub/b.amplet");
        Song(".hidden/c.amplet");
        Song("d.txt");
        string[] found = [.. SoundSets.SongsOf(root).Select(p => Path.GetFileName(p))];
        Assert.Equal(["a.amplet", "b.amplet"], found.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_walk_stops_at_its_depth()
    {
        Song("l1/l2/l3/l4/l5/deep.amplet");   // 5 folders down: past MostDepth (4)
        Song("l1/l2/l3/l4/ok.amplet");
        Assert.Equal(["ok.amplet"], SoundSets.SongsOf(root).Select(p => Path.GetFileName(p)));
    }

    [Fact]
    public void A_song_that_cannot_be_a_set_says_why_and_never_throws()
    {
        string song = Song("a.amplet");
        Assert.Equal("Not a song", SoundSets.Load(Song("a.txt"), root, Parse).Problem);
        Assert.Equal("Not found", SoundSets.Load(Path.Combine(root, "gone.amplet"), root, Parse).Problem);
        string loose = Path.Combine(Path.GetTempPath(), "ample-loose-" + Guid.NewGuid().ToString("N") + ".amplet");
        File.WriteAllText(loose, "x");
        try
        {
            Assert.Equal("Not in a project", SoundSets.Load(loose, root, Parse).Problem);
        }
        finally
        {
            File.Delete(loose);
        }

        SetLoad ok = SoundSets.Load(song, root, Parse);
        Assert.Null(ok.Problem);
        Assert.Equal(["harm"], ok.Set!.Instruments.Select(i => i.Name));
        Assert.False(ok.Set.OtherProject);
    }

    [Fact]
    public void A_song_over_the_size_limit_is_a_grey_row_not_a_crash()
    {
        string song = Song("big.amplet", new string('x', 5 * 1024 * 1024));
        SetLoad load = SoundSets.Load(song, root, Parse);
        Assert.Null(load.Set);
        Assert.Equal("Cannot be read", load.Problem);
    }

    [Fact]
    public void A_parser_that_throws_gives_a_grey_row()
    {
        string song = Song("a.amplet");
        Assert.Equal("Cannot be opened", SoundSets.Load(song, root, _ => throw new InvalidOperationException("x")).Problem);
    }

    [Fact]
    public void A_song_of_another_project_is_marked_and_a_plugin_there_cannot_be_played()
    {
        string other = Directory.CreateTempSubdirectory("ample-sets-other-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(other, ".ample"));
            File.WriteAllText(Path.Combine(other, ".ample", "project.json"), "{}");
            string song = Path.Combine(other, "x.amplet");
            File.WriteAllText(song, "ample 3\n\ngm harm {\n  program 5\n}\n");
            SetLoad load = SoundSets.Load(song, root, Parse);
            Assert.True(load.Set!.OtherProject);
            Assert.NotNull(load.Set.AsOrigin().Root);
        }
        finally
        {
            Directory.Delete(other, recursive: true);
        }
    }

    [Fact]
    public void The_rows_are_in_groups_without_the_own_song_and_a_missing_file_is_marked()
    {
        IReadOnlyList<SetEntry> rows = SoundSets.Rows(
            [("C:/p/a.amplet", "harm")],
            ["C:/p/gone.amplet", "C:/p/a.amplet"],
            ["C:/p/own.amplet", "C:/p/o.amplet"],
            ["C:/p/own.amplet", "C:/p/p.amplet"],
            "C:/p/own.amplet",
            p => p != "C:/p/gone.amplet");
        Assert.Equal(
            [
                ("Last used", "C:/p/a.amplet", false),
                ("Favourites", "C:/p/gone.amplet", true),
                ("Favourites", "C:/p/a.amplet", false),
                ("Open", "C:/p/o.amplet", false),
                ("This project", "C:/p/p.amplet", false),
            ],
            rows.Select(r => (r.Group, r.Path, r.Missing)));
    }

    [Fact]
    public void A_search_matches_the_song_the_instrument_name_and_its_type_with_every_word()
    {
        IReadOnlyList<SetEntry> rows = SoundSets.Rows([], [], [], ["C:/p/Sample.amplet", "C:/p/Other.amplet"], null, _ => true);
        IReadOnlyList<SetInstrument>? Known(string p) => p.EndsWith("Sample.amplet", StringComparison.Ordinal) ? [new SetInstrument("harm", "synth")] : null;
        Assert.Equal(["C:/p/Sample.amplet"], SoundSets.Search(rows, "samp", Known).Select(r => r.Path));
        Assert.Equal(["C:/p/Sample.amplet"], SoundSets.Search(rows, "harm", Known).Select(r => r.Path));
        Assert.Equal(["C:/p/Sample.amplet"], SoundSets.Search(rows, "SYNTH samp", Known).Select(r => r.Path));
        Assert.Empty(SoundSets.Search(rows, "harm other", Known));
        Assert.Equal(2, SoundSets.Search(rows, "  ", Known).Count);
    }

    [Fact]
    public void The_index_reads_a_song_once_until_it_changes()
    {
        string song = Song("a.amplet");
        SetIndex index = new();
        Assert.Equal(1, index.Fill([song], root, Parse, CancellationToken.None));
        Assert.Equal(["harm"], index.Get(song)!.Select(i => i.Name));
        Assert.Equal(0, index.Fill([song], root, Parse, CancellationToken.None));
        File.WriteAllText(song, "ample 3\n\ngm lead {\n  program 6\n}\n\ngm pad {\n  program 7\n}\n");
        Assert.Equal(1, index.Fill([song], root, Parse, CancellationToken.None));
        Assert.Equal(["lead", "pad"], index.Get(song)!.Select(i => i.Name));
    }

    [Fact]
    public void The_index_stops_when_it_is_cancelled()
    {
        string song = Song("a.amplet");
        using CancellationTokenSource stop = new();
        stop.Cancel();
        Assert.Equal(0, new SetIndex().Fill([song], root, Parse, stop.Token));
    }

    private SoundSet SetOf(string name, string text)
    {
        SetLoad load = SoundSets.Load(Song(name, text), root, Parse);
        return load.Set!;
    }

    private const string Two = "ample 3\n\ngm harm {\n  program 5\n}\n\ngm lead {\n  program 6\n}\n";

    [Fact]
    public void Another_block_or_another_song_ends_the_set_and_the_same_does_not()
    {
        SoundSetState state = new(new SoundSetSettings());
        Assert.True(state.Choose(SetOf("s.amplet", Two), "harm", "C:/p/own.amplet", "bass"));
        Assert.False(state.Seen("C:/p/own.amplet", "bass"));
        Assert.False(state.Seen("C:/P/OWN.amplet", "bass"));   // the same song in another spelling
        Assert.True(state.IsOn);
        Assert.True(state.Seen("C:/p/own.amplet", "lead"));
        Assert.False(state.IsOn);
        state.Choose(SetOf("s.amplet", Two), "harm", "C:/p/own.amplet", "bass");
        Assert.True(state.Seen("C:/p/other.amplet", "bass"));
        Assert.False(state.IsOn);
    }

    [Fact]
    public void The_buttons_go_through_the_instruments_and_round_and_the_label_names_both()
    {
        SoundSetState state = new(new SoundSetSettings());
        state.Choose(SetOf("s.amplet", Two), "harm", null, null);
        Assert.Equal("harm - s", state.Label);
        Assert.Equal("lead", state.Step(1));
        Assert.Equal("harm", state.Step(1));
        Assert.Equal("lead", state.Step(-1));
        Assert.Equal("lead - s", state.Label);
        Assert.Null(new SoundSetState(new SoundSetSettings()).Step(1));
    }

    // the counter on the display and the buttons read one list: every step is the next number, and past the last one comes the first
    [Theory]
    [InlineData("Set", 2)]
    [InlineData("GM", 128)]
    public void The_counter_of_the_display_goes_along_with_the_buttons(string list, int count)
    {
        int program = 126;
        SoundSetState state = new(new SoundSetSettings());
        if (list == "Set") state.Choose(SetOf("s.amplet", Two), "harm", null, null);
        LaunchkeyStudio studio = new(() => null, () => null, _ => { }, () => 0)
        {
            Sets = () => state,
            OwnSound = () => list == "GM" ? GmPrograms.NameOf(program) : null,
            OwnProgram = () => program,
            UseOwnProgram = p => program = p,
        };
        int before = studio.Chosen!.Place;
        for (int i = 0; i < 5; i++)
        {
            string? said = studio.ChooseBlock(1);
            LaunchkeyChosen now = studio.Chosen!;
            Assert.Equal((list, count, (before % count) + 1), (now.List, now.Count, now.Place));
            Assert.StartsWith(now.Name, said, StringComparison.Ordinal);
            before = now.Place;
        }

        studio.ChooseBlock(-1);
        Assert.Equal(((before + count - 2) % count) + 1, studio.Chosen!.Place);
    }

    [Fact]
    public void A_block_the_keys_cannot_play_is_not_chosen()
    {
        SoundSetState state = new(new SoundSetSettings());
        Assert.False(state.Choose(SetOf("s.amplet", Two), "nothing", null, null));
        Assert.False(state.IsOn);
    }

    [Fact]
    public void The_last_used_keeps_eight_and_the_newest_comes_first_and_a_step_saves_through_one_function()
    {
        int saves = 0;
        SoundSetSettings settings = new();
        SoundSetState state = new(settings, () => saves++);
        SoundSet set = SetOf("s.amplet", Two);
        state.Choose(set, "harm", null, null);
        state.Step(1);
        Assert.Equal(2, saves);
        Assert.Equal(["lead", "harm"], settings.LastUsed.Select(c => c.Block));
        for (int i = 0; i < 10; i++) settings.LastUsed.Add(new SetChoice { Path = Path.Combine(root, $"{i}.amplet"), Block = "x" });
        state.Step(1);
        Assert.Equal(SoundSets.MostLast, settings.LastUsed.Count);
        Assert.Equal("harm", settings.LastUsed[0].Block);
    }

    [Fact]
    public void A_favourite_is_kept_once_and_up_to_fifty_and_only_for_songs()
    {
        SoundSetState state = new(new SoundSetSettings());
        Assert.False(state.SetFavourite("C:/p/a.txt", true));
        Assert.True(state.SetFavourite("C:/p/a.amplet", true));
        Assert.True(state.SetFavourite("C:/P/A.amplet", true));
        Assert.Single(state.Favourites);
        Assert.True(state.SetFavourite("C:/p/a.amplet", false));
        Assert.Empty(state.Favourites);
        for (int i = 0; i < SoundSets.MostFavourites; i++) Assert.True(state.SetFavourite($"C:/p/{i}.amplet", true));
        Assert.False(state.SetFavourite("C:/p/more.amplet", true));
    }

    [Fact]
    public void Settings_from_disk_are_held_to_their_limits()
    {
        SoundSetSettings settings = new()
        {
            Favourites = ["C:/p/a.amplet", "C:/p/A.amplet", "C:/p/x.exe", .. Enumerable.Range(0, 80).Select(i => $"C:/q/{i}.amplet")],
            LastUsed =
            [
                new SetChoice { Path = "C:/p/a.amplet", Block = "harm" },
                new SetChoice { Path = "C:/p/a.exe", Block = "harm" },
                new SetChoice { Path = "C:/p/b.amplet", Block = string.Empty },
            ],
        };
        settings.Normalize();
        Assert.Equal(SoundSets.MostFavourites, settings.Favourites.Count);
        Assert.DoesNotContain("C:/p/x.exe", settings.Favourites);
        Assert.Single(settings.LastUsed);
    }

    [Fact]
    public void A_sound_of_a_set_is_another_sound_than_a_block_of_the_song_with_the_same_name()
    {
        TakenSound own = new("harm", "harm", null);
        TakenSound fromA = own with { SetPath = "C:/p/a.amplet" }, fromB = own with { SetPath = "C:/p/b.amplet" };
        Assert.Equal(3, new[] { own.Key, fromA.Key, fromB.Key }.Distinct().Count());
    }

    [Fact]
    public void The_song_of_a_set_is_kept_with_the_take_and_an_old_file_reads_as_before()
    {
        TakePart part = new(LiveTarget.Melody, "harm", [new TakeNote(0, 0.5, 60, 90, 1, [])], []) { Sound = new TakenSound("harm", "harm", null) { SetPath = Path.Combine(root, "s.amplet") } };
        KeptTake kept = new(new Take([part], 0, 8, 4, 4, 8, 2, true), [], "a.amplet", "a.amplet");
        Assert.Null(TakeStore.Save(root, [kept]));
        Assert.Equal(Path.Combine(root, "s.amplet"), TakeStore.Load(root).Single().Take.Parts[0].Sound!.SetPath);
        string file = Path.Combine(root, ".ample", "played-takes.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("\"set\"", "\"old\"", StringComparison.Ordinal));
        Assert.Null(TakeStore.Load(root).Single().Take.Parts[0].Sound!.SetPath);
    }

    [Fact]
    public void A_set_that_cannot_be_read_never_gives_another_instrument_of_the_song()
    {
        AmpleDocument song = Parse("ample 3\n\ngm harm {\n  program 5\n}\n");
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) { SetPath = Path.Combine(root, "gone.amplet") } };
        TakeSounds sounds = new(0) { SetOrigin = _ => null };
        Assert.Null(sounds.Brings(song, part));
        Assert.Contains("Clip only", sounds.Missing(song, part), StringComparison.Ordinal);
    }

    [Fact]
    public void An_instrument_of_another_project_is_not_brought_until_its_files_can_be()
    {
        AmpleDocument song = Parse("ample 3\n\ngm lead {\n  program 6\n}\n");
        TakeOrigin origin = new("C:/o/s.amplet", "ample 3\n\ngm harm {\n  program 5\n}\n", Parse) { Root = "C:/o" };
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) { SetPath = "C:/o/s.amplet" } };
        TakeSounds sounds = new(0) { SetOrigin = _ => origin };
        Assert.Null(sounds.Brings(song, part));
        Assert.Contains("another project", sounds.Missing(song, part), StringComparison.Ordinal);
    }

    [Fact]
    public void The_same_name_from_two_sets_is_two_blocks_in_one_take()
    {
        const string text = "ample 3\n\ngm lead {\n  program 6\n}\n";
        string a = "ample 3\n\ngm harm {\n  program 5\n}\n", b = "ample 3\n\ngm harm {\n  program 40\n}\n";
        KeptPart PartOf(string set) => new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) { SetPath = set } };
        TakeOrigin oa = new("C:/p/a.amplet", a, Parse), ob = new("C:/p/b.amplet", b, Parse);
        TakeSounds sounds = new(0) { SetOrigin = p => p == "C:/p/a.amplet" ? oa : ob };
        TakeWritten written = new TakeWriter(Parse, Spec, () => new ParseOptions()).Write(text, [PartOf("C:/p/a.amplet"), PartOf("C:/p/b.amplet")], null, false, 2, null, sounds);
        Assert.Null(written.Error);
        Assert.Equal(2, written.Brought.Count);
        Assert.Equal(2, written.Brought.Select(x => x.Name).Distinct().Count());
        Assert.Equal(["C:/p/a.amplet", "C:/p/b.amplet"], written.Origins.Values.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Keep_brings_an_instrument_of_a_set_of_the_same_project()
    {
        SoundSet set = SetOf("s.amplet", Two);
        Assert.False(set.OtherProject);
        AmpleDocument song = Parse("ample 3\n\ngm pad {\n  program 6\n}\n");
        KeptPart part = new(LiveTarget.Melody, null, [new KeptNote(0, 1, 60, 100)], [], 0, 4, false) { Sound = new TakenSound("harm", "harm", null) { Set = set, SetPath = set.Path } };
        TakeSounds sounds = new(0);
        Assert.Equal("harm", sounds.Brings(song, part));
        Assert.Null(sounds.Missing(song, part));
        Assert.Equal("harm of s", part.PlayedOn);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_level_an_own_sound_was_played_at_is_kept_with_the_take(bool even)
    {
        Ample.Audio.Live.LiveSoundFontChoice font = new("font.sf2", 0, 5, false, Even: even);
        TakePart part = new(LiveTarget.Melody, null, [new TakeNote(0, 0.5, 60, 90, 1, [])], []) { Sound = new TakenSound(null, "Electric Piano 2", font) };
        Assert.Null(TakeStore.Save(root, [new KeptTake(new Take([part], 0, 8, 4, 4, 8, 2, true), [], "a.amplet", "a.amplet")]));
        Assert.Equal(font, TakeStore.Load(root).Single().Take.Parts[0].Sound!.Font);
    }

    [Fact]
    public void A_set_with_a_path_that_cannot_be_one_never_becomes_a_block_of_the_song()
    {
        TakePart part = new(LiveTarget.Melody, "harm", [new TakeNote(0, 0.5, 60, 90, 1, [])], []) { Sound = new TakenSound("harm", "harm", null) { SetPath = "C:/p #1/s.amplet" } };
        Assert.Null(TakeStore.Save(root, [new KeptTake(new Take([part], 0, 8, 4, 4, 8, 2, true), [], "a.amplet", "a.amplet")]));
        Assert.Equal("C:/p #1/s.amplet", TakeStore.Load(root).Single().Take.Parts[0].Sound!.SetPath);   // a folder may have a # in its name
        string file = Path.Combine(root, ".ample", "played-takes.json");
        File.WriteAllText(file, File.ReadAllText(file).Replace("s.amplet", "s.exe", StringComparison.Ordinal));
        Assert.Equal(TakeStore.UnknownSet, TakeStore.Load(root).Single().Take.Parts[0].Sound!.SetPath);
    }
}
