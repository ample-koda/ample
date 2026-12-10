using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>What the build refuses for a block, found before anything is rendered (the check says what the build refuses): the MIDI file of a midi block and the track it plays.</summary>
public sealed class BlockPreflightTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-block-preflight-" + Guid.NewGuid().ToString("N"));

    public BlockPreflightTests()
    {
        Directory.CreateDirectory(Path.Combine(root, "midi"));
        File.WriteAllBytes(Path.Combine(root, "midi", "one.mid"), Smf(1));
        File.WriteAllBytes(Path.Combine(root, "midi", "two.mid"), Smf(2));
        File.WriteAllText(Path.Combine(root, "midi", "broken.mid"), "this is not a MIDI file");
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        File.WriteAllText(Path.Combine(root, "sequences", "a.seq"), "sequencer 1\nchannel kick drum\nchannel hat drum\n");
    }

    public void Dispose() => Directory.Delete(root, true);

    // a format 1 file with some tracks that each hold one note
    private static byte[] Smf(int tracks)
    {
        List<byte> bytes = [0x4d, 0x54, 0x68, 0x64, 0, 0, 0, 6, 0, 1, 0, (byte)tracks, 0, 96];
        for (int t = 0; t < tracks; t++)
        {
            byte[] body = [0, 0x90, 60, 96, 96, 0x80, 60, 0, 0, 0xff, 0x2f, 0];
            bytes.AddRange([0x4d, 0x54, 0x72, 0x6b, 0, 0, 0, (byte)body.Length]);
            bytes.AddRange(body);
        }

        return [.. bytes];
    }

    private IReadOnlyList<Diagnostic> Check(string block) => Parser.Parse(
        "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\n" + block + "\n",
        EngineRig.Spec, new ParseOptions { Preflight = (blocks, lines) => BlockPreflight.Check(root, blocks, lines) }).Diagnostics;

    [Theory]
    [InlineData("midi/one.mid", "1", "AMP5503")]
    [InlineData("midi/one.mid", "7", "AMP5503")]
    [InlineData("midi/two.mid", "2", "AMP5503")]
    [InlineData("midi/two.mid", "-1", "AMP5503")]
    [InlineData("midi/two.mid", "first", "AMP5503")]
    [InlineData("midi/missing.mid", "all", "AMP5501")]
    [InlineData("midi/broken.mid", "all", "AMP5501")]
    [InlineData("../outside.mid", "all", "AMP5201")]
    public void A_midi_file_or_track_the_build_refuses_is_an_error_on_its_line(string file, string track, string code)
    {
        IReadOnlyList<Diagnostic> found = Check($"midi hook {{\n  file {file}\n  track {track}\n}}");
        Diagnostic error = Assert.Single(found, d => d.Code == code);
        Assert.Equal(Severity.Error, error.Severity);
        Assert.Equal(code == "AMP5503" ? 5 : 4, error.Line);   // composition, empty, header, file (4), track (5)
    }

    [Fact]
    public void The_message_names_the_real_number_of_tracks()
    {
        Diagnostic error = Assert.Single(Check("midi hook {\n  file midi/two.mid\n  track 5\n}"), d => d.Code == "AMP5503");
        Assert.Contains("0 to 1", error.Message, StringComparison.Ordinal);
        Assert.Contains("2 tracks", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("midi/one.mid", "0")]
    [InlineData("midi/one.mid", "all")]
    [InlineData("midi/two.mid", "1")]
    [InlineData("midi/two.mid", "0")]
    public void A_midi_file_and_track_that_exist_have_no_error(string file, string track) =>
        Assert.DoesNotContain(Check($"midi hook {{\n  file {file}\n  track {track}\n}}"), d => d.Code is "AMP5503" or "AMP5501");

    // the values the build reads with its own parsers: the check reads them with the same ones (same code as the build)
    [Theory]
    [InlineData("gm g at 1 for 4 {\n  engine double\n}", "AMP5383")]
    [InlineData("midi-render g at 1 for 4 {\n  engine quick\n}", "AMP5383")]
    [InlineData("ai-voice v at 1 for 4 {\n  engine cloud\n}", "AMP5383")]
    [InlineData("autotune a {\n  key H minor\n}", "AMP5397")]
    [InlineData("autotune a {\n  key A wobble\n}", "AMP5397")]
    [InlineData("sequencer s at 1 for 4 {\n  file sequences/a.seq\n  lanes lane9=kick\n}", "AMP5380")]
    [InlineData("sequencer s at 1 for 4 {\n  file sequences/a.seq\n  lanes lane1=snare\n}", "AMP5380")]
    [InlineData("sequencer s at 1 for 4 {\n  file sequences/a.seq\n  lanes kick\n}", "AMP5380")]
    [InlineData("midi-clip c at 1 for 1 {\n  cc 74-20\n}", "AMP5506")]
    [InlineData("midi-clip c at 1 for 1 {\n  cc 200=5\n}", "AMP5506")]
    [InlineData("midi-clip c at 1 for 1 {\n  modwheel loud\n}", "AMP5506")]
    [InlineData("reverb r {\n  mix env(1, 2)\n}", "AMP5371")]
    [InlineData("reverb r {\n  mix lfo(3, 0, 100)\n}", "AMP5371")]
    public void A_value_the_build_refuses_is_an_error_with_the_code_of_the_build(string block, string code)
    {
        Diagnostic error = Assert.Single(Check(block), d => d.Code == code);
        Assert.Equal(Severity.Error, error.Severity);
    }

    [Theory]
    [InlineData("gm g at 1 for 4 {\n  engine float\n}")]
    [InlineData("autotune a {\n  key A minor\n}")]
    [InlineData("autotune a {\n  key auto\n}")]
    [InlineData("sequencer s at 1 for 4 {\n  file sequences/a.seq\n  lanes lane1=kick lane2=hat+kick lane3=all\n}")]
    [InlineData("midi-clip c at 1 for 1 {\n  cc 74=20 1=auto(1:0, 2:100)\n}")]
    [InlineData("reverb r {\n  mix env(1, 2, 4, 2, 0, 50)\n}")]
    [InlineData("reverb r {\n  mix lfo(4, 0, 50)\n}")]
    public void A_value_the_build_takes_has_no_error(string block) =>
        Assert.DoesNotContain(Check(block), d => d.Code is "AMP5383" or "AMP5397" or "AMP5380" or "AMP5506" or "AMP5371");

    [Theory]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  pattern \"kick:x...\"\n  song main main end\n}")]
    [InlineData("drum-voice v at 1 for 4 {\n  song main\n}")]
    [InlineData("guitar g at 1 for 4 {\n  song verse\n}")]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  patterns \"verse=kick:x...\"\n  song verse*0\n}")]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  patterns \"=kick:x...\"\n}")]
    public void A_drum_song_or_pattern_list_the_build_refuses_is_an_error_with_the_names_it_knows(string block)
    {
        Diagnostic error = Assert.Single(Check(block), d => d.Code == "AMP5351");
        Assert.Equal(Severity.Error, error.Severity);
    }

    [Theory]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  pattern \"kick:x...\"\n  song pattern pattern\n}")]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  patterns \"end=kick:x... snare:..x.\"\n  song end*2 beat-A\n}")]
    [InlineData("drums d at 1 for 4 {\n  kit samples/kit\n  patterns end = \"kick:x... snare:..x.\"\n  song end\n}")]
    public void A_drum_song_the_build_takes_has_no_error(string block) => Assert.DoesNotContain(Check(block), d => d.Code == "AMP5351");

    [Fact]
    public void A_midi_block_without_a_file_or_without_a_project_is_left_to_the_build()
    {
        Assert.DoesNotContain(Check("midi hook {\n  track 3\n}"), d => d.Code == "AMP5503");
        Assert.Empty(BlockPreflight.Check(null, [new BlockNode { Type = "midi", Name = "x" }], []));
    }
}
