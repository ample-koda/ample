using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// Builds of songs whose tempo or meter changes later (TEST-MATRIX-product.md section 11, T-09 to T-14 and T-29). A block is compared with the same block in a song of one
/// tempo where that is the oracle: what has to move is where a bar starts, never how the block sounds.
/// </summary>
[Trait("Category", "Engine")]
public sealed class SongMapBuildTests(ITestOutputHelper output)
{
    internal const int Rate = 44100;

    internal const string TempoAt3 = "tempo 120  tempo 140 at 3";
    internal const string Ramp = "tempo 120  tempo 240 at 1 over 2";
    internal const string MeterAt9 = "tempo 120  meter 4/4  meter 7/8 at 9";

    internal static string Head(string settings) => $"composition \"map\" {{ ample 4  {settings}  master-seed 7 }}\n";

    private static byte[] Data(EngineRig rig, string takeId, string role)
    {
        using Stream s = rig.Bank.OpenData(rig.Bank.GetTake(takeId).Data.First(d => d.Role == role).DataId);
        using MemoryStream ms = new();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    private static short[] Left(byte[] wav)
    {
        (StereoBuffer both, _) = ChannelAudio.Decode(wav);
        return both.Left;
    }

    private static async Task<(EngineRig Rig, BuildReport Report)> BuildAsync(string song, BuildOptions? options = null)
    {
        EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(song);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        return (rig, options is null ? await rig.Engine.BuildAsync(doc) : await rig.Engine.BuildAsync(doc, options));
    }

    // the sound of a block, or null when it does not build
    private static (short[]? Sound, BlockResult Result, string? Warnings) SoundOf(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.First(b => b.Block == block);
        if (result.TakeId is not { } id) return (null, result, null);
        IReadOnlyList<TakeDataRef> data = rig.Bank.GetTake(id).Data;
        TakeDataRef? sound = data.FirstOrDefault(d => d.Role is "audio" or "mix" or "out");
        string? warnings = data.Any(d => d.Role == "warnings") ? Encoding.UTF8.GetString(Data(rig, id, "warnings")) : null;
        return (sound is null ? null : Left(Data(rig, id, sound.Role)), result, warnings);
    }

    [Theory]
    [InlineData(TempoAt3, "volume auto(1:0, 3:-12)", "auto(1:0, 3:-12, 5:-12, 5:0, 7:-12)")]
    [InlineData(TempoAt3, "bend auto(1:0, 2:100)", "auto(1:0, 2:100, 5:100, 5:0, 6:100)")]
    [InlineData("tempo 120  meter 4/4  meter 7/8 at 3", "volume auto(1:0, 3:-12)", "auto(1:0, 3:-12, 5:-12, 5:0, 7:-12)")]
    [InlineData(TempoAt3, "volume auto(1:0, 2s:-12)", "auto(1:0, 2s:-12)")]   // a point in seconds counts in the song when the tempo changes
    public async Task The_curve_of_a_clip_that_begins_again_builds_in_a_song_with_later_tempos_and_meters(string settings, string line, string value)
    {
        (EngineRig rig, BuildReport report) = await BuildAsync(Head(settings) + "midi-clip clip at 1 for 2, 5 for 2 {\n  notes 1:0:1:60:96\n  placements restart\n  " + line + "\n}\n"
            + "synth lead at 1 for 2, 5 for 2 {\n  from clip.notes -> notes\n}\nmaster out {\n  from lead.audio -> audio\n}\n");
        BlockResult clip = report.Blocks.First(b => b.Block == "clip");
        Assert.True(clip.TakeId is not null, clip.Message);
        Assert.Contains("\"" + value + "\"", Encoding.UTF8.GetString(Data(rig, clip.TakeId!, "notes")), StringComparison.Ordinal);
        Assert.True(report.Blocks.First(b => b.Block == "lead").TakeId is not null, report.Blocks.First(b => b.Block == "lead").Message);
    }

    private static long FirstSound(short[] sound) => Array.FindIndex(sound, v => Math.Abs((int)v) > 40);

    private static string OneNote(string type, string settings, int bar, int bars) =>
        Head(settings) + $"midi-clip line at 1 for {bars} {{\n  notes \"{bar}:0:2:69:100\"\n}}\n{type} c at 1 for {bars} {{\n  from line.notes -> notes\n}}\n";

    /// <summary>The instruments that read notes and need no file and no program: found by building them, so a new one is in the test the day it is added.</summary>
    [Theory]
    [Trait("Tracker", "T-09")]
    [InlineData(TempoAt3, 4, 5)]
    [InlineData(MeterAt9, 10, 11)]
    [Trait("Speed", "Slow")]
    public async Task A_note_on_a_bar_line_after_the_change_sounds_where_the_clock_puts_the_bar(string settings, int bar, int bars)
    {
        List<string> wrong = [];
        int proven = 0;
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(Head(settings)));
        string[] types = [.. EngineRig.Spec.Templates.Where(t => t.Value.Inputs.Any(i => i.Name == "notes") && RenderClock.SoundTypes.Contains(t.Key)).Select(t => t.Key)
            .Order(StringComparer.Ordinal)];
        foreach (string type in types)
        {
            AmpleDocument steady = EngineRig.Parse(OneNote(type, "tempo 120", bar, bars));
            if (steady.Diagnostics.Any(d => d.Severity == Severity.Error)) continue;   // it needs more than notes
            using EngineRig plain = await EngineRig.CreateAsync();
            (short[]? was, _, _) = SoundOf(plain, await plain.Engine.BuildAsync(steady, new BuildOptions("bake") { OnlyBlocks = ["c"] }), "c");
            if (was is null || FirstSound(was) < 0) continue;   // a pack or a program that is not here
            (EngineRig rig, BuildReport report) = await BuildAsync(OneNote(type, settings, bar, bars), new BuildOptions("bake") { OnlyBlocks = ["c"] });
            using EngineRig map = rig;
            (short[]? now, BlockResult result, _) = SoundOf(map, report, "c");
            if (now is null)
            {
                wrong.Add($"{type}: {result.Status} {result.Message}");
                continue;
            }

            long offset = FirstSound(was) - (88200L * (bar - 1)), found = FirstSound(now) - clock.BarStart(bar);
            output.WriteLine($"{type}: {offset} frames after the bar at one tempo, {found} with the change");
            // modal starts a note at a block of its module: 16 samples at 32 kHz, 23 frames here
            if (Math.Abs(offset - found) > (type == "modal" ? 23 : 2)) wrong.Add($"{type}: {found} frames after the bar line, {offset} at one tempo");
            proven++;
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(proven >= 8, $"only {proven} instruments were heard");
    }

    // a block of any type with the inputs its template names, from a clip or a tone
    private static string? AnyBlock(string type, TemplateSpec template, string settings)
    {
        StringBuilder text = new(Head(settings));
        text.Append("midi-clip line at 1 for 4 {\n  notes \"1:0:1:69:100 2:0:1:72:100 3:0:1:76:100 4:0:1:79:100\"\n}\n");
        text.Append("synth tone at 1 for 4 {\n  from line.notes -> notes\n}\n");
        text.Append(type).Append(" c at 1 for 4 {\n");
        foreach (PortSpec input in template.Inputs)
        {
            if (input.Type is not ("audio" or "midi"))
            {
                if (input.Required) return null;
                continue;
            }

            text.Append("  from ").Append(input.Type == "audio" ? "tone.audio" : "line.notes").Append(" -> ").Append(PortNames.Public(input, template.Inputs, false)).Append('\n');
        }

        return text.Append("}\n").ToString();
    }

    [Fact]
    [Trait("Tracker", "T-10")]
    [Trait("Speed", "Slow")]
    public async Task A_block_that_builds_at_one_tempo_builds_with_later_tempos_and_meters()
    {
        List<string> wrong = [], skipped = [];
        int proven = 0;
        foreach ((string type, TemplateSpec template) in EngineRig.Spec.Templates.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (template.Inputs is null || AnyBlock(type, template, "tempo 120") is not { } plain)
            {
                skipped.Add(type);
                continue;
            }

            AmpleDocument steady = EngineRig.Parse(plain);
            if (steady.Diagnostics.Any(d => d.Severity == Severity.Error))
            {
                skipped.Add($"{type} ({steady.Diagnostics.First(d => d.Severity == Severity.Error).Message})");
                continue;
            }

            using EngineRig first = await EngineRig.CreateAsync();
            BuildReport? was = null;
            try
            {
                was = await first.Engine.BuildAsync(steady, new BuildOptions("bake") { OnlyBlocks = ["c"] });
            }
            catch (AmpleException)
            {
                // a song in the song without a file: the build refuses it as a whole
            }

            if (was?.Blocks.First(b => b.Block == "c").TakeId is null)
            {
                skipped.Add($"{type} ({was?.Blocks.FirstOrDefault(b => b.Block == "c")?.Message})");   // a file, a pack or a program is missing here
                continue;
            }

            string song = AnyBlock(type, template, "tempo 120  tempo 140 at 2:3  meter 4/4  meter 7/8 at 3")!;
            (EngineRig rig, BuildReport report) = await BuildAsync(song, new BuildOptions("bake") { OnlyBlocks = ["c"] });
            using EngineRig map = rig;
            BlockResult now = report.Blocks.First(b => b.Block == "c");
            if (now.TakeId is null) wrong.Add($"{type}: {now.Message}");
            proven++;
        }

        output.WriteLine($"{proven} types built both ways; not here: {string.Join(", ", skipped)}");
        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
        Assert.True(proven >= 45, $"only {proven} types were built");
    }

    [Fact]
    [Trait("Tracker", "T-10")]
    [Trait("Tracker", "T-30")]
    public void Every_block_with_a_renderer_is_on_one_of_the_two_lists()
    {
        string[] types = [.. BuiltInRenderers.All.Select(r => r.BlockType.Replace(".float", string.Empty, StringComparison.Ordinal)).Distinct().Order(StringComparer.Ordinal)];
        string[] missing = [.. types.Where(t => !RenderClock.NoteTypes.Contains(t) && !RenderClock.SoundTypes.Contains(t))];
        Assert.True(missing.Length == 0, "read these through and put them on a list of RenderClock: " + string.Join(", ", missing));
        Assert.Empty(RenderClock.NoteTypes.Intersect(RenderClock.SoundTypes));
    }

    private const string Band = "midi-clip line at 1 for 12 {\n  notes \"1:0:1:57:100 5:1:1:60:100 8:0:0.5:64:100 9:0:1:57:100 9:3:0.5:60:100 10:0:1:64:100 11:0:0.5:67:100 12:0:1:69:100\"\n}\n"
        + "synth lead at 1 for 12 {\n  from line.notes -> notes\n}\n"
        + "delay echo {\n  sync 1/8\n  feedback 30 %\n  from lead.audio -> audio\n}\n"
        + "mixer mix {\n  from echo.audio -> audio1\n}\n"
        + "master master {\n  from mix.audio -> audio\n  tail off\n}\n";

    [Fact]
    [Trait("Tracker", "T-11")]
    public async Task A_range_of_bars_is_those_bars_of_the_full_build()
    {
        string song = Head(MeterAt9) + Band;
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (EngineRig a, BuildReport whole) = await BuildAsync(song);
        using EngineRig rigA = a;
        (EngineRig b, BuildReport part) = await BuildAsync(song, new BuildOptions("bake", new BarRange(9, 2)));
        using EngineRig rigB = b;
        short[] full = Left(rigA.Master(whole)), range = Left(rigB.Master(part));
        Assert.Equal(705600, clock.BarStart(9));
        Assert.Equal(clock.Frames(9, 2), range.Length);
        Assert.Contains(range, v => v != 0);
        long differ = -1;
        for (int i = 0; i < range.Length && differ < 0; i++) if (range[i] != full[clock.BarStart(9) + i]) differ = i;
        Assert.Equal(-1, differ);
    }

    [Fact]
    [Trait("Tracker", "T-12")]
    public async Task A_curve_reaches_its_points_at_the_frames_of_the_bars()
    {
        // a steady tone through a volume whose curve stands still up to bar 4, falls to silence at bar 5 and stays there; bar 3 is where the tempo changes
        string song = Head(TempoAt3) + "midi-clip line at 1 for 6 {\n"
            + "  notes \"1:0:4:69:100 2:0:4:69:100;tie=1 3:0:4:69:100;tie=1 4:0:4:69:100;tie=1 5:0:4:69:100;tie=1 6:0:4:69:100;tie=1\"\n}\nsynth tone at 1 for 6 {\n  from line.notes -> notes\n}\n"
            + "volume level {\n  gain auto(1:0, 4:0, 5:-60)\n  from tone.audio -> audio\n}\n";
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (EngineRig rig, BuildReport report) = await BuildAsync(song, new BuildOptions("bake") { OnlyBlocks = ["level"] });
        using EngineRig kept = rig;
        (short[]? sound, BlockResult result, _) = SoundOf(kept, report, "level");
        (short[]? dry, _, _) = SoundOf(kept, report, "tone");
        Assert.True(sound is not null && dry is not null, result.Message);
        Assert.Equal(252000, clock.BarStart(4));
        long Peak(short[] x, long from, int frames) => Enumerable.Range(0, frames).Max(i => Math.Abs((int)x[from + i]));
        Assert.Equal(Peak(dry, clock.BarStart(4) - 1000, 990), Peak(sound, clock.BarStart(4) - 1000, 990));   // still full just before bar 4
        Assert.True(Peak(sound, clock.BarStart(4) + 20000, 1000) < Peak(dry, clock.BarStart(4) + 20000, 1000));   // falling inside bar 4
        Assert.True(Peak(sound, clock.BarStart(5) + 10, 2000) <= (Peak(dry, clock.BarStart(5) + 10, 2000) / 900) + 1);   // at its end from bar 5 on
    }

    [Fact]
    [Trait("Tracker", "T-13")]
    public async Task A_synced_delay_echoes_after_an_eighth_of_the_tempo_that_is_heard()
    {
        // a short note in bar 1 (120 bpm: an eighth is 11,025 frames) and one in bar 4 (140 bpm: 9,450 frames); one repeat
        string song = Head(TempoAt3) + "midi-clip line at 1 for 5 {\n  notes \"1:0:0.05:81:100 4:0:0.05:81:100\"\n}\nsynth tone at 1 for 5 {\n  release 1 ms\n  from line.notes -> notes\n}\n"
            + "delay echo {\n  sync 1/8\n  feedback 0 %\n  mix 50 %\n  from tone.audio -> audio\n}\n";
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (EngineRig rig, BuildReport report) = await BuildAsync(song, new BuildOptions("bake") { OnlyBlocks = ["echo"] });
        using EngineRig kept = rig;
        (short[]? sound, BlockResult result, _) = SoundOf(kept, report, "echo");
        Assert.True(sound is not null, result.Message);
        foreach ((int bar, int eighth) in new[] { (1, 11025), (4, 9450) })
        {
            long start = clock.BarStart(bar);
            long quiet = start + (eighth / 2);
            long heard = quiet;
            while (heard < sound.Length && Math.Abs((int)sound[heard]) <= 40) heard++;
            Assert.True(heard > quiet, $"bar {bar}: the note still sounds when its echo is waited for");
            Assert.InRange(heard - start, eighth - 4, eighth + 200);
        }
    }

    [Fact]
    [Trait("Tracker", "T-14")]
    [Trait("Speed", "Slow")]
    public async Task A_bar_of_sixteen_steps_is_cut_in_seven_eighths_and_says_so_once()
    {
        // a hit on step 15 is heard in the bars of 4/4 and not in those of 7/8, which have 14 steps
        string song = Head("tempo 120  meter 4/4  meter 7/8 at 2") + "drums kit at 1 for 4 {\n  pattern \"kick:..............x.\"\n}\n";
        SongClock clock = BuildEngine.SongClockOf(EngineRig.Parse(song));
        (EngineRig rig, BuildReport report) = await BuildAsync(song, new BuildOptions("bake") { OnlyBlocks = ["kit"] });
        using EngineRig kept = rig;
        (short[]? sound, BlockResult result, string? warnings) = SoundOf(kept, report, "kit");
        Assert.True(sound is not null, result.Message);
        Assert.Equal(clock.BarStart(5), sound.Length);
        Assert.InRange(FirstSound(sound), clock.BarStart(1) + (14 * 5512) - 64, clock.BarStart(1) + (14 * 5513) + 2000);
        Assert.All(sound.Skip((int)clock.BarStart(2) + 40000), v => Assert.InRange((int)v, -40, 40));
        Assert.NotNull(warnings);
        Assert.Equal(1, warnings.Split("AMP7133").Length - 1);
    }

    [Theory]
    [Trait("Tracker", "T-29")]
    [InlineData("tempo 120")]
    [InlineData("tempo 133.7  meter 7/8")]
    public async Task An_entry_that_changes_nothing_leaves_the_plans_and_the_sound_as_they_were(string settings)
    {
        // the later entry says what already holds: the clock is constant, so the song has the takes it had without the line
        string again = settings.Contains("meter", StringComparison.Ordinal) ? settings + "  meter 7/8 at 5" : settings + "  tempo 120 at 5";
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport first = await rig.Engine.BuildAsync(EngineRig.Parse(Head(settings) + Band));
        BuildReport second = await rig.Engine.BuildAsync(EngineRig.Parse(Head(again) + Band));
        Assert.DoesNotContain(first.Blocks, b => b.Status == "failed");
        foreach (BlockResult b in second.Blocks)
        {
            string was = first.Blocks.Single(f => f.Block == b.Block).TakeId!;
            Assert.True(b.Status == "cached", $"{b.Block}: {rig.Bank.GetPlan(rig.Bank.GetTake(was).PlanId).CanonicalJson}\n{rig.Bank.GetPlan(rig.Bank.GetTake(b.TakeId!).PlanId).CanonicalJson}");
        }
        Assert.Equal(first.Blocks.Select(b => b.TakeId), second.Blocks.Select(b => b.TakeId));
    }

    [Fact]
    [Trait("Tracker", "T-29")]
    public void The_plan_of_a_song_with_one_tempo_names_no_clock()
    {
        Assert.Equal(string.Empty, BuildEngine.SongClockOf(EngineRig.Parse(Head("tempo 120") + Band)).Identity);
        Assert.NotEqual(string.Empty, BuildEngine.SongClockOf(EngineRig.Parse(Head(TempoAt3) + Band)).Identity);
        Assert.NotEqual(
            BuildEngine.SongClockOf(EngineRig.Parse(Head(TempoAt3) + Band)).Identity, BuildEngine.SongClockOf(EngineRig.Parse(Head(MeterAt9) + Band)).Identity);
    }
}
