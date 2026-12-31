using Ample.Audio.Engine;
using static Ample.Testing.PasteSpecialSongs;

namespace Ample.Server.Tests;

/// <summary>The choices of Paste special without the window: what it shows is the paste itself, and without a choice it is what Ctrl+V gives.</summary>
public sealed class PasteSpecialTests
{
    private readonly PasteChoicesMemory memory = new();

    [Fact]
    public void Without_a_choice_the_window_pastes_what_the_key_pastes()
    {
        BlockPasteWork work = Work();
        PasteSpecialModel model = new(work, null, memory);
        Assert.Equal(["notes riff True", "effects space True", "lane -6 dB, pan centre True"], model.Rows().Select(r => $"{r.Id} {r.Detail} {r.On}"));
        PasteView view = model.Now();
        Assert.Equal(work.Plan(work.Usual).Plan.Text, view.Result.Plan.Text);
        Assert.Equal("3 blocks", view.Count);
        Assert.Equal(["mix: new input 2, -6 dB, pan centre"], view.Joined);
        Assert.DoesNotContain(view.Preview, l => l.StartsWith("mixer", StringComparison.Ordinal));
        foreach (string line in view.Preview.Where(l => l.Length > 0)) Assert.Contains(line + "\n", view.Result.Plan.Text, StringComparison.Ordinal);
    }

    // the memory belongs to whoever keeps it: a window without one starts from the usual, whatever another window chose (before, one list served the whole process)
    [Fact]
    public void A_window_without_a_memory_starts_from_the_usual_and_keeps_nothing()
    {
        PasteSpecialModel other = new(Work(), null, new PasteChoicesMemory());
        other.Set("effects", false);
        PasteSpecialModel model = new(Work(), null, null);
        Assert.True(model.Rows().Single(r => r.Id == "effects").On);
        model.Set("notes", false);
        Assert.True(new PasteSpecialModel(Work(), null, null).Rows().Single(r => r.Id == "notes").On);
    }

    [Fact]
    public void A_cleared_box_stays_cleared_for_the_next_window_of_the_same_sort()
    {
        PasteSpecialModel model = new(Work(), null, memory);
        model.Set("effects", false);
        Assert.Equal(["riff", "lead"], model.Now().Result.Plan.Names.Select(n => n.From));
        Assert.False(new PasteSpecialModel(Work(), null, memory).Rows().Single(r => r.Id == "effects").On);
        BlockPasteWork same = new(Song, Context, new(Parse(Song), ["lead"]), BlockPasteSort.SameSong, null);
        Assert.False(new PasteSpecialModel(same, null, memory).Rows().Single(r => r.Id == "notes").On);   // off by its own rule: the copy plays the same clip
        model.At = 9;
        Assert.Contains("midi-clip riff at 9 for 4", model.Now().Result.Plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_that_was_there_says_in_words_what_plays_into_it_now()
    {
        string left = Other.Replace("0 0 0 0", "0 -3 0 0", StringComparison.Ordinal).Replace("  from pad.audio -> audio1\n", string.Empty, StringComparison.Ordinal);
        string direct = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n\nsynth pad {\n}\n\nmaster out {\n  from pad.audio -> audio\n}\n";
        string from = Song.Replace("  gains \"-6 0 0 0\"\n", "  gains \"-6 0 0 0\"\n  pan \"l c c c\"\n  mutes \"on off off off\"\n", StringComparison.Ordinal);
        PasteSpecialModel Model(string song) => new(new(song, Context, new(Parse(from), ["lead"]), BlockPasteSort.OtherSong, null), null, null);
        Assert.Equal(["mix: new input 1, -6 dB, pan left, muted"], Model(left).Now().Joined);
        Assert.Equal(["out: input from out-mix"], Model(direct).Now().Joined);   // the new mixer itself stands in the code
    }

    [Fact]
    public void Only_the_settings_go_onto_the_chosen_block()
    {
        PasteSpecialModel model = new(Work(), "pad", memory) { OnlySettings = true };
        Assert.Equal(["release: 200 ms; was 90 ms", "attack: default; was 5 ms"], model.Rows().Select(r => $"{r.Title}: {r.Detail}"));
        model.Set("attack", false);
        PasteView view = model.Now();
        Assert.Equal("1 of 2 settings", view.Count);
        Assert.Empty(view.Preview);   // the boxes say it already
        Assert.Equal(Other.Replace("release 90 ms", "release 200 ms", StringComparison.Ordinal), view.Result.Plan.Text);
    }
}
