using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>The bend that is heard of a note over a bar line, from the notes a midi-clip gives to its instrument (<see cref="TiedBends"/>, <see cref="PitchBend"/>).</summary>
public sealed class TiedBendCurveTests
{
    private const int Beat = 1000;   // samples in a beat

    private static string Song(int version, string notes, string line = "", string meter = "4/4") =>
        $"composition \"m\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  meter {meter}  master-seed 1 }}\n\nmidi-clip clip at 1 for 4 {{\n{line}  notes \"{notes}\"\n}}\n";

    private static async Task<byte[]> Notes(string song, int firstBar = 1, int bars = 4, double beats = 4)
    {
        BlockNode block = AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "clip");
        IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "midi-clip");
        RenderRequest request = new(block, EngineRig.Spec.Templates["midi-clip"], 44100, 88200, firstBar, bars,
            Enumerable.Range(firstBar, bars).ToHashSet(), new Dictionary<string, byte[]>(), 7, Path.GetTempPath())
        { BeatsPerBar = beats };
        IReadOnlyList<RenderOutput> outputs = await renderer.RenderAsync(request, CancellationToken.None);
        return outputs.First(o => o.Role == "notes").Data;
    }

    private static double CentsAt(double[]? curve, double beat) => curve is null ? 0 : curve[(int)(beat * Beat)] * 100;

    [Fact]
    public async Task The_cases_of_both_readings_in_every_meter()
    {
        string file = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", "tied-bends.json");
        foreach (JsonNode? one in JsonNode.Parse(File.ReadAllText(file))!["cases"]!.AsArray())
        {
            double bars = one!["bars"]!.GetValue<double>();
            string meter = bars switch { 3 => "3/4", 3.5 => "7/8", 5 => "5/4", _ => "4/4" };
            string notes = one["notes"]!.GetValue<string>();
            foreach ((string reading, string song) in new[]
            {
                ("joined", Song(4, notes, meter: meter)), ("legacy", Song(3, notes, meter: meter)),
                ("legacy", Song(4, notes, "  bends ample-legacy-v0.3.1\n", meter)),
            })
            {
                double[]? curve = PitchBend.Curve(await Notes(song, beats: bars), 1, (int)(bars * Beat), 48000, 16 * Beat, noteBeats: (decimal)bars);
                foreach (JsonNode? place in one[reading]!.AsArray())
                {
                    double beat = place![0]!.GetValue<double>(), cents = place[1]!.GetValue<double>();
                    Assert.True(Math.Abs(CentsAt(curve, beat) - cents) < 0.001, $"{one["name"]}, {reading}, beat {beat}: {CentsAt(curve, beat)}, not {cents}");
                }
            }
        }
    }

    [Fact]
    public async Task A_range_that_starts_in_the_middle_of_the_note_goes_on_where_the_bend_is()
    {
        byte[] second = await Notes(Song(4, "1:0:4:60:96;bend=200;tie=0 2:0:4:60:96;bend=200;tie=0"), firstBar: 2, bars: 1);
        double[]? curve = PitchBend.Curve(second, 2, 4 * Beat, 48000, 4 * Beat);
        Assert.Equal(100, CentsAt(curve, 0), 3);
        Assert.Equal(150, CentsAt(curve, 2), 3);
    }

    [Fact]
    public async Task A_note_without_a_joined_bend_is_written_as_before()
    {
        string notes = System.Text.Encoding.UTF8.GetString(await Notes(Song(4, "1:0:2:60:96;bend=200 2:0:4:64:96;tie=0 3:0:1:64:96;tie=0")));
        Assert.DoesNotContain(PitchBend.FromKey, notes, StringComparison.Ordinal);
        Assert.DoesNotContain(PitchBend.ToKey, notes, StringComparison.Ordinal);
        Assert.DoesNotContain(PitchBend.MeterKey, notes, StringComparison.Ordinal);   // 4/4: nothing to say
        string three = System.Text.Encoding.UTF8.GetString(await Notes(Song(4, "1:0:2:60:96;bend=200 2:0:1:64:96", meter: "3/4"), beats: 3));
        Assert.Equal(2, three.Split(PitchBend.MeterKey).Length);   // on the bent note, not on the other
    }

    [Fact]
    public void The_migration_keeps_the_old_bend_and_names_the_block()
    {
        const string Tied = "1:2:2:60:96;bend=200;tie=0 2:0:2:60:96;bend=200;tie=0";
        Assert.Contains("bends ample-legacy-v0.3.1", AmpleMigration.Plan(Song(3, Tied), EngineRig.Spec).Text, StringComparison.Ordinal);
        Assert.Contains(SoundChanges.Rows(EngineRig.Parse(Song(3, Tied)), 4), r => r.Change.Key == "TiedBends.JoinsFrom" && r.Hit.Block == "clip" && r.Hit.Certain);
        Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(Song(3, "1:0:1:60:96;bend=200")), 4), r => r.Change.Key == "TiedBends.JoinsFrom");
        string three = Song(3, "1:0:1:60:96;bend=200", meter: "3/4");   // any bend sounds at another place there
        Assert.Contains("bends ample-legacy-v0.3.1", AmpleMigration.Plan(three, EngineRig.Spec).Text, StringComparison.Ordinal);
        Assert.Contains(SoundChanges.Rows(EngineRig.Parse(three), 4), r => r.Change.Key == "TiedBends.JoinsFrom" && r.Hit.Certain && r.Hit.Detail.Contains("not in 4/4", StringComparison.Ordinal));
        Assert.DoesNotContain(SoundChanges.Rows(EngineRig.Parse(Song(3, "1:0:1:60:96", meter: "3/4")), 4), r => r.Change.Key == "TiedBends.JoinsFrom");
    }

    private const string TwoPieces = "1:2:2:60:96;bend=200;tie=0 2:0:2:60:96;bend=200;tie=0";

    private static string Sequence(string row) => $"sequencer 1\nchannel lead notes wave=square\npattern p bars=2\n  lead {row}\nplaylist\n  clip p track=1 at=1 for=2\n";

    private static string SequencerSong(int version, string body) => $"composition \"m\" {{ ample {version}  tempo 120  master-seed 1 }}\n\nsequencer s at 1 for 2 {{\n{body}}}\n";

    private static string Inline(string row) => "  sequence {\n" + string.Concat(Sequence(row).TrimEnd('\n').Split('\n').Select(l => "    " + l + "\n")) + "  }\n";

    // the plan of a block, with every setting that is in the key of its take
    private static async Task<PlanRecord> PlanOf(string song, string block)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        return rig.Bank.GetPlan(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == block).TakeId!).PlanId).Plan;
    }

    [Theory]
    [InlineData(4, TwoPieces, "", true)]
    [InlineData(4, TwoPieces, "  bends ample-legacy-v0.3.1\n", false)]
    [InlineData(3, TwoPieces, "", false)]
    [InlineData(4, "1:2:2:60:96;bend=200 2:0:2:60:96;bend=200", "", false)]
    [InlineData(4, "1:2:2:60:96;tie=0 2:0:2:60:96;tie=0", "", false)]
    [InlineData(4, "1:0:1:60:96", "", false)]
    public async Task The_key_of_a_take_names_a_joined_bend_only_where_there_is_one(int version, string notes, string line, bool named)
    {
        foreach ((string song, string block) in new[] { (Song(version, notes, line), "clip"), (SequencerSong(version, line + Inline(notes)), "s") })
        {
            PlanRecord plan = await PlanOf(song, block);
            JsonObject settings = JsonNode.Parse(plan.SettingsJson)!.AsObject();
            Assert.Equal(named, settings.ContainsKey("bends"));
            settings.Remove("bends");
            Assert.DoesNotContain("bends", settings.ToJsonString(), StringComparison.Ordinal);   // no default and no word
        }
    }

    [Theory]
    [InlineData("1:0:1:60:96;bend=200", "", "3/4", true)]
    [InlineData("1:0:1:60:96;bend=200", "  bends ample-legacy-v0.3.1\n", "3/4", false)]
    [InlineData("1:0:1:60:96;bend=200", "", "4/4", false)]
    [InlineData("1:0:1:60:96", "", "3/4", false)]
    public async Task The_key_of_a_clip_names_a_bend_at_another_place(string notes, string line, string meter, bool named)
    {
        PlanRecord plan = await PlanOf(Song(4, notes, line, meter), "clip");
        Assert.Equal(named, JsonNode.Parse(plan.SettingsJson)!.AsObject().ContainsKey("bends"));
    }

    [Fact]
    public void The_word_of_the_old_reading_changes_no_fingerprint()
    {
        BlockNode plain = EngineRig.Parse(Song(4, "1:0:1:60:96")).Blocks[0], word = EngineRig.Parse(Song(4, "1:0:1:60:96", "  bends ample-legacy-v0.3.1\n")).Blocks[0];
        Assert.Equal(BuildEngine.Fingerprint(plain), BuildEngine.Fingerprint(word));
    }

    [Theory]
    [InlineData(TwoPieces, true, true)]
    [InlineData("1:0:1:60:96;bend=200", false, false)]
    [InlineData("1:0:1:60:96;bend=x", null, true)]
    [InlineData(null, null, true)]
    public void The_migration_reads_the_file_of_a_sequencer_and_keeps_the_old_sound_when_it_cannot(string? row, bool? found, bool word)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-tied-bends-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "sequences"));
        try
        {
            if (row is not null) File.WriteAllText(Path.Combine(root, "sequences", "a.ampleseq"), Sequence(row));
            string song = SequencerSong(3, "  file sequences/a.ampleseq\n");
            AmpleDocument doc = EngineRig.Parse(song);
            Func<BlockNode, SongFacts, bool?> read = SequencerBends.Resolver(root);
            Assert.Equal(found, read(doc.Blocks[0], SongFacts.Of(doc.Project, doc.Blocks)));
            string migrated = AmpleMigration.Plan(song, EngineRig.Spec, sequenceBends: read).Text;
            Assert.Equal(word, migrated.Contains("bends ample-legacy-v0.3.1", StringComparison.Ordinal));
            SoundChangeHit[] rows = [.. SoundChanges.Rows(doc, 4, read).Where(r => r.Change.Key == "TiedBends.JoinsFrom").Select(r => r.Hit)];
            Assert.Equal(word ? 1 : 0, rows.Length);
            Assert.All(rows, r => Assert.Equal(found == true, r.Certain));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_sequence_file_outside_the_project_is_not_read()
    {
        AmpleDocument doc = EngineRig.Parse(SequencerSong(3, "  file ../a.ampleseq\n"));
        Assert.Null(SequencerBends.Resolver(Path.GetTempPath())(doc.Blocks[0], SongFacts.Of(doc.Project, doc.Blocks)));
    }
}
