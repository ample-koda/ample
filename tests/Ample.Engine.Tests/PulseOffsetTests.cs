using Ample.Engine.Engine;
using Ample.Language;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A pulse of a synth that is not 50 % wide is heard without its offset (<see cref="PulseOffset"/>). A pulse of 22 % is high for 0.22 of a cycle and low for 0.78: its average is
/// 0.22 - 0.78 = -0.56, and that step at the start and the end of a note is the thump.
/// </summary>
[Trait("Category", "Engine")]
public sealed class PulseOffsetTests
{
    private const string Keep = "  pulse-offset ample-legacy-v0.3.2\n";

    private static string Song(string voice, string extra = "", int ample = 4) =>
        $"composition \"x\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\n"
        + $"midi-clip tune at 1 for 1 {{\n  notes 1:0:3:69:100\n}}\nsynth lead {{\n{extra}{voice}  amp {{ attack 1 ms  sustain 100 %  release 10 ms }}\n"
        + "  from tune.notes -> notes\n}\nmaster master {\n  tail off\n  from lead.audio -> audio\n}\n";

    private static string Osc(string width) => $"  osc 1 {{ wave pulse  pulse-width {width} }}\n";

    private static async Task<short[]> LeadAsync(string song)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        Assert.Empty(doc.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => d.Code + " " + d.Message));
        BuildReport built = await rig.Engine.BuildAsync(doc);
        foreach (BlockResult bad in built.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return P.Take(rig, built, "lead")[0];
    }

    // the average of 44 cycles of the A of 440 Hz (4410 samples), as a part of half the swing of the wave
    private static double Average(short[] take, int from)
    {
        short[] part = take[from..(from + 4410)];
        return part.Average(v => (double)v) / ((part.Max() - part.Min()) / 2.0);
    }

    [Theory]
    [InlineData("22 %", -0.56)]
    [InlineData("80 %", 0.6)]
    public async Task A_pulse_lies_around_zero_and_the_word_keeps_its_offset(string width, double offset)
    {
        short[] now = await LeadAsync(Song(Osc(width))), old = await LeadAsync(Song(Osc(width), Keep));
        Assert.InRange(Average(now, 22050), -0.01, 0.01);
        Assert.InRange(Average(old, 22050), offset - 0.08, offset + 0.08);
    }

    [Fact]
    public async Task A_width_that_moves_leaves_no_offset_at_any_moment()
    {
        string moving = Osc("30 %") + "  lfo 1 { shape sine  rate 1 Hz }\n  mod 1 { from lfo1  to osc1.width  amount 40 % }\n";
        short[] now = await LeadAsync(Song(moving)), old = await LeadAsync(Song(moving, Keep));
        double[] offsets = [.. Enumerable.Range(1, 12).Select(i => Average(old, i * 4410))];
        Assert.True(offsets.Max() - offsets.Min() > 0.3, "the width does not move here");
        Assert.All(Enumerable.Range(1, 12), i => Assert.InRange(Average(now, i * 4410), -0.02, 0.02));
    }

    [Fact]
    public async Task An_operator_with_a_pulse_has_no_offset_either()
    {
        const string fm = "  op 1 { wave pulse  pulse-width 22 %  output 100 % }\n  op 2 { output 0 % }\n";
        Assert.InRange(Average(await LeadAsync(Song(fm)), 22050), -0.01, 0.01);
        Assert.InRange(Average(await LeadAsync(Song(fm, Keep)), 22050), -0.64, -0.48);
    }

    // what reads the wave of another oscillator reads it as it was: the ring of a muted pulse is the same with both words
    [Fact]
    public async Task Ring_and_am_read_the_plain_wave()
    {
        const string ring = "  osc 1 { wave pulse  pulse-width 22 %  mute on }\n  osc 2 { wave sine  ring 1  am 1 }\n";
        Assert.Equal(await LeadAsync(Song(ring, Keep)), await LeadAsync(Song(ring)));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task An_older_song_and_its_migration_sound_as_they_did(int ample)
    {
        string song = Song(Osc("22 %"), ample: ample), migrated = AmpleMigration.Plan(song, EngineRig.Spec).Text;
        Assert.Contains(Keep.Trim(), migrated, StringComparison.Ordinal);
        short[] before = await LeadAsync(song);
        Assert.InRange(Average(before, 22050), -0.64, -0.48);
        Assert.Equal(before, await LeadAsync(migrated));
        string taken = AmpleMigration.Plan(song, EngineRig.Spec, newSound: _ => true).Text;
        Assert.DoesNotContain(PulseOffset.Parameter, taken, StringComparison.Ordinal);
        Assert.InRange(Average(await LeadAsync(taken), 22050), -0.01, 0.01);
    }

    [Theory]
    [InlineData("  osc 1 { wave pulse }\n", false)]
    [InlineData("  osc 1 { wave pulse  pulse-width 50 % }\n", false)]
    [InlineData("  osc 1 { wave square  pulse-width 22 % }\n", false)]
    [InlineData("  osc 1 { wave pulse  pulse-width 22 % }\n", true)]
    [InlineData("  osc 1 { wave pulse }\n  lfo 1 { shape sine  rate 1 Hz }\n  mod 1 { from lfo1  to osc1.width  amount 40 % }\n", true)]
    public void The_migration_writes_the_word_only_where_there_is_an_offset(string voice, bool writes) =>
        Assert.Equal(writes, AmpleMigration.Plan(Song(voice, ample: 3), EngineRig.Spec).Text.Contains(PulseOffset.Parameter, StringComparison.Ordinal));
}
