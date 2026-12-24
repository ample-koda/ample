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
        view.SelectBlock(copied);
        Assert.True(view.LineKeys(Key.C, ModifierKeys.Control));
        view.SelectBlock(on);
        Assert.True(view.LineKeys(Key.V, ModifierKeys.Control));
        Assert.Equal([$"{pasted} at 5 for 4"], made);
    });
}
