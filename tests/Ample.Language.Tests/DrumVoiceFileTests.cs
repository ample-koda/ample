namespace Ample.Language.Tests;

/// <summary>The .ampledrum file of a drum-voice block (NT9): Extract followed by Embed gives the same song, and what cannot be moved, or read, is refused with a reason.</summary>
public sealed class DrumVoiceFileTests
{
    private const string Song = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n  seed 3\n"
        + "  voice kick { preset 808-kick  decay 700ms }\n  # the snare of the verse\n  voice snare {\n    preset 909-snare\n    noise-decay 160ms\n  }\n\n  voice hat { preset 808-hat }\n"
        + "  pattern kick:x...x... snare:....x... hat:x.x.x.x.\n}\n";

    private static BlockNode Kit(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Shipped | SyntaxFeatures.Sections);
        return Parser.Parse(text, Corpus.Spec).Blocks.Single(b => b.Name == "kit");
    }

    [Fact]
    public void The_editors_offer_Extract_and_Embed_by_one_rule()
    {
        // the same cases as web/lib/test/drum-voice-file.test.mjs (drumVoiceActions); the web and the native editor disagreed about the same kit
        Assert.Equal((true, false), (DrumVoiceFile.Actions(2, null).Extract, DrumVoiceFile.Actions(2, null).Embed));   // voices in the song, no file
        Assert.StartsWith("Embed in the song is off", DrumVoiceFile.Actions(2, null).EmbedOff, StringComparison.Ordinal);
        Assert.Equal((false, true), (DrumVoiceFile.Actions(0, "drums/kit.ampledrum").Extract, DrumVoiceFile.Actions(0, "drums/kit.ampledrum").Embed));
        Assert.False(DrumVoiceFile.Actions(2, "drums/kit.ampledrum").Extract);   // voices and a file
        Assert.Equal((false, false), (DrumVoiceFile.Actions(0, "  ").Extract, DrumVoiceFile.Actions(0, "  ").Embed));   // nothing at all
    }

    [Fact]
    public void Extract_then_embed_gives_the_same_song()
    {
        (string? song, string? file, string? error) = DrumVoiceFile.Extract(Song, Kit(Song), "drums/kit.ampledrum");
        Assert.Null(error);
        Assert.Contains("  file drums/kit.ampledrum\n  pattern", song, StringComparison.Ordinal);
        Assert.DoesNotContain("voice kick", song!, StringComparison.Ordinal);
        Assert.StartsWith("voice kick { preset 808-kick  decay 700ms }\n# the snare of the verse\nvoice snare {\n  preset 909-snare\n", file, StringComparison.Ordinal);
        (string? back, string? embedError) = DrumVoiceFile.Embed(song!, Kit(song!), file!);
        Assert.Null(embedError);
        Assert.Equal(Song, back);
    }

    [Fact]
    public void A_path_with_spaces_is_quoted_and_the_voices_must_stand_together()
    {
        (string? song, _, _) = DrumVoiceFile.Extract(Song, Kit(Song), "drums/my kit.ampledrum");
        Assert.Contains("  file \"drums/my kit.ampledrum\"\n", song, StringComparison.Ordinal);
        string apart = Song.Replace("  # the snare of the verse\n", "  swing 20\n", StringComparison.Ordinal);
        Assert.Contains("do not stand together", DrumVoiceFile.Extract(apart, Kit(apart), "drums/kit.ampledrum").Error, StringComparison.Ordinal);
        string both = Song.Replace("  seed 3\n", "  seed 3\n  file drums/old.ampledrum\n", StringComparison.Ordinal);
        Assert.Contains("already reads a file", DrumVoiceFile.Extract(both, Kit(both), "drums/kit.ampledrum").Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Embed_refuses_a_file_that_is_not_only_voices_and_a_voice_the_song_has_already()
    {
        string reading = "composition \"x\" { ample 1  tempo 120  master-seed 7 }\n\ndrum-voice kit {\n  file drums/kit.ampledrum\n  voice kick { preset 909-kick }\n  pattern kick:x...\n}\n";
        Assert.Contains("voice kick of its own", DrumVoiceFile.Embed(reading, Kit(reading), "voice kick { preset 808-kick }\n").Error, StringComparison.Ordinal);
        Assert.Contains("only voice sections", DrumVoiceFile.Embed(reading, Kit(reading), "pattern kick:x...\n").Error, StringComparison.Ordinal);
        Assert.NotNull(DrumVoiceFile.Embed(reading, Kit(reading), "voice snare { preset 909-snare\n").Error);   // a section that is not closed
    }

    [Fact]
    public void Reading_a_file_caps_its_size_and_its_voices_and_refuses_a_voice_twice()
    {
        Assert.Contains("larger than", Assert.Single(DrumVoiceFile.Read(new string('#', DrumVoiceFile.MaxBytes + 1)).Problems), StringComparison.Ordinal);
        string many = string.Concat(Enumerable.Range(0, DrumVoiceFile.MaxVoices + 1).Select(i => $"voice v{i} {{ preset 808-hat }}\n"));
        Assert.Contains("more than", Assert.Single(DrumVoiceFile.Read(many).Problems), StringComparison.Ordinal);
        Assert.Contains("twice", Assert.Single(DrumVoiceFile.Read("voice a { preset 808-hat }\nvoice A { preset 808-hat }\n").Problems), StringComparison.Ordinal);
        Assert.Equal(["kick", "snare"], DrumVoiceFile.Read("# a kit\nvoice kick { preset 808-kick }\n\nvoice snare {\n  preset 909-snare\n}\n").Voices.Select(v => v.Label!));
    }

    [Fact]
    public void The_corpus_of_the_twin_gives_the_same_songs_and_files()
    {
        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(Corpus.Read("spec-tests/drum-voice/file.json"));
        foreach (System.Text.Json.JsonElement c in doc.RootElement.GetProperty("cases").EnumerateArray())
        {
            string song = c.GetProperty("song").GetString()!;
            bool error = c.TryGetProperty("error", out _);
            if (c.GetProperty("op").GetString() == "extract")
            {
                (string? next, string? file, string? why) = DrumVoiceFile.Extract(song, Kit(song), c.GetProperty("path").GetString()!);
                Assert.True(error == (why is not null), song);
                if (error) continue;
                Assert.Equal(c.GetProperty("expectedSong").GetString(), next);
                Assert.Equal(c.GetProperty("expectedFile").GetString(), file);
            }
            else
            {
                (string? next, string? why) = DrumVoiceFile.Embed(song, Kit(song), c.GetProperty("fileText").GetString()!);
                Assert.True(error == (why is not null), song + c.GetProperty("fileText").GetString());
                if (!error) Assert.Equal(c.GetProperty("expectedSong").GetString(), next);
            }
        }
    }

    [Theory]
    [InlineData("drums/kit.ampledrum", true)]
    [InlineData("kit.AMPLEDRUM", true)]
    [InlineData("drums/kit.ampleseq", false)]
    [InlineData("/abs/kit.ampledrum", false)]
    [InlineData("C:/abs/kit.ampledrum", false)]
    [InlineData("C:kit.ampledrum", false)]
    [InlineData("\\abs\\kit.ampledrum", false)]
    [InlineData("\\\\server\\share\\kit.ampledrum", false)]
    [InlineData("d/c:/kit.ampledrum", true)]   // only the start counts here: the project check is ProjectPath.Resolve
    [InlineData("", false)]
    public void Only_a_relative_ampledrum_path_is_a_drum_voice_file(string path, bool ok) => Assert.Equal(ok, DrumVoiceFile.IsPath(path));
}
