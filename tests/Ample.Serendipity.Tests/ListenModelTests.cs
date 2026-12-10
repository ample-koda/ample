using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>Listening while editing (J1): which job the cursor, the song and the bars ask for, and what loops.</summary>
public sealed class ListenModelTests
{
    private const string Song = """
        composition "listen" { ample 1  tempo 120  master-seed 3 }

        midi-clip melody at 1 for 4 {
          notes 1:0:1:60:100
        }

        synth lead {
          from melody.notes -> notes
        }

        delay echo {
          from lead.audio -> audio
        }

        master out {
          from echo.out -> audio
        }
        """;

    private static readonly SpecData Spec = LoadSpec();

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }

    private static AmpleDocument Parse() => Parser.Parse(Song, Spec);

    [Theory]
    [InlineData(8, "lead")]    // inside the synth
    [InlineData(12, "echo")]   // inside the delay
    [InlineData(2, null)]      // between blocks
    [InlineData(3, "melody")]  // the first line of a block
    [InlineData(5, "melody")]  // its closing brace
    public void The_block_under_the_cursor_is_the_one_whose_lines_hold_it(int line, string? expected) =>
        Assert.Equal(expected, ListenModel.BlockAtLine(Parse(), line));

    [Fact]
    public void A_clip_has_no_sound_of_its_own_so_the_instrument_it_feeds_is_heard()
    {
        ListenJob? job = ListenModel.JobFor(Parse(), Spec, ListenTarget.Cursor, 4, 1, 4, out string? why);
        Assert.Null(why);
        Assert.Equal("lead", job!.Block);
        Assert.Equal("lead (fed by melody)", job.Label);
        Assert.Equal("block:lead", job.Key);
    }

    [Fact]
    public void No_block_under_the_cursor_listens_to_the_song_and_says_so()
    {
        ListenJob? job = ListenModel.JobFor(Parse(), Spec, ListenTarget.Cursor, 2, 1, 4, out string? why);
        Assert.Equal("out", job!.Block);
        Assert.Equal("song", job.Key);
        Assert.Contains("No block under the cursor", why, StringComparison.Ordinal);
    }

    [Fact]
    public void Bars_build_the_master_and_loop_exactly_those_bars()
    {
        ListenJob? job = ListenModel.JobFor(Parse(), Spec, ListenTarget.Bars, 1, 3, 2, out _);   // the last bar is never before the first
        Assert.Equal(("out", 3, 3), (job!.Block, job.FirstBar, job.LastBar));
        Assert.Equal((TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(6)), ListenModel.LoopOf(job, 120, 4, TimeSpan.FromSeconds(30)));
        Assert.Equal((TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(5)), ListenModel.LoopOf(job, 120, 4, TimeSpan.FromSeconds(5)));   // cut at the end of the take
        Assert.Null(ListenModel.LoopOf(job, 120, 4, TimeSpan.FromSeconds(3)));   // the bars lie after the take
    }

    [Fact]
    public void A_block_or_the_song_loops_its_whole_take()
    {
        ListenJob job = new("block:lead", "lead", null, null, "lead");
        Assert.Equal((TimeSpan.Zero, TimeSpan.FromSeconds(8)), ListenModel.LoopOf(job, 120, 4, TimeSpan.FromSeconds(8)));
    }
}
