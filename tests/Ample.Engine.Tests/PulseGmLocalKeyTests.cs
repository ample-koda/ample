using Ample.Core.Tests.Instruments;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Pulse phase 4 (T4): the SoundFont instrument <c>gm</c> has local segment keys. Its voices are rebuilt from the notes, but the level of the take is measured over the
/// whole take, so a bar's key is the identity of the whole take (notes, values, font), and what is made from the key is compared with a fresh Build.
/// </summary>
public sealed class PulseGmLocalKeyTests(ITestOutputHelper output)
{
    private const int Bars = 8;

    private static string Song(string chords, string extra = "  program 5\n") => P.Header()
        + $"midi-clip chords at 1 for {Bars} {{\n  chords {chords}\n}}\n"
        + $"gm lead at 1 for {Bars} {{\n  file \"font.sf2\"\n{extra}  from chords.notes -> notes\n}}\n";

    private const string Chords = "Am F C G Am F C G";

    // the rig (and so the project folder, which is part of a key) is shared by the variants of a test: only what the test changes may change a key
    private sealed record Made(EngineRig Rig, AmpleDocument Doc, Dictionary<string, byte[]> Notes, short[][] Take) : IDisposable
    {
        public void Dispose()
        {
            if (Owns) Rig.Dispose();
        }

        public bool Owns { get; init; }

        public Planner Planner(Start mode = Start.Sequential, StateLedger? ledger = null) =>
            ledger is null
                ? new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, mode) { ProjectRoot = Rig.ProjectRoot }
                : new Planner(EngineRig.Spec, Doc, Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger) { ProjectRoot = Rig.ProjectRoot };
    }

    private static async Task<Made> Build(string song, byte[]? font = null, EngineRig? shared = null)
    {
        EngineRig rig = shared ?? await EngineRig.CreateAsync();
        if (!File.Exists(Path.Combine(rig.ProjectRoot, "font.sf2")) || font is not null) await File.WriteAllBytesAsync(Path.Combine(rig.ProjectRoot, "font.sf2"), font ?? Sf2Songs.Rich());
        AmpleDocument doc = EngineRig.Parse(song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Assert.True(report.Blocks.All(b => b.Status != "failed"), string.Join("; ", report.Blocks.Where(b => b.Status == "failed").Select(b => b.Block + ": " + b.Message)));
        return new Made(rig, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") }, P.Take(rig, report, "lead"))
        {
            Owns = shared is null,
        };
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_twin_of_a_gm_block_through_the_planner_is_Builds_take_whole_and_from_the_middle()
    {
        using Made m = await Build(Song(Chords));
        long length = (long)Bars * P.Bar;
        Assert.Contains(m.Take[0], s => s != 0);
        Assert.Equal(0, P.Differ(m.Planner().Range("lead", 0, length), m.Take, 0, length));
        foreach (long a in new long[] { P.Bar + 12345, (3L * P.Bar) + 7, (6L * P.Bar) + 1 })
        {
            Assert.Equal(0, P.Differ(m.Planner(Start.Reconstruct).Range("lead", a, a + P.Bar), m.Take, a, a + P.Bar));
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_planner_with_a_ledger_serves_every_bar_of_a_gm_block_as_Build_made_it()
    {
        using Made m = await Build(Song(Chords));
        StateLedger ledger = new();
        int differ = 0;
        foreach (int bar in new[] { 5, 2, 7, 0, 3, 6, 1, 4 })
        {
            long a = ((long)bar * P.Bar) + 11, b = a + (P.Bar / 2) + 3;
            differ += P.Differ(m.Planner(ledger: ledger).Range("lead", a, b), m.Take, a, b);
        }

        output.WriteLine($"{differ} samples differ across the bars through one ledger");
        Assert.Equal(0, differ);
    }

    [Theory]
    [InlineData("chord", "Am F C G Am F C G", "Am F C G Am F C E")]
    [InlineData("first chord", "Am F C G Am F C G", "Dm F C G Am F C G")]
    [Trait("Speed", "Slow")]
    public async Task A_note_anywhere_changes_every_key_because_the_level_belongs_to_the_whole_take(string label, string before, string after)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using Made a = await Build(Song(before), shared: rig);
        using Made b = await Build(Song(after), shared: rig);
        StateLedger ledger = new();
        Planner pa = a.Planner(ledger: ledger), pb = b.Planner(ledger: ledger);
        int soundDiffers = 0;
        for (int m = 0; m < Bars; m++)
        {
            long from = (long)m * P.Bar;
            bool soundEqual = a.Take[0].AsSpan((int)from, P.Bar).SequenceEqual(b.Take[0].AsSpan((int)from, P.Bar));
            if (!soundEqual) soundDiffers++;
            Assert.NotEqual(pa.SegKey("lead", from, from + P.Bar), pb.SegKey("lead", from, from + P.Bar));
        }

        output.WriteLine($"{label}: {soundDiffers} of {Bars} bars sound different, every key is new");
        Assert.True(soundDiffers > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_changed_value_or_a_changed_font_changes_the_key_and_an_unchanged_one_does_not()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using Made basis = await Build(Song(Chords), shared: rig);
        string Key(Made m) => m.Planner(ledger: new StateLedger()).SegKey("lead", 0, P.Bar);
        string key = Key(basis);
        Assert.Equal(key, Key(await Build(Song(Chords), shared: rig)));   // the control: the same take, the same key
        Assert.NotEqual(key, Key(await Build(Song(Chords, "  program 0\n"), shared: rig)));
        string path = Path.Combine(rig.ProjectRoot, "font.sf2");
        File.SetLastWriteTimeUtc(path, File.GetLastWriteTimeUtc(path).AddHours(1));
        string touched = Key(basis);
        Assert.NotEqual(key, touched);   // the font file is newer
        await File.WriteAllBytesAsync(path, Sf2Songs.Plain());
        Assert.NotEqual(touched, Key(basis));   // and then another file
    }
}
