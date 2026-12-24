using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The choices of Paste special without the window: what it shows is the paste itself, and without a choice it is what Ctrl+V gives.</summary>
[Collection("Paste special (remembered choices)")]
public sealed class PasteSpecialTests
{
    private const string Song = "composition \"a\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "synth lead {\n  release 200 ms\n  from riff.notes -> notes\n}\n\nreverb space {\n  mix 25 %\n  from lead.audio -> audio\n}\n\n"
        + "mixer mix {\n  gains \"-6 0 0 0\"\n  from space.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private const string Other = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n\nsynth pad {\n  release 90 ms\n  attack 5 ms\n}\n\n"
        + "mixer mix {\n  gains \"0 0 0 0\"\n  from pad.audio -> audio1\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private static readonly SongEditContext Context = new(Spec, Parse);

    public PasteSpecialTests() => PasteSpecialModel.Forget();

    private static AmpleDocument Parse(string text) => Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });

    internal static BlockPasteWork Work() => new(Other, Context, new(Parse(Song), ["lead"]), BlockPasteSort.OtherSong, null);

    [Fact]
    public void Without_a_choice_the_window_pastes_what_the_key_pastes()
    {
        BlockPasteWork work = Work();
        PasteSpecialModel model = new(work);
        Assert.Equal(["notes riff True", "effects space True", "lane -6 dB, pan centre True"], model.Rows().Select(r => $"{r.Id} {r.Detail} {r.On}"));
        PasteView view = model.Now();
        Assert.Equal(work.Plan(work.Usual).Plan.Text, view.Result.Plan.Text);
        Assert.Equal("3 blocks", view.Count);
        Assert.Equal(["mix: new input 2, -6 dB, pan centre"], view.Joined);
        Assert.DoesNotContain(view.Preview, l => l.StartsWith("mixer", StringComparison.Ordinal));
        foreach (string line in view.Preview.Where(l => l.Length > 0)) Assert.Contains(line + "\n", view.Result.Plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_cleared_box_stays_cleared_for_the_next_window_of_the_same_sort()
    {
        PasteSpecialModel model = new(Work());
        model.Set("effects", false);
        Assert.Equal(["riff", "lead"], model.Now().Result.Plan.Names.Select(n => n.From));
        Assert.False(new PasteSpecialModel(Work()).Rows().Single(r => r.Id == "effects").On);
        BlockPasteWork same = new(Song, Context, new(Parse(Song), ["lead"]), BlockPasteSort.SameSong, null);
        Assert.False(new PasteSpecialModel(same).Rows().Single(r => r.Id == "notes").On);   // off by its own rule: the copy plays the same clip
        model.At = 9;
        Assert.Contains("midi-clip riff at 9 for 4", model.Now().Result.Plan.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_block_that_was_there_says_in_words_what_plays_into_it_now()
    {
        string left = Other.Replace("0 0 0 0", "0 -3 0 0", StringComparison.Ordinal).Replace("  from pad.audio -> audio1\n", string.Empty, StringComparison.Ordinal);
        string direct = "composition \"b\" { ample 4  tempo 120  master-seed 1 }\n\nsynth pad {\n}\n\nmaster out {\n  from pad.audio -> audio\n}\n";
        string from = Song.Replace("  gains \"-6 0 0 0\"\n", "  gains \"-6 0 0 0\"\n  pan \"l c c c\"\n  mutes \"on off off off\"\n", StringComparison.Ordinal);
        PasteSpecialModel Model(string song) => new(new(song, Context, new(Parse(from), ["lead"]), BlockPasteSort.OtherSong, null));
        Assert.Equal(["mix: new input 1, -6 dB, pan left, muted"], Model(left).Now().Joined);
        Assert.Equal(["out: input from out-mix"], Model(direct).Now().Joined);   // the new mixer itself stands in the code
    }

    [Fact]
    public void Only_the_settings_go_onto_the_chosen_block()
    {
        PasteSpecialModel model = new(Work(), "pad") { OnlySettings = true };
        Assert.Equal(["release: 200 ms; was 90 ms", "attack: default; was 5 ms"], model.Rows().Select(r => $"{r.Title}: {r.Detail}"));
        model.Set("attack", false);
        PasteView view = model.Now();
        Assert.Equal("1 of 2 settings", view.Count);
        Assert.Empty(view.Preview);   // the boxes say it already
        Assert.Equal(Other.Replace("release 90 ms", "release 200 ms", StringComparison.Ordinal), view.Result.Plan.Text);
    }
}

/// <summary>The remembered choices belong to the process.</summary>
[CollectionDefinition("Paste special (remembered choices)")]
public sealed class PasteSpecialMemory
{
}
