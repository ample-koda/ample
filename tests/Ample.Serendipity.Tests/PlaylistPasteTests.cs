using System.Windows.Input;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>Ctrl+C and Ctrl+V of a clip on a line with several instruments: the clip that comes is one of the copied instrument (issue 3211).</summary>
public sealed class PlaylistPasteTests
{
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip c at 1 for 4 {\n  chords Am F C G\n}\n\nmidi-clip d at 1 for 4 {\n  chords Am F C G\n}\n\n"
        + "synth pad at 1 for 4 {\n  from c.notes -> notes\n}\n\nsynth bass at 1 for 4 {\n  from c.notes -> notes\n}\n\nsynth lead at 1 for 4 {\n  from d.notes -> notes\n}\n\n"
        + "mixer music {\n  from pad.audio -> audio1\n  from bass.audio -> audio2\n}\n\nmixer mix {\n  from music.audio -> audio1\n  from lead.audio -> audio2\n}\n\n"
        + "master out {\n  from mix.audio -> audio\n}\n";

    [Theory]
    [InlineData("pad", "pad", "pad")]
    [InlineData("bass", "bass", "bass")]
    [InlineData("bass", "lead", "lead")]   // a line without the copied instrument: its own one, as before
    [InlineData("lead", "bass", "pad")]
    public void A_pasted_clip_is_of_the_copied_instrument_when_that_is_on_the_line(string copied, string on, string pasted) => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument doc = Parser.Parse(Song, spec);
        Assert.Contains(PlaylistModel.Derive(doc, spec).Lines, l => l.Clips.Any(c => c.Block == "pad") && l.Clips.Any(c => c.Block == "bass"));
        PlaylistView view = new() { Width = 900, Height = 400 };
        view.Show(doc, spec, []);
        view.Derive();
        List<string> made = [];
        view.ClipAddRequested += (block, at, length) => made.Add($"{block} at {at} for {length}");
        view.ClipRepeatRequested += (block, _, at, length) => made.Add($"{block} at {at} for {length}");
        view.ClipPasteRequested += (block, at, _, _, _) => made.Add($"{block} at {at} for 4");
        view.SelectBlock(copied);
        Assert.True(view.LineKeys(Key.C, ModifierKeys.Control));
        view.SelectBlock(on);
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.Equal([$"{pasted} at 5 for 4"], made);
    });

    [Fact]
    public void A_paste_hands_over_the_song_as_it_was_at_the_copy() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new() { Width = 900, Height = 400 };
        string now = Song;
        view.SongText = () => now;
        view.Show(Parser.Parse(Song, spec), spec, []);
        view.Derive();
        List<(string Block, string Copied, int Part)> pasted = [];
        view.ClipPasteRequested += (block, _, copied, part, _) => pasted.Add((block, copied, part));
        view.SelectBlock("pad");
        Assert.True(view.LineKeys(Key.C, ModifierKeys.Control));
        now = Song.Replace("synth pad at 1 for 4", "synth pad at 9 for 4", StringComparison.Ordinal);   // the list changes after the copy
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.Equal([("pad", Song, 0)], pasted);
    });

    [Fact]
    public void A_cut_keeps_the_song_from_before_the_clip_goes() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        string two = Song.Replace("synth pad at 1 for 4", "synth pad at 1 for 4, 5 for 4", StringComparison.Ordinal);
        PlaylistView view = new() { Width = 900, Height = 400 };
        string now = two;
        view.SongText = () => now;
        void Set(string text)
        {
            now = text;
            view.Show(Parser.Parse(text, spec), spec, []);   // as the Studio does after an edit
            view.Derive();
        }

        Set(two);
        SongEditContext context = new(spec, t => Parser.Parse(t, spec), () => new ParseOptions());
        List<string> done = [];
        view.PartRemoveRequested += (block, part) =>
        {
            done.Add($"removed {block} {part}");
            Set(two.Replace("synth pad at 1 for 4, 5 for 4", "synth pad at 5 for 4", StringComparison.Ordinal));
        };
        view.ClipPasteRequested += (block, at, copied, part, cut) =>
        {
            done.Add($"pasted {block} {part}, cut {cut}, from the song before {copied == two}, from the song now {copied == now}");
            SongEditResult made = ClipEdits.Paste(now, context, block, at, copied, part, false, cut);
            Assert.True(made.Ok, made.Error);
            Set(made.Text!);
        };
        view.SelectBlock("pad");
        Assert.True(view.LineKeys(Key.X, ModifierKeys.Control));
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));   // once more: the clip that was pasted, in the song as it is with it
        Assert.Equal(3, done.Count);
        Assert.Equal(["removed pad 0", "pasted pad 0, cut True, from the song before True, from the song now False"], done.Take(2));
        Assert.EndsWith("cut True, from the song before False, from the song now True", done[2], StringComparison.Ordinal);
    });

    [Theory]
    [InlineData(false, 2)]
    [InlineData(true, 0)]   // edited since the Copy: a number is no longer sure to be that clip
    public void A_clip_inside_a_bar_is_pasted_only_into_the_song_it_was_copied_from(bool edited, int pastes) => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new() { Width = 900, Height = 400 };
        string now = Song;
        view.SongText = () => now;
        view.Show(Parser.Parse(Song, spec), spec, []);
        view.Derive();
        int made = 0;
        view.ClipRepeatRequested += (_, _, _, _) => { made++; now += "// pasted"; };
        view.ClipsLayoutRequested += (_, _, _) => { made++; now += "// pasted"; };
        view.SelectBlock("pad");
        long edits = 0;
        view.TextRevision = () => edits++;   // every edit is made: without it the view leaves the clip where it was
        view.ChangeClip("pad", 0, 1.5, 4, 0);   // now it begins inside a bar
        Assert.True(view.LineKeys(Key.C, ModifierKeys.Control));
        made = 0;
        if (edited) now = Song + "// another edit";
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));   // its own paste does not end the copy
        Assert.Equal(pastes, made);
    });

    [Fact]
    public void A_refused_paste_in_front_leaves_the_copy_on_its_own_clip() => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        PlaylistView view = new() { Width = 900, Height = 400 };
        string now = Song;
        view.SongText = () => now;
        view.Show(Parser.Parse(Song, spec), spec, []);
        view.Derive();
        view.SelectBlock("pad");
        long edits = 0;
        view.TextRevision = () => edits++;   // every edit is made: without it the view leaves the clip where it was
        view.ChangeClip("pad", 0, 9.5, 4, 0);   // it begins inside a bar
        Assert.True(view.LineKeys(Key.C, ModifierKeys.Control));
        List<int> parts = [];
        bool refuse = true;
        view.ClipRepeatRequested += (_, part, _, _) => Made(part);
        view.ClipsLayoutRequested += (_, wishes, _) => Made(wishes[^1].Clip);
        void Made(int part) { parts.Add(part); if (!refuse) now += "// pasted"; }
        view.SetPlayBar(2);   // in front of the copied clip
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        refuse = false;
        view.SetPlayBar(40);
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.Equal(2, parts.Count);
        Assert.Equal(parts[0], parts[1]);
    });

    [Theory]
    [InlineData(9)]
    [InlineData(13)]
    public void After_undo_of_a_paste_the_next_one_is_of_the_clip_that_was_cut(int second) => WpfThread.Run(() =>
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        SongEditContext context = new(spec, t => Parser.Parse(t, spec), () => new ParseOptions());
        string now = Song.Replace("synth lead at 1 for 4", "synth lead at 1 for 4, 5 for 4", StringComparison.Ordinal);
        PlaylistView view = new() { Width = 900, Height = 400 };
        view.SongText = () => now;
        void Set(string text)
        {
            now = text;
            view.Show(Parser.Parse(text, spec), spec, []);
            view.Derive();
        }

        Set(now);
        view.PartRemoveRequested += (_, _) => Set(now.Replace("synth lead at 1 for 4, 5 for 4", "synth lead at 5 for 4", StringComparison.Ordinal));
        view.ClipPasteRequested += (block, at, copied, part, cut) =>
        {
            SongEditResult made = ClipEdits.Paste(now, context, block, at, copied, part, false, cut);
            Assert.True(made.Ok, made.Error);
            Set(made.Text!);
        };
        void Paste(int bar)
        {
            view.SetPlayBar(bar);
            Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        }

        view.SelectBlock("lead");
        Assert.True(view.LineKeys(Key.X, ModifierKeys.Control));
        string cutSong = now;
        Paste(second);
        string wanted = now;
        Set(cutSong);   // Undo
        Paste(9);
        Assert.NotEqual(cutSong, now);
        Set(cutSong);   // Undo
        Paste(second);
        Assert.Equal(wanted, now);
    });
}
