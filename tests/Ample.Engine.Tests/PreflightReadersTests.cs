using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// The check runs the readers of the build on what the parser does not know: options of sections, drum grids, the text of a sequence, the points of a curve. Every case is built too, so what the
/// check refuses and what the build refuses stay the same.
/// </summary>
[Trait("Category", "Engine")]
public sealed class PreflightReadersTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("ample-preflight-readers-").FullName;

    public PreflightReadersTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        File.WriteAllText(Path.Combine(root, "sequences", "bad.seq"), "sequencer 1\nchannel k drum\npattern a\n  k x..z\nplaylist\n  clip a track=1 at=1 for=1\n");
    }

    public void Dispose() => Directory.Delete(root, true);

    private static string Song(string blocks, int ample = 4) => $"composition \"x\" {{ ample {ample}  tempo 120  master-seed 1 }}\n{blocks}\n";

    private AmpleDocument Checked(string song) =>
        Parser.Parse(song, EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(root, blocks, lines, spec: EngineRig.Spec) });

    // a synth, a kit or a sequencer with one fault, the code, and the text on the line the check points at
    public static TheoryData<string, string, string> Faults() => new()
    {
        { "synth s at 1 for 1 {\n  amp { release loud }\n  from c.notes -> notes\n}", "AMP5351", "release loud" },
        { "synth s at 1 for 1 {\n  env 1 { points 0:0, 1x:0.3 }\n  from c.notes -> notes\n}", "AMP5351", "points" },
        { "sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel k drum\n    pattern a\n      k x..z\n    playlist\n      clip a track=1 at=1 for=1\n  }\n}", "AMP5380", "k x..z" },
        { "sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel k drum\n    pattern a\n      k x...\n    playlist\n      clip b track=1 at=1 for=1\n  }\n}", "AMP5380", "clip b" },
        { "sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel n notes\n    pattern a\n      n hello\n    playlist\n      clip a track=1 at=1 for=1\n  }\n}", "AMP5380", "n hello" },
        { "sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    chanel k drum\n  }\n}", "AMP5380", "chanel k drum" },
        { "sequencer s at 1 for 1 {\n  file sequences/bad.seq\n}", "AMP5380", "file sequences/bad.seq" },
    };

    [Theory]
    [MemberData(nameof(Faults))]
    public async Task What_the_build_refuses_the_check_says_first_on_its_line(string block, string code, string line)
    {
        string song = Song("midi-clip c at 1 for 1 {\n  notes 1:0:1:60:100\n}\n" + block);
        AmpleDocument doc = Checked(song);
        Diagnostic error = Assert.Single(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(code, error.Code);
        Assert.Contains(line, song.Split('\n')[error.Line - 1], StringComparison.Ordinal);

        using EngineRig rig = await EngineRig.CreateAsync();
        Directory.CreateDirectory(Path.Combine(rig.ProjectRoot, "sequences"));
        File.Copy(Path.Combine(root, "sequences", "bad.seq"), Path.Combine(rig.ProjectRoot, "sequences", "bad.seq"));
        BlockResult built = (await rig.Engine.BuildAsync(EngineRig.Parse(song + "master out {\n  from s.audio -> audio\n}\n"))).Blocks.Single(b => b.Block == "s");
        Assert.Null(built.TakeId);
        Assert.Contains(code, built.Message ?? string.Empty, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("synth s {\n  osc 1 { wave saw }\n  filter 1 { cutoff 800 Hz  env 2 }\n  amp { release 1 s }\n}")]
    [InlineData("synth s {\n  enabled off\n  amp { release loud }\n}")]
    [InlineData("synth s disabled {\n  amp { release loud }\n}")]
    [InlineData("sequencer s disabled {\n  sequence {\n    a: x..x\n  }\n}")]
    [InlineData("drums d at 1 for 1 {\n  patterns \"a=kick:x... snare:..x. / b=hat:xxxx\"\n  song a b\n}")]
    [InlineData("drums d at 1 for 1 {\n  kit ample-legacy-v0.1.32\n  pattern \"kick:x..q\"\n}")]
    [InlineData("sequencer s at 1 for 1 {\n  sequence {\n    sequencer 1\n    channel k drum mute=on\n    pattern a\n      k x..z\n    playlist\n      clip a track=1 at=1 for=1\n  }\n}")]
    [InlineData("curve c {\n  value auto(1:0, 5:1000)\n}")]
    [InlineData("curve c {\n  unit %\n  value auto(1:0, 5:25 exp 40)\n}")]
    [InlineData("curve c {\n  value random(1, 0, 1000, seed=7)\n}")]
    [InlineData("volume v {\n  gain auto(1:-3, 5:-6 dB)\n}")]
    public void What_the_build_takes_has_no_error(string block) =>
        Assert.Empty(Checked(Song(block)).Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));

    [Theory]
    [InlineData("curve c {\n  value auto(1:0, 5:0.5)\n}")]
    [InlineData("curve c {\n  unit Hz\n  value auto(1:0, 5:2.5)\n}")]
    public void A_curve_block_takes_whole_numbers_and_the_check_says_how(string block)
    {
        Diagnostic error = Assert.Single(Checked(Song(block)).Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("AMP5371", error.Code);
        Assert.Contains("whole numbers", error.Hint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("auto(1:0, 5:1)", "", true)]             // 0 to 1 on a scale of 1000
    [InlineData("auto(1:0, 5:1000)", "", false)]
    [InlineData("auto(1:0, 5:400)", "", true)]
    [InlineData("auto(1:0, 5:400)", "  threshold 0.3\n", false)]
    [InlineData("auto(1:600, 5:1000)", "", true)]        // never below, so never up through it
    [InlineData("auto(1:1000, 5:0)", "  direction falling\n", false)]
    [InlineData("auto(1:1000, 5:600)", "  direction falling\n", true)]
    public void A_fire_block_that_cannot_fire_is_a_warning(string curve, string lines, bool warned)
    {
        AmpleDocument doc = Checked(Song($"curve c {{\n  value {curve}\n}}\nfire f {{\n{lines}  from c.level -> in\n}}"));
        Assert.Equal(warned ? 1 : 0, doc.Diagnostics.Count(d => d.Code == "AMP2297"));
    }

    [Theory]
    [InlineData("wave=sine", 1)]
    [InlineData("wave=triangle", 0)]
    [InlineData("", 0)]
    public void A_wave_a_channel_does_not_have_is_a_warning(string wave, int warned)
    {
        string song = Song($"sequencer s at 1 for 1 {{\n  sequence {{\n    sequencer 1\n    channel n notes {wave}\n    pattern a\n"
            + "      n 1:0:1:60:100\n    playlist\n      clip a track=1 at=1 for=1\n  }\n}");
        Diagnostic[] found = [.. Checked(song).Diagnostics.Where(d => d.Code == "AMP2298")];
        Assert.Equal(warned, found.Length);
        if (warned > 0) Assert.Contains("wave=sine", song.Split('\n')[found[0].Line - 1], StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("pattern a\n      leed 1:0:1:60:100", "a", 1)]
    [InlineData("pattern a\n      lead 1:0:1:60:100", "a", 0)]
    [InlineData("pattern a\n      lead 1:0:1:60:100\n      leed -", "a", 0)]                                              // silent anyway
    [InlineData("pattern a\n      lead 1:0:1:60:100\n    pattern b\n      leed 1:0:1:60:100", "a", 0)]                  // b does not play
    [InlineData("pattern a\n      leed 1:0:1:60:100\n    pattern b from=a\n      lead 1:0:1:62:100", "b", 1)]           // b plays the rows of a
    public void A_row_for_a_channel_that_does_not_exist_is_a_warning(string patterns, string played, int warned)
    {
        string song = Song($"sequencer s at 1 for 1 {{\n  sequence {{\n    sequencer 1\n    channel lead notes\n    {patterns}\n    playlist\n      clip {played} track=1 at=1 for=1\n  }}\n}}");
        Diagnostic[] found = [.. Checked(song).Diagnostics.Where(d => d.Code == "AMP2299")];
        Assert.Equal(warned, found.Length);
        Assert.All(found, d => Assert.Equal("Did you mean lead? Or add a line: channel leed ...", d.Hint));
        Assert.All(found, d => Assert.Equal("leed", song.Split('\n')[d.Line - 1][(d.Col - 1)..(d.EndCol - 1)]));
    }

    [Theory]
    [InlineData("hat drum", "bass x..x", "Did you mean hat? Or add a line: channel bass ...")]                            // a near name may be another channel
    [InlineData("hat drum", "strings x..x", "Add a line: channel strings ...")]
    [InlineData("lead notes", "1:0:1:60:100 1:1:1:62:100", "Start the row with the name of its channel: lead 1:0:1:60:100")]   // the name was left out
    [InlineData("lead notes", "1:0:1:60:100", "Start the row with the name of its channel: lead 1:0:1:60:100")]                // of a row of one note
    public void The_hint_of_a_silent_row_can_be_followed(string channel, string row, string hint)
    {
        AmpleDocument doc = Checked(Song($"sequencer s at 1 for 1 {{\n  sequence {{\n    sequencer 1\n    channel {channel}\n"
            + $"    pattern a\n      {row}\n    playlist\n      clip a track=1 at=1 for=1\n  }}\n}}"));
        Assert.Equal(hint, Assert.Single(doc.Diagnostics, d => d.Code == "AMP2299").Hint);
    }

    [Fact]
    public void One_fault_is_one_message()
    {
        AmpleDocument doc = Checked(Song("synth s {\n  amp { release loud }\n}"));
        Assert.Single(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    // the songs of this repository that build must pass the check: no false alarm
    [Fact]
    [Trait("Speed", "Slow")]
    public void No_song_of_the_repository_gets_an_error_from_the_readers_alone()
    {
        List<string> wrong = [];
        string top = global::Ample.Testing.RepoRoot.Folder;
        foreach (string folder in new[] { "docs/clientside-preview/demo", "docs/examples", "spec-tests/old-songs", "spec-tests/exact-songs", "tools/lite-demos" })
        {
            foreach (string file in Directory.EnumerateFiles(Path.Combine(top, folder), "*.amplet", SearchOption.AllDirectories))
            {
                string text = File.ReadAllText(file);
                HashSet<string> before = [.. EngineRig.Parse(text).Diagnostics.Select(d => $"{d.Line} {d.Code}")];
                AmpleDocument doc = Parser.Parse(text, EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(null, blocks, lines, spec: EngineRig.Spec) });
                wrong.AddRange(doc.Diagnostics.Where(d => d.Severity == Severity.Error && d.Code is "AMP5351" or "AMP5380" or "AMP5371" && !before.Contains($"{d.Line} {d.Code}"))
                    .Select(d => $"{Path.GetRelativePath(top, file)}:{d.Line} {d.Message}"));
            }
        }

        Assert.Empty(wrong);
    }
}
