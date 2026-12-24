using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Ample.Serendipity.Tests;

/// <summary>The notes on the keys of the computer (issue 67) and the names of the pitches (issue 69), from the cases the web Studio reads too.</summary>
public sealed class TypingLayoutTests
{
    private static JsonArray Cases(string file) =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", file)))!["cases"]!.AsArray();

    [Fact]
    public void Every_key_plays_the_note_of_its_place()
    {
        foreach (JsonNode? one in Cases("typing-layout.json"))
        {
            string code = one!["code"]!.GetValue<string>();
            int scan = TypingLayout.ScanOf(code) ?? 0;   // a place that no layout has plays nothing
            int? pitch = TypingLayout.Pitch(scan, one["layout"]!.GetValue<string>(), one["first"]!.GetValue<int>());
            Assert.True(pitch == one["pitch"]?.GetValue<int>(), $"{one["layout"]} {code} plays {pitch}");
        }
    }

    [Fact]
    public void One_row_goes_from_a_to_p_and_the_brackets_move_the_octave()
    {
        // the row the Keyboard panel had before there was a second layout
        Assert.Equal("AWSEDFTGYHUJKOLP", string.Concat(TypingLayout.Keys(TypingLayout.OneRow).Select(k => k.Letter)));
        Assert.Equal(Enumerable.Range(48, 16), TypingLayout.Keys(TypingLayout.OneRow).Select(k => TypingLayout.Pitch(k.Scan, TypingLayout.OneRow, 48)!.Value));
        Assert.Equal((-1, 1, 0), (TypingLayout.OctaveStep(0x1A), TypingLayout.OctaveStep(0x1B), TypingLayout.OctaveStep(0x19)));
    }

    // the places are the same on every keyboard, the letters on them are not
    [Fact]
    public void The_words_name_the_letters_of_the_keyboard_that_is_there()
    {
        char Qwerty(int scan, char letter) => letter;
        Dictionary<int, char> belgian = new() { [0x2C] = 'W', [0x32] = ',', [0x10] = 'A', [0x1E] = 'Q', [0x1A] = '^', [0x1B] = '$' };
        char Belgian(int scan, char letter) => belgian.GetValueOrDefault(scan, letter);
        Assert.Equal("Z to M and Q to P", TypingLayout.RowsText(TypingLayout.TwoRows, Qwerty));
        Assert.Equal("A to P", TypingLayout.RowsText(TypingLayout.OneRow, Qwerty));
        Assert.Equal("[ or ]", TypingLayout.OctaveKeysText(Qwerty));
        Assert.Equal("W to comma and A to P", TypingLayout.RowsText(TypingLayout.TwoRows, Belgian));
        Assert.Equal("Q to P", TypingLayout.RowsText(TypingLayout.OneRow, Belgian));
        Assert.Equal("^ or $", TypingLayout.OctaveKeysText(Belgian));
    }

    [Fact]
    public void A_pitch_has_a_shown_name_and_a_written_one()
    {
        foreach (JsonNode? one in Cases("pitch-names.json"))
        {
            int pitch = one!["pitch"]!.GetValue<int>();
            Assert.Equal(one["written"]!.GetValue<string>(), PitchNames.Written(pitch));
            Assert.Equal(one["c4"]!.GetValue<string>(), PitchNames.Shown(pitch, PitchNames.C4));
            Assert.Equal(one["c5"]!.GetValue<string>(), PitchNames.Shown(pitch, PitchNames.C5));
            Assert.Equal(one["tip"]!.GetValue<string>(), PitchNames.Tip(pitch, PitchNames.C5));
            Assert.Equal(PitchNames.Written(pitch), PitchNames.Tip(pitch, PitchNames.C4));
        }
    }

    [Fact]
    public void No_screen_makes_the_name_of_a_note_itself()
    {
        // the tracker writes notes as its file formats do, and MelodyText writes the song text: neither follows the choice of the person
        string[] own = ["PitchNames.cs", "MelodyText.cs"];
        Regex rule = new(@"/ 12(\.0)?\) - 1\)?\s*\)*\.ToString|""C"" \+ \(\(");
        string folder = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src", "Ample.Serendipity");
        IEnumerable<string> found = Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "Tracker" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            .Where(f => !own.Contains(Path.GetFileName(f)) && rule.IsMatch(File.ReadAllText(f)));
        Assert.Empty(found);
    }
}
