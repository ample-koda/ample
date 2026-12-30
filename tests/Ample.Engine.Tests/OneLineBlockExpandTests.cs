using Ample.Engine.Modules;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>What the engine does with the text of a song whose blocks stand on one line: modules, delay compensation and the numbers of a tracker block.</summary>
[Trait("Category", "Modules")]
public sealed class OneLineBlockExpandTests : IDisposable
{
    private const string Module = "module groove version 1.0\nample 1\nparam level -6\ninput chords\noutput audio s.audio\n\nsynth s { gain $level dB; from in.chords -> notes }\n";
    private const string Song = "composition \"p\" { ample 1  tempo 120  master-seed 1 }\nsettings { audio.latencyCompensation on }\nmidi-clip a at 1 for 1 { notes 1:0:1:60:100 }\n"
        + "use groove@1.0 as intro { level -3; from a.notes -> chords }\nsynth s2 at 1 for 1 { from a.notes -> notes }\n"
        + "limiter lim at 1 for 1 { from intro.audio -> audio }\nmixer mix { inputs 4; from lim.audio -> audio1; from s2.audio -> audio2 }\nmaster out { from mix.audio -> audio }\n";

    private readonly string folder = Directory.CreateTempSubdirectory("ample-one-line-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    [Fact]
    public void Modules_and_delay_compensation_give_the_blocks_of_the_song_over_several_lines()
    {
        Directory.CreateDirectory(Path.Combine(folder, "modules"));
        File.WriteAllText(Path.Combine(folder, "modules", "groove.module"), Module);
        using ModuleService service = new(folder, (Ample.Storage.Library.Library?)null);
        SpecData spec = EngineRig.Spec.WithLatency("limiter", 5);
        AmpleDocument one = service.ParseExpanded(Song, spec), lines = service.ParseExpanded(SpreadText.Of(Song)!.Text, spec);
        Assert.Equal([], one.Diagnostics.Where(d => d.Severity == Severity.Error).Select(d => $"{d.Line}: {d.Code} {d.Message}"));
        Assert.Contains(one.Blocks, b => b.Name == "mix__lat_in2");
        Assert.Contains(one.Blocks, b => b.Name == "intro/s");
        Assert.Equal(lines.Blocks.Select(Written), one.Blocks.Select(Written));
        ExpandedSong expanded = service.Expand(Song, spec);
        Assert.Equal(expanded.Text.Split('\n').Length, expanded.LineOrigin.Count);
        Assert.All(expanded.LineOrigin, line => Assert.InRange(line, -1, Song.Split('\n').Length - 1));
    }

    private static string Written(BlockNode b) =>
        $"{b.Type} {b.Name} {string.Join(',', b.Parts.Select(p => $"{p.At}+{p.Length}"))} {string.Join(';', b.Parameters.Select(p => p.Name + "=" + p.Value))} "
        + string.Join(';', b.Froms.Select(f => $"{f.Block}.{f.Output}->{f.Input}"));

    [Fact]
    public void The_settings_of_a_tracker_block_follow_its_numbers_in_their_place()
    {
        const string song = "tracker t at 1 for 4 { file \"a.mod\"; mute 2  solo 3 }\nsynth z { release 200 ms }\n";
        TrackerNewNumbers numbers = new(n => n + 1, n => n, n => n, n => n)
        {
            ChannelName = Same,
            InstrumentName = Same,
            SequenceName = Same,
            Moves = true,
        };
        string lines = SpreadText.Of(song)!.Text, made = Applied(song, numbers);
        Assert.NotEqual(song, made);
        Assert.Single(made.Split('\n'), l => l.StartsWith("tracker", StringComparison.Ordinal) && l.EndsWith('}'));
        Assert.Equal(Applied(lines, numbers), SpreadText.Of(made)!.Text);
    }

    private static bool Same(string name, out string? written)
    {
        written = null;
        return false;
    }

    private static string Applied(string song, TrackerNewNumbers numbers) => TrackerBlockFollow.Patches(song, 0, numbers)
        .OrderByDescending(p => p.Start).Aggregate(song, (text, p) => text[..p.Start] + p.Replacement + text[(p.Start + p.Length)..]);
}
