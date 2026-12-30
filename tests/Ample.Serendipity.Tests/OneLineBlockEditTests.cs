using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The edits of the Studio on a block that stands on one line: the edit gives the text it gives on the block over several lines, and the blocks it does not touch stay on
/// their line (docs/language/03-syntax.md).
/// </summary>
public sealed class OneLineBlockEditTests
{
    private const string Others = "volume v at 1 for 4 { gain -3 dB; from lead.audio -> audio }\n";
    private const string Song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead at 1 for 2, 5 for 2 { osc 1 { wave saw }  lfo 1 { rate 2 Hz }  release 200 ms }\n"
        + "drum-voice kit { voice snare { tone 80 % } }\n" + Others;

    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static AmpleDocument Parse(string text)
    {
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        return Parser.Parse(text, Spec, new ParseOptions { RequireProjectLine = false });
    }

    public static TheoryData<string, Func<AmpleDocument, string, (string? Text, string? Error)>> Changes => new()
    {
        { "add a section", (d, t) => SynthEditing.Add(d, t, "lead", "filter") },
        { "add a nested section", (d, t) => DrumVoiceEditing.AddNested(d, t, "kit", "snare", "mode") },
        { "remove a section", (d, t) => SynthEditing.Remove(d, t, "lead", "lfo1") },
        { "apply a preset", (d, t) => SynthEditing.ApplyPreset(d, t, "lead", SynthEditing.Presets.Keys.First()) },
        { "move a part", (d, t) => TimelineEdits.WithPart(d, t, "lead", 1, 7, 2) },
        { "remove a part", (d, t) => TimelineEdits.WithoutPart(d, t, "lead", 0) },
        { "copy a part", (d, t) => TimelineClipEdits.CopyAfter(d, t, "lead", 1) },
        { "split a part", (d, t) => TimelineClipEdits.Split(d, t, "lead", 1, 6) },
    };

    // Pins: a block behind spaces was read as a block, but every edit went by its lines and found none
    [Theory]
    [MemberData(nameof(Changes))]
    public void An_edit_of_a_block_behind_spaces_gives_the_same(string name, Func<AmpleDocument, string, (string? Text, string? Error)> change)
    {
        string song = Song.Replace("\nsynth lead", "\n  synth lead", StringComparison.Ordinal).Replace("\ndrum-voice", "\n  drum-voice", StringComparison.Ordinal);
        string lines = SpreadText.Of(song)!.Text;
        (string? made, string? error) = change(Parse(song), song);
        (string? expected, string? why) = change(Parse(lines), lines);
        Assert.Equal((name, why), (name, error));
        Assert.Equal(expected, made is null ? null : SpreadText.Of(made)?.Text ?? made);
        Assert.Contains(Others, made ?? song, StringComparison.Ordinal);
    }

    [Theory]
    [MemberData(nameof(Changes))]
    public void An_edit_gives_the_text_of_the_block_over_several_lines(string name, Func<AmpleDocument, string, (string? Text, string? Error)> change)
    {
        string lines = SpreadText.Of(Song)!.Text;
        (string? made, string? error) = change(Parse(Song), Song);
        (string? expected, string? why) = change(Parse(lines), lines);
        Assert.Equal((name, why), (name, error));
        if (expected is null) { Assert.Null(made); return; }
        Assert.Equal(expected, SpreadText.Of(made!)?.Text ?? made);
        Assert.Contains(Others, made, StringComparison.Ordinal);
        Assert.NotEqual(Song, made);
        Assert.DoesNotContain(Parse(made!).Diagnostics, d => d.Code == "AMP1100");
    }
}
