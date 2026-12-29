using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>What goes out: a module after its losses are accepted, a text with its samples, and the sound with its parts.</summary>
public sealed class TrackerExportTests
{
    public static TheoryData<string, string> Targets => new()
    {
        { "tiny", "mod" }, { "tiny", "s3m" }, { "tiny", "xm" }, { "tiny", "it" }, { "tiny", "mptm" }, { "nna", "it" }, { "nna", "mptm" }, { "two", "it" },
    };

    [Theory, Trait("Tracker", "I-03")]
    [MemberData(nameof(Targets))]
    public void A_text_that_is_written_and_read_again_differs_only_in_what_was_said(string name, string target)
    {
        TrackerLoaded loaded = TrackerSongs.Load(name);
        TrackerExportPlan plan = TrackerExporter.Plan(loaded, name, target, 1, CancellationToken.None);
        Assert.Empty(plan.Refusals);
        byte[] bytes = Assert.Single(TrackerExporter.Write(loaded, plan, plan.PlanId, 1, CancellationToken.None)).Bytes;
        TrackerModule again = TrackerFormats.Read(bytes, TrackerLimits.Default, CancellationToken.None).Module!;
        Assert.Equal(target, again.Profile.Format.ToString().ToLowerInvariant());
        // test-pattern-ok: a format that loses sound cannot sound the same; the file, its format and the losses are asserted above and in the core
        if (plan.Losses.Any(l => l.ChangesSound)) return;   // what is lost is in the list; the list itself is tested with the core
        TrackerPlan before = TrackerPlayer.Prepare(loaded.Module, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None);
        TrackerPlan after = TrackerPlayer.Prepare(again, new TrackerPlayOptions(), TrackerLimits.Default, CancellationToken.None);
        Assert.Equal(before.LengthFrames, after.LengthFrames);
        Assert.Equal(
            TrackerNotes.Events(before, CancellationToken.None).Select(e => (e.Frame, e.Channel, e.Pitch)),
            TrackerNotes.Events(after, CancellationToken.None).Select(e => (e.Frame, e.Channel, e.Pitch)));
    }

    [Fact, Trait("Tracker", "I-04")]
    public void An_accepted_list_of_losses_counts_for_the_music_it_was_made_of()
    {
        TrackerLoaded loaded = TrackerSongs.Load("nna");
        TrackerExportPlan plan = TrackerExporter.Plan(loaded, "nna", "mod", 1, CancellationToken.None);
        Assert.NotEmpty(plan.Losses);
        AmpleException asked = Assert.Throws<AmpleException>(() => TrackerExporter.Write(loaded, plan, null, 1, CancellationToken.None));
        Assert.Contains("AMP7122", asked.Message, StringComparison.Ordinal);

        TrackerPattern pattern = loaded.Module.Patterns[0];
        TrackerCell cell = pattern.Cells[0] with { Note = (byte)(pattern.Cells[0].Note == 61 ? 62 : 61) };
        TrackerLoaded changed = loaded with { Module = loaded.Module with { Patterns = loaded.Module.Patterns.SetItem(0, pattern with { Cells = pattern.Cells.SetItem(0, cell) }) } };
        TrackerExportPlan now = TrackerExporter.Plan(changed, "nna", "mod", 1, CancellationToken.None);
        Assert.NotEqual(plan.PlanId, now.PlanId);
        AmpleException stale = Assert.Throws<AmpleException>(() => TrackerExporter.Write(changed, now, plan.PlanId, 1, CancellationToken.None));
        Assert.Contains("AMP7122", stale.Message, StringComparison.Ordinal);
    }

    [Fact, Trait("Tracker", "I-04")]
    public void An_accepted_list_of_losses_counts_for_the_song_it_was_made_of()
    {
        string root = Directory.CreateTempSubdirectory("ample-tracker-two-").FullName;
        try
        {
            TrackerSongs.CopyTo(root);
            File.WriteAllText(Path.Combine(root, "trackers", "both.ampletracker"), TrackerSongs.TwoThatLoseTheSame);
            TrackerLoadResult read = TrackerFiles.TryLoadFile(BuildFiles.Of(root, null), "trackers/both.ampletracker", null, TrackerLimits.Default, CancellationToken.None);
            TrackerLoaded loaded = read.Loaded ?? throw new InvalidOperationException(read.Message);
            TrackerExportPlan first = TrackerExporter.Plan(loaded, "both", "mod", 1, CancellationToken.None);
            TrackerExportPlan second = TrackerExporter.Plan(loaded, "both", "mod", 2, CancellationToken.None);
            Assert.Equal(first.Losses.Select(l => l.What), second.Losses.Select(l => l.What));
            AmpleException other = Assert.Throws<AmpleException>(() => TrackerExporter.Write(loaded, second, first.PlanId, 2, CancellationToken.None));
            Assert.Contains("AMP7122", other.Message, StringComparison.Ordinal);
            // the plan of one song with the number of the other
            Assert.Throws<AmpleException>(() => TrackerExporter.Write(loaded, first, first.PlanId, 2, CancellationToken.None));
            Assert.Single(TrackerExporter.Write(loaded, second, second.PlanId, 2, CancellationToken.None));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact, Trait("Tracker", "I-03")]
    public async Task The_text_of_a_module_goes_out_with_its_samples_and_reads_the_same()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync();
        TrackerLoaded loaded = TrackerSongs.Load("nna");
        TrackerExportPlan plan = TrackerExporter.Plan(loaded, "out", "ampletracker", 1, CancellationToken.None);
        IReadOnlyList<(string Path, byte[] Bytes)> files = TrackerExporter.Write(loaded, plan, null, 1, CancellationToken.None);
        Assert.Equal("out.ampletracker", files[0].Path);
        Assert.Null(TrackerNewFiles.Write(rig.Root, files));
        TrackerModule again = TrackerFiles.TryLoadFile(BuildFiles.Of(rig.Root, null), files[0].Path, null, TrackerLimits.Default, CancellationToken.None).Loaded!.Module;
        Assert.Equal(loaded.Module.Patterns.Select(p => (p.Rows, p.Channels, p.Name)), again.Patterns.Select(p => (p.Rows, p.Channels, p.Name)));
        Assert.Equal(loaded.Module.Patterns.SelectMany(p => p.Cells), again.Patterns.SelectMany(p => p.Cells));
        Assert.Equal(loaded.Module.Samples.Length, again.Samples.Length);
        Assert.Equal(loaded.Module.Samples.Select(s => Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.Data.Span)))),
            again.Samples.Select(s => Convert.ToHexString(SHA256.HashData(System.Runtime.InteropServices.MemoryMarshal.AsBytes(s.Data.Span)))));
    }

    [Fact, Trait("Tracker", "I-03")]
    public async Task The_sound_is_the_exact_length_of_the_music_and_its_parts_add_up_to_the_mix()
    {
        using TrackerRig rig = await TrackerRig.CreateAsync("tiny");
        BuildFiles files = BuildFiles.Of(rig.Root, null);
        BlockNode block = TrackerRig.Parse(TrackerRig.Song("tiny")).Blocks.First(b => b.Type == "tracker");
        BlockClock clock = TrackerAudio.ClockOf(block, 44_100);
        Dictionary<string, MemoryStream> made = [];
        Stream Open(string name) => made[name] = new MemoryStream();
        TrackerAudioResult mix = TrackerAudio.Write(files, block, clock, new TrackerAudioOptions(), Open, null, CancellationToken.None);
        Assert.Equal(TrackerSongs.Bar, mix.Frames);
        Assert.Equal(TrackerSongs.Bar, TrackerAudio.Length(files, block, clock, CancellationToken.None));
        float[] whole = TrackerRig.Interleaved(made[Assert.Single(mix.Names)].ToArray());
        made.Clear();

        List<double> seen = [];
        TrackerAudioResult parts = TrackerAudio.Write(files, block, clock, new TrackerAudioOptions(TrackerStems.Channels), Open, seen.Add, CancellationToken.None);
        Assert.Equal(made.Keys.Order(StringComparer.Ordinal), parts.Names.Order(StringComparer.Ordinal));
        double[] sum = new double[whole.Length];
        foreach (string name in parts.Names)
        {
            float[] part = TrackerRig.Interleaved(made[name].ToArray());
            Assert.Equal(whole.Length, part.Length);
            for (int i = 0; i < sum.Length; i++) sum[i] += part[i];
        }

        for (int i = 0; i < sum.Length; i++) Assert.InRange(sum[i] - whole[i], -1e-5, 1e-5);
        Assert.Equal(seen.Order(), seen);
        Assert.Equal(1, seen[^1], 6);
        Assert.Throws<OperationCanceledException>(() => TrackerAudio.Write(files, block, clock, new TrackerAudioOptions(), Open, null, new CancellationToken(true)));
    }

    [Fact, Trait("Matrix", "KM-02")]
    public void Nothing_a_parameter_alone_a_command_with_zero_and_volume_zero_are_four_things()
    {
        const string text = "tracker 1\nformat s3m\npattern 0 rows 64 {\n0 1 C-4 01 ... ...\n1 1 ... .. ... .05\n2 1 ... .. ... G00\n3 1 ... .. v00 ...\n}\n";
        TrackerModule module = TrackerText.Parse(text, _ => null, TrackerLimits.Default, CancellationToken.None).Module!;
        TrackerCell[] cells = Column(module);
        Assert.Equal(new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.None, 5), cells[1]);
        Assert.Equal(new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.TonePortamento, 0), cells[2]);
        Assert.Equal(new TrackerCell(0, 0, VolumeCommand.Volume, 0, TrackerEffect.None, 0), cells[3]);
        Assert.True(cells[4].IsEmpty);
        Assert.Equal(4, cells[1..].Distinct().Count());
        TrackerModule again = TrackerText.Parse(TrackerImport.ToText(module, "sounds", CancellationToken.None).Text, _ => null, TrackerLimits.Default, CancellationToken.None).Module!;
        Assert.Equal(cells, Column(again));
        TrackerWriteOptions options = new(TrackerFormat.S3m);
        byte[] file = TrackerFormats.Write(module, options, TrackerFormats.PlanWrite(module, options, CancellationToken.None).PlanId, CancellationToken.None);
        Assert.Equal(cells, Column(TrackerFormats.Read(file, TrackerLimits.Default, CancellationToken.None).Module!));

        // the first five rows of channel 1
        static TrackerCell[] Column(TrackerModule m) => [.. Enumerable.Range(0, 5).Select(row => m.Patterns[0].Cells[row * m.Patterns[0].Channels])];
    }
}
