using System.Text.Json;

namespace Ample.Language.Tests;

/// <summary>The voice a note plays in a drum-voice block (the shared corpus spec-tests/drum-voice/notes.json; web/lib/test/drum-notes.test.mjs reads it too).</summary>
public sealed class DrumNoteMapTests
{
    private static JsonElement Read()
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            string file = Path.Combine(dir.FullName, "spec-tests", "drum-voice", "notes.json");
            if (File.Exists(file)) return JsonDocument.Parse(File.ReadAllText(file)).RootElement.Clone();
        }

        throw new DirectoryNotFoundException("spec-tests/drum-voice/notes.json not found");
    }

    [Fact]
    public void The_General_MIDI_numbers_play_the_voices_of_the_corpus()
    {
        foreach (JsonProperty p in Read().GetProperty("gm").EnumerateObject()) Assert.Equal(p.Value.GetString(), DrumNoteMap.Gm(int.Parse(p.Name, System.Globalization.CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Every_map_of_the_corpus_reads_like_the_browser()
    {
        foreach (JsonElement c in Read().GetProperty("maps").EnumerateArray())
        {
            string text = c.GetProperty("text").GetString()!;
            bool ok = DrumNoteMap.TryParse(text, out IReadOnlyDictionary<int, string> map, out string? error);
            if (c.TryGetProperty("error", out JsonElement bad) && bad.GetBoolean())
            {
                Assert.False(ok, text);
                Assert.False(string.IsNullOrEmpty(error));
            }
            else
            {
                Assert.True(ok, text + " " + error);
                Assert.Equal(c.GetProperty("entries").EnumerateObject().ToDictionary(e => int.Parse(e.Name, System.Globalization.CultureInfo.InvariantCulture), e => e.Value.GetString()!), map);
            }
        }
    }

    [Fact]
    public void A_map_wins_over_the_General_MIDI_number()
    {
        _ = DrumNoteMap.TryParse("36=snare", out IReadOnlyDictionary<int, string> map, out _);
        Assert.Equal("snare", DrumNoteMap.VoiceOf(36, map));
        Assert.Equal("snare", DrumNoteMap.VoiceOf(38, map));
        Assert.Equal("hat", DrumNoteMap.VoiceOf(42, map));
    }
}
