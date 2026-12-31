namespace Ample.Language.Tests;

/// <summary><see cref="AudioCopies"/>: a sound plays from a file in the place of its block, and back.</summary>
public sealed class AudioCopiesTests
{
    private const string Song = "composition \"x\" { ample 4  tempo 120  master-seed 1 }\n\n"
        + "midi-clip n at 1 for 8 {\n  notes 1:0:1:60:90\n}\n\nsynth lead at 3 for 2, 7 for 2 {\n  tint red\n  from n.notes -> notes\n}\n\n"
        + "reverb space {\n  from lead.audio -> audio\n}\n\nmixer mix {\n  from lead.audio -> audio1\n  from space.audio -> audio2\n}\n\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static SongEditContext Context => new(Corpus.Spec, t => Parser.Parse(t, Corpus.Spec), () => new ParseOptions());

    private static string Cables(string text) => string.Join(
        ", ", Parser.Parse(text, Corpus.Spec).Blocks.SelectMany(b => b.Froms.Select(f => $"{f.Block}.{f.RawOutput}>{b.Name}.{f.RawInput}")).Order(StringComparer.Ordinal));

    [Fact]
    public void Everything_that_heard_the_block_hears_the_file_and_the_block_is_off()
    {
        SongEditResult made = AudioCopies.Replace(Song, Context, "lead", "audio/lead.wav", 7);
        Assert.True(made.Ok, made.Error);
        AmpleDocument doc = Parser.Parse(made.Text!, Corpus.Spec);
        BlockNode audio = doc.Blocks.Single(b => b.Name == "lead-audio");
        Assert.Equal(("import-audio", 3, 7), (audio.Type, audio.Parts.Single().At, audio.Parts.Single().Length));   // from its first bar; the sound rings longer than the clips
        Assert.Contains(audio.Parameters, p => p.Name == "tint" && p.Value == "red");
        Assert.Equal("lead-audio.audio>mix.audio1, lead-audio.audio>space.audio, mix.audio>out.audio, n.notes>lead.notes, space.audio>mix.audio2", Cables(made.Text!));
        Assert.Contains("disabled", doc.Blocks.Single(b => b.Name == "lead").Flags);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Back_gives_the_block_its_cables_again()
    {
        string audio = AudioCopies.Replace(Song, Context, "lead", "audio/lead.wav", 7).Text!;
        Assert.Equal("lead", AudioCopies.SourceOf(Parser.Parse(audio, Corpus.Spec), "lead-audio"));
        SongEditResult back = AudioCopies.Back(audio, Context, "lead-audio");
        Assert.True(back.Ok, back.Error);
        Assert.Equal(Cables(Song), Cables(back.Text!));
        AmpleDocument doc = Parser.Parse(back.Text!, Corpus.Spec);
        Assert.DoesNotContain(doc.Blocks, b => b.Name == "lead-audio");
        Assert.DoesNotContain("disabled", doc.Blocks.Single(b => b.Name == "lead").Flags);
    }

    [Fact]
    public void What_has_no_sound_of_its_own_to_replace_is_refused()
    {
        AmpleDocument doc = Parser.Parse(Song, Corpus.Spec);
        Assert.NotNull(AudioCopies.Problem(doc, "n"));      // notes
        Assert.NotNull(AudioCopies.Problem(doc, "out"));    // nothing plays the master
        Assert.NotNull(AudioCopies.Problem(doc, "gone"));
        Assert.Null(AudioCopies.Problem(doc, "lead"));
        Assert.Null(AudioCopies.SourceOf(doc, "lead"));
        string audio = AudioCopies.Replace(Song, Context, "lead", "audio/lead.wav", 7).Text!;
        Assert.NotNull(AudioCopies.Problem(Parser.Parse(audio, Corpus.Spec), "lead-audio"));
        Assert.NotNull(AudioCopies.Problem(Parser.Parse(audio, Corpus.Spec), "lead"));
    }
}
