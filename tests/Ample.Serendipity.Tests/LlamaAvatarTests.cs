using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The llama avatar (plan S2): its size in the view block of the song, what it sings when, and the shape of its mouth.</summary>
public sealed class LlamaAvatarTests
{
    private const string Song =
        "composition \"demo\" { ample 1  tempo 120  master-seed 1 }\n"
        + "midi-clip line at 3 for 2 {\n  bars 2\n  notes 1:0:4:57:100 2:0:2:64:127\n}\n"
        + "delay-llama llama {\n  from line.notes -> notes\n  vowel o\n  mouth 80\n}\n";

    [Fact]
    public void The_size_goes_into_the_view_block_and_one_takes_it_out_again()
    {
        string sized = ViewEdits.Size(Song, ViewSizes.LlamaKey("llama"), 0.75).Text!;
        Assert.Contains("view {\n  size \"llama:llama\" 0.75\n}", sized, StringComparison.Ordinal);
        Assert.Equal(0.75, ViewSizes.Read(sized, "llama:llama"));
        string bigger = ViewEdits.Size(sized, "llama:llama", 1.2).Text!;
        Assert.Contains("  size \"llama:llama\" 1.2\n", bigger, StringComparison.Ordinal);
        Assert.DoesNotContain("0.75", bigger, StringComparison.Ordinal);
        string back = ViewEdits.Size(bigger, "llama:llama", 1).Text!;
        Assert.DoesNotContain("view", back, StringComparison.Ordinal);
        Assert.Equal(Song.TrimEnd(), back.TrimEnd());
    }

    [Fact]
    public void Other_lines_of_the_view_block_stay_and_the_size_is_held_in_steps_of_005()
    {
        string text = Song + "\nview {\n  pin llama\n  size line 1.5\n}\n";
        string sized = ViewEdits.Size(text, "llama:llama", 0.6).Text!;
        Assert.Contains("  pin llama\n", sized, StringComparison.Ordinal);
        Assert.Contains("  size line 1.5\n", sized, StringComparison.Ordinal);
        Assert.Equal(1.5, ViewSizes.Read(sized, "line"));
        Assert.Equal(0.5, ViewSizes.SnapLlama(0.1));
        Assert.Equal(1.25, ViewSizes.SnapLlama(3));
        Assert.Equal(0.75, ViewSizes.SnapLlama(0.76));
        Assert.Equal(1, ViewSizes.SnapLlama(double.NaN));
    }

    [Fact]
    public void The_llama_sings_the_notes_of_its_clip_where_the_clip_starts_with_the_vowel_and_mouth_of_its_block()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec(), new ParseOptions { RequireProjectLine = false });
        IReadOnlyList<SungNote> notes = LlamaSinger.Notes(doc, "llama");
        Assert.Equal([new SungNote(8, 12, 57, 100), new SungNote(12, 14, 64, 127)], notes);   // the clip starts at bar 3: beat 8
        Assert.Null(LlamaSinger.At(notes, 7.9));
        Assert.Equal(64, LlamaSinger.At(notes, 13)?.Pitch);
        Assert.Null(LlamaSinger.At(notes, 14.5));
        LlamaState state = LlamaSinger.StateAt(notes, 13, "o", "80");
        Assert.True(state.Singing);
        Assert.Equal((0.75, 0.8, 1.0), (state.Vowel, state.Mouth, state.Level));
        Assert.False(LlamaSinger.StateAt(notes, 20, "o", "80").Singing);
        Assert.Empty(LlamaSinger.Notes(doc, "line"));   // a block that is not fed by a clip sings nothing
    }

    [Theory]
    [InlineData("", 64)]                              // the notes go on in the second clip
    [InlineData("  placements restart\n", 57)]
    public void The_llama_sings_the_second_clip_as_it_is_heard(string word, int second)
    {
        string song = "composition \"t\" { ample 4 tempo 120 master-seed 1 }\n\nmidi-clip line at 1 for 1, 5 for 1 {\n" + word
            + "  notes \"1:0:1:57:100 5:0:1:64:100\"\n}\n\ndelay-llama llama {\n  from line.notes -> notes\n}\n";
        AmpleDocument doc = Parser.Parse(song, Spec(), new ParseOptions { RequireProjectLine = false });
        Assert.Equal([new SungNote(0, 1, 57, 100), new SungNote(16, 17, second, 100)], LlamaSinger.Notes(doc, "llama"));
    }

    [Fact]
    public void The_llama_does_not_sing_the_bars_that_its_clip_hides()
    {
        const string Hides = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip line at 3 for 2 {\n  offset -1bars\n  notes 1:0:1:50:96 2:0:1:57:100 3:2:1:64:90\n}\n\n"
            + "delay-llama llama {\n  from line.notes -> notes\n}\n";
        Assert.Equal([new SungNote(8, 9, 57, 100), new SungNote(14, 15, 64, 90)], LlamaSinger.Notes(Parser.Parse(Hides, Spec()), "llama"));
    }

    [Fact]
    public void The_mouth_follows_the_vowel_and_the_neck_the_pitch()
    {
        Assert.Equal(17, LlamaArt.MouthWidthAt(0));
        Assert.Equal(5, LlamaArt.MouthHeightAt(0.5));   // i: a narrow mouth
        Assert.Equal(12.5, LlamaArt.MouthHeightAt(0.125), 6);   // between a and e
        Assert.Equal(0.15, LlamaArt.Stretch(new LlamaState(null)));
        Assert.Equal(1, LlamaArt.Stretch(new LlamaState(96, Level: 0.9)));
        Assert.Equal("trans", LlamaArt.Known("nothing"));
    }

    private static SpecData Spec()
    {
        return SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    }
}
