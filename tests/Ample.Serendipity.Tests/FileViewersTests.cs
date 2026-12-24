using Ample.Audio.Instruments;
using Ample.Language.Highlighting;

namespace Ample.Serendipity.Tests;

/// <summary>V3 (sequences and lyrics open as text with their colouring) and V5 (the read-only SoundFont viewer).</summary>
public sealed class FileViewersTests
{
    [Theory]
    [InlineData("lyrics/words.lyr", true)]
    [InlineData("lyrics/WORDS.LYR", true)]
    [InlineData("lyrics/a.amplelrc", true)]
    [InlineData("sequences/beat.ampleseq", true)]
    [InlineData("old.seq", true)]
    [InlineData("samples/font.sf2", false)]
    public void Sequences_and_lyrics_open_as_text(string path, bool text) => Assert.Equal(text, FileSwitcher.CanOpen(path));

    [Theory]
    [InlineData("a.lyr", TextLanguage.Lyrics)]
    [InlineData("a.LRC", TextLanguage.Lyrics)]
    [InlineData("a.amplelrc", TextLanguage.Lyrics)]
    [InlineData("a.ampleseq", TextLanguage.Ample)]
    [InlineData("a.amplec", TextLanguage.Ample)]
    [InlineData("a.txt", TextLanguage.Ample)]
    [InlineData("trackers/a.ampletracker", TextLanguage.Tracker)]
    [InlineData("a.AMPLETRACKER", TextLanguage.Tracker)]
    public void The_language_follows_the_extension(string path, TextLanguage language) => Assert.Equal(language, TextLanguages.Of(path));

    [Fact]
    public void A_lyrics_line_colours_its_tags_and_leaves_the_words_plain()
    {
        List<HighlightPiece> tokens = [];
        TextLanguages.TokenizeLyricsLine("[bar 1] [Verse] Morning light is on the road", tokens);
        Assert.Equal([new HighlightPiece(0, 7, HighlightKind.Number), new HighlightPiece(8, 7, HighlightKind.Keyword)], tokens);

        TextLanguages.TokenizeLyricsLine("[00:12.50]Twinkle", tokens);
        Assert.Equal([new HighlightPiece(0, 10, HighlightKind.Number)], tokens);

        TextLanguages.TokenizeLyricsLine("  # a note", tokens);
        Assert.Equal([new HighlightPiece(2, 8, HighlightKind.Comment)], tokens);

        TextLanguages.TokenizeLyricsLine("[unclosed tag", tokens);
        Assert.Empty(tokens);
        TextLanguages.TokenizeLyricsLine("words [not a tag]", tokens);
        Assert.Empty(tokens);
    }

    [Fact]
    public void The_soundfont_viewer_says_what_the_file_holds_and_when_a_list_is_cut()
    {
        Sf2Overview small = new("Tiny", "2.01", [new Sf2PresetInfo(0, 5, "Tiny Lead", 1)], [new Sf2SampleInfo("saw", 100, 44100, 60, "mono")], 1, 1, 1);
        Assert.Equal("Tiny (font.sf2), SoundFont 2.01, read-only", SoundFontDocument.Header(small, "font.sf2"));
        Assert.Equal("1 preset, 1 instrument, 1 sample.", SoundFontDocument.Counts(small));

        Sf2Overview cut = small with { PresetCount = Sf2Overview.MaxRows + 10 };
        Assert.EndsWith("The lists show the first 5000.", SoundFontDocument.Counts(cut), StringComparison.Ordinal);
        Assert.Equal("font.sf2, SoundFont 2.01, read-only", SoundFontDocument.Header(small with { Name = string.Empty }, "font.sf2"));
    }

    [Fact]
    public void A_preset_is_auditioned_from_this_file_with_its_bank_and_program_and_bank_128_is_a_drum_kit()
    {
        Assert.Equal(new GmVoice("samples/font.sf2", 0, 5, false), SoundFontDocument.VoiceOf("samples/font.sf2", new Sf2PresetInfo(0, 5, "Lead", 1)));
        Assert.True(SoundFontDocument.VoiceOf("samples/font.sf2", new Sf2PresetInfo(128, 0, "Standard", 1)).Drum);
        Assert.True(SoundFontDocument.Is("samples/FONT.SF2"));
        Assert.False(SoundFontDocument.Is("samples/font.sf3"));
    }
}
