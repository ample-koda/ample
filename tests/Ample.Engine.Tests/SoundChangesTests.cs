using System.Reflection;
using System.Text.RegularExpressions;
using Ample.Audio.Engine;
using Ample.Engine.Engine;
using Ample.Language;
using Ample.Storage.Takes;

namespace Ample.Core.Tests;

/// <summary>
/// Every version step declares its sound changes (owner, 2026-12-19): <see cref="SoundChanges.All"/> has an entry for every version constant
/// (<c>...From = N</c>), every legacy word (<c>ample-legacy-v...</c>) and every version step, and a rule that changes the sound of a migrated song
/// finds its blocks. The ample 4 rule (float by type) is checked against the build: a block is listed exactly when its take changes.
/// </summary>
public sealed partial class SoundChangesTests
{
    private static readonly Assembly[] Sources = [typeof(AmpleVersions).Assembly, typeof(SoundChanges).Assembly, typeof(BuildEngine).Assembly];

    // a const int that names the version a rule starts at (AmpleVersions.FloatByTypeFrom, Statements.BraceEndsFrom); larger values are no versions
    private static IEnumerable<(string Key, object Value)> VersionConstants() =>
        Sources.SelectMany(a => a.GetTypes()).SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly)
            .Where(f => f.IsLiteral && !f.IsInitOnly)
            .Select(f => (Key: $"{t.Name}.{f.Name}", Value: f.GetRawConstantValue()!, Field: f))
            .Where(c => (c.Value is int v && c.Field.Name.EndsWith("From", StringComparison.Ordinal) && v is >= 2 and <= 99)
                || (c.Value is string s && LegacyWord().IsMatch(s)))
            .Select(c => (c.Key, c.Value)));

    [GeneratedRegex(@"^ample-legacy-v\d")]
    private static partial Regex LegacyWord();

    [Fact]
    public void Every_version_constant_and_legacy_word_has_a_declared_sound_change()
    {
        List<(string Key, object Value)> constants = [.. VersionConstants()];
        Assert.Contains(constants, c => c.Key == "AmpleVersions.FloatByTypeFrom");   // the scan sees the constants it guards
        Assert.Contains(constants, c => c.Key == "LlamaLimit.Legacy");
        HashSet<string> declared = [.. SoundChanges.All.Select(c => c.Key)];
        Dictionary<string, object> values = constants.GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Value);
        foreach ((string repeat, string of) in SoundChanges.Repeats)
        {
            Assert.True(declared.Contains(of), $"{repeat} repeats {of}, which has no entry");
            Assert.True(values.TryGetValue(repeat, out object? a) && values.TryGetValue(of, out object? b) && Equals(a, b), $"{repeat} does not hold the value of {of}");
        }

        string[] missing = [.. constants.Select(c => c.Key).Where(k => !declared.Contains(k) && !SoundChanges.Repeats.ContainsKey(k)).Distinct()];
        Assert.True(missing.Length == 0,
            "No sound change declared for: " + string.Join(", ", missing) + ". Add an entry to SoundChanges.All (SoundChangeKind.None when nothing sounds different).");
    }

    [Fact]
    public void Every_entry_names_a_constant_and_its_version()
    {
        Dictionary<string, object> constants = VersionConstants().GroupBy(c => c.Key).ToDictionary(g => g.Key, g => g.First().Value);
        Assert.Equal(SoundChanges.All.Count, SoundChanges.All.Select(c => c.Key).Distinct().Count());
        foreach (SoundChange change in SoundChanges.All)
        {
            Assert.True(constants.TryGetValue(change.Key, out object? value), $"{change.Key} is no version constant or legacy word");
            if (value is int version) Assert.Equal(version, change.Version);
            Assert.InRange(change.Version, 2, AmpleVersions.FloatByTypeFrom);
            Assert.False(string.IsNullOrWhiteSpace(change.What), change.Key);
            Assert.False(string.IsNullOrWhiteSpace(change.Why), change.Key);
        }
    }

    [Fact]
    public void Every_version_and_every_step_has_entries_and_a_change_finds_its_blocks()
    {
        int newest = Math.Max(AmpleVersions.Current, SoundChanges.All.Max(c => c.Version));
        for (int version = 2; version <= newest; version++)
        {
            Assert.True(SoundChanges.All.Any(c => c.Version == version), $"ample {version} declares no sound change (an entry with SoundChangeKind.None says it has none)");
        }

        foreach (UpgradeStep step in AmpleVersions.Steps)
        {
            Assert.True(SoundChanges.All.Any(c => c.Version == step.From + 1), $"the step from ample {step.From} declares no sound change");
        }

        foreach (SoundChange change in SoundChanges.All.Where(c => c.Kind is SoundChangeKind.Changes or SoundChangeKind.Choice && c.Version >= SoundChanges.ReportedSince))
        {
            Assert.True(change.Find is not null, $"{change.Key} changes the sound but finds no blocks");
            Assert.False(string.IsNullOrWhiteSpace(change.Headline), $"{change.Key} changes the sound but has no short line for the dialog");
        }
    }

    [Theory]
    [InlineData(3, "c4:4 | d4:4", true)]
    [InlineData(4, "c4:4 | d4:4", false)]   // read as a bar line already
    [InlineData(3, "c4:4 r d4:4", false)]
    [InlineData(3, "c4:4|d4:4", false)]     // not a lone |: the error AMP1158, no change of sound
    public void A_clip_with_a_lone_bar_line_is_listed_as_a_choice(int ample, string melody, bool listed)
    {
        AmpleDocument song = EngineRig.Parse($"composition \"m\" {{ ample {ample}  tempo 120  master-seed 1 }}\n\nmidi-clip tune at 1 for 2 {{\n  melody \"{melody}\"\n}}\n");
        SoundChangeHit[] hits = [.. SoundChanges.Rows(song, 4).Where(r => r.Change.Key == "AmpleVersions.BarLineFrom").Select(r => r.Hit)];
        Assert.Equal(listed ? ["tune"] : [], hits.Select(h => h.Block).ToArray());
        Assert.All(hits, h => Assert.True(h.Certain));
    }

    [Theory]
    [InlineData("6/8", "place(src.notes, 4bars)", true)]
    [InlineData("3/4", "src.notes |> place(4bars)", true)]
    [InlineData("4/4", "place(src.notes, 4bars)", false)]   // a bar is four beats in both versions
    [InlineData("6/8", "src.notes |> shift(2 * 2bars)", true)]   // no helper, but the language works the sum out
    [InlineData("6/8", "place(src.notes, 4beats)", true)]   // the span of what the language works out is in whole bars
    [InlineData("6/8", "src.notes |> shift(4bars)", false)]   // no helper: it used the meter already
    public void A_clip_that_calls_a_helper_may_move_in_a_song_that_is_not_in_4_4(string meter, string notes, bool listed)
    {
        AmpleDocument song = EngineRig.Parse($"composition \"m\" {{ ample 3  tempo 120  meter {meter}  master-seed 1 }}\n\n"
            + "helper place(Notes part, Duration at) -> Notes {\n  part |> shift(at)\n}\n\n"
            + $"midi-clip src {{\n  notes 1:0:1:60:100\n  bars 1\n}}\n\nmidi-clip c {{\n  notes {notes}\n  bars 8\n}}\n");
        SoundChangeHit[] hits = [.. SoundChanges.Rows(song, 4).Where(r => r.Change.Key == "AmpleVersions.HelperBarsMeterFrom").Select(r => r.Hit)];
        Assert.Equal(listed ? ["c"] : [], hits.Select(h => h.Block).ToArray());
        Assert.All(hits, h => Assert.False(h.Certain));
    }

    // the effect after a mixer whose take is 16 bit or float, read as ample 3
    private static AmpleDocument Song(string effect, string settings, string sourceTakes) =>
        EngineRig.Parse("composition \"migrate\" { ample 3  tempo 120  master-seed 7 }\n"
            + "midi-clip low at 1 for 2 {\n  notes 1:0:1:48:110 2:0:2:43:120\n}\n"
            + "synth left {\n  wave saw\n  from low.notes -> notes\n}\n"
            + $"mixer duo {{\n  inputs 1\n  {sourceTakes}\n  from left.audio -> audio1\n}}\n"
            + $"{effect} fx {{\n  {settings}\n  from duo.audio -> audio\n}}\n"
            + "master final {\n  from fx.audio -> audio\n}\n");

    // listed: the block gets a row; certain: the row says it will change (the take changes); a row that is not certain says it may change
    public static TheoryData<string, string, bool, bool> Cases() => new()
    {
        { "eq", "low 6", true, true },
        { "eq", "low 6\n  enabled off", false, false },   // hands on its input as it is
        { "bitcrusher", "bits 10", true, true },
        { "filter", "cutoff 900 Hz\n  resonance 40 %", true, true },
        { "filter", "cutoff 900 Hz", false, false },   // a plain filter is float by type in ample 3 already
        { "deesser", "threshold -40 dB", true, true },
        { "width", "width 150", true, false },   // the input of these songs is mono: width hands it on as it is
        { "gate", "threshold -40 dB", false, false },   // float by type in ample 3 already
        { "stretch", "speed auto(1:1, 2:1.5)", true, true },   // the speed curve takes the float path from ample 4
        { "stretch", "speed 1.5", false, false },   // a fixed speed takes no special path
        { "pitch", "semitones auto(1:0, 2:5)", true, true },
        { "pitch", "method repsycho\n  semitones -3", true, true },   // repsycho only lowers
        { "pitch", "semitones 3", false, false },
        { "stretch", "speed auto(1:1, 2:1.5)\n  enabled off", false, false },
    };

    [Theory]
    [MemberData(nameof(Cases))]
    public void A_block_after_a_16_bit_input_will_change_and_after_a_float_input_it_does_not(string effect, string settings, bool listed, bool certain)
    {
        List<(SoundChange Change, SoundChangeHit Hit)> rows = FloatRows(Song(effect, settings, "takes 16"));
        Assert.Equal(listed ? 1 : 0, rows.Count);
        if (listed)
        {
            Assert.Equal("fx", rows[0].Hit.Block);
            Assert.Equal(certain, rows[0].Hit.Certain);
            Assert.Equal("AmpleVersions.FloatByTypeFrom", rows[0].Change.Key);
            Assert.Contains("duo", rows[0].Hit.Detail, StringComparison.Ordinal);
        }

        Assert.Empty(FloatRows(Song(effect, settings, string.Empty)));
    }

    // the rows of the float takes: ample 4 changes more than those
    private static List<(SoundChange Change, SoundChangeHit Hit)> FloatRows(AmpleDocument doc) =>
        [.. SoundChanges.Rows(doc, AmpleVersions.FloatByTypeFrom).Where(r => r.Change.Key == "AmpleVersions.FloatByTypeFrom")];

    [Fact]
    public void Nothing_is_listed_for_a_song_that_is_already_ample_4_or_a_16_bit_song()
    {
        AmpleDocument doc = Song("eq", "low 6", "takes 16");
        Assert.Empty(FloatRows(doc.WithProject(doc.Project! with { Ample = AmpleVersions.FloatByTypeFrom })));
        Assert.Empty(SoundChanges.Rows(doc, AmpleVersions.FloatAllFrom));   // a migration to ample 3 does not reach the rule
        string text = "composition \"all 16\" { ample 3  takes 16  tempo 120 }\n"
            + "synth s {\n  wave saw\n}\n"
            + "eq fx {\n  low 6\n  from s.audio -> audio\n}\n"
            + "master final {\n  from fx.audio -> audio\n}\n";
        Assert.Empty(FloatRows(EngineRig.Parse(text)));   // takes 16 for the song: the eq stays 16 bit
    }

    [Fact]
    public void A_chain_of_guarded_effects_is_followed_and_an_input_from_outside_may_change()
    {
        string text = "composition \"chain\" { ample 3  tempo 120 }\n"
            + "synth s {\n  wave saw\n  takes 16\n}\n"
            + "width w {\n  width 150\n  from s.audio -> audio\n}\n"
            + "eq fx {\n  low 6\n  from w.audio -> audio\n}\n"
            + "eq loose {\n  low 3\n}\n"
            + "master final {\n  from fx.audio -> audio\n}\n";
        List<(SoundChange Change, SoundChangeHit Hit)> rows = FloatRows(EngineRig.Parse(text));
        Assert.Equal(["w", "fx", "loose"], rows.Select(r => r.Hit.Block));
        Assert.Equal(6, rows[0].Hit.Line);   // counted from 1, as the editor shows it
        Assert.False(rows[0].Hit.Certain);   // a width: only a stereo input changes
        Assert.True(rows[1].Hit.Certain);   // its input is a 16-bit width, whose input is the 16-bit synth
        Assert.False(rows[2].Hit.Certain);   // no input to follow
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Speed", "Slow")]
    public async Task A_block_is_listed_exactly_when_its_take_changes_from_ample_3_to_ample_4(string effect, string settings, bool listed, bool certain)
    {
        AmpleDocument old = Song(effect, settings, "takes 16");
        AmpleDocument migrated = old.WithProject(old.Project! with { Ample = AmpleVersions.FloatByTypeFrom });
        bool before;
        bool after;
        using (EngineRig rig = await EngineRig.CreateAsync()) before = FloatTake.Is(TakeBytes(rig, await rig.Engine.BuildAsync(old), "fx"));

        // a rig of its own: the version is set on the parsed song, not in its text, so a shared take bank would hand back the take of ample 3
        using (EngineRig rig = await EngineRig.CreateAsync()) after = FloatTake.Is(TakeBytes(rig, await rig.Engine.BuildAsync(migrated), "fx"));
        Assert.Equal(certain, before != after);   // a will-change row is a take that changes, and a take that changes has one
        List<(SoundChange Change, SoundChangeHit Hit)> rows = FloatRows(old);
        Assert.Equal(listed, rows.Count == 1);
        Assert.Equal(certain, rows.Any(r => r.Hit.Certain));
    }

    // one block that plays a set, read as ample 3
    private static List<(SoundChange Change, SoundChangeHit Hit)> SetRows(string type, string set, string? tuning) =>
        SoundChanges.Rows(EngineRig.Parse("composition \"pizz\" { ample 3  tempo 120 }\n"
            + "midi-clip line at 1 for 1 {\n  notes 1:0:1:67:100\n}\n"
            + $"{type} plucked {{\n  set {set}\n" + (tuning is null ? string.Empty : $"  tuning {tuning}\n") + "  from line.notes -> notes\n}\n"
            + "master final {\n  from plucked.audio -> audio\n}\n"), AmpleVersions.PizzicatoOctaveFrom)
            .Where(r => r.Change.Key == "AmpleVersions.PizzicatoOctaveFrom").ToList();

    [Theory]
    [InlineData("bass", "pack:free/vsco-2-ce/violin-pizzicato", null, true, true)]
    [InlineData("guitar", "\"pack:free/vsco-2-ce/violin-pizzicato\"", "exact", true, true)]
    [InlineData("piano", "pack:free/vsco-2-ce/violin-pizzicato", "ample-legacy-v0.3.0", false, false)]   // keeps the table of ample 3
    [InlineData("piano", "pack:free/vsco-2-ce/violin-pizzicato", "ample-legacy-v0.2.2", false, false)]   // no shift at all
    [InlineData("bass", "pack:free/growlybass/sustain", null, false, false)]   // shifted since ample 3 already
    [InlineData("bass", "samples/pizz", null, true, false)]   // a project folder may be a copy
    [InlineData("bass", "samples/pizz", "ample-legacy-v0.3.0", false, false)]   // a copy keeps the old table too
    public void A_set_shifted_from_ample_4_is_listed_unless_its_tuning_keeps_the_old_table(string type, string set, string? tuning, bool listed, bool certain)
    {
        List<(SoundChange Change, SoundChangeHit Hit)> rows = SetRows(type, set, tuning);
        Assert.Equal(listed ? 1 : 0, rows.Count);
        if (listed)
        {
            Assert.Equal("plucked", rows[0].Hit.Block);
            Assert.Equal(5, rows[0].Hit.Line);
            Assert.Equal(certain, rows[0].Hit.Certain);
        }
    }

    private static byte[] TakeBytes(EngineRig rig, BuildReport report, string block)
    {
        BlockResult result = report.Blocks.Single(b => b.Block == block);
        TakeRecord take = rig.Bank.GetTake(result.TakeId!);
        using Stream data = rig.Bank.OpenData(take.Data.First(d => d.Role is "mix" or "audio" or "out" or "master").DataId);
        using MemoryStream ms = new();
        data.CopyTo(ms);
        return ms.ToArray();
    }
}
