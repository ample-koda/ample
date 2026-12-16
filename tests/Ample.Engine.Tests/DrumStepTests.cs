using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The drum grid as full notes (plan note-tools NT11) in the built-in sound: strength, nudge, flam, roll, chance and length.</summary>
public sealed class DrumStepTests
{
    private const int Rate = 44100;
    private const int SamplesPerBar = Rate * 2;   // 120 bpm, four beats
    private const int Step = SamplesPerBar / 16;

    private static async Task<short[]> Render(string pattern, int bars = 1, params (string Name, string Value)[] more)
    {
        BlockNode block = new() { Type = "drums", Name = "d", Class = "stable", Version = "1.0" };
        block.Parameters.Add(new Parameter("kit", "ample-legacy-v0.1.32", 1));   // these tests are about the grid, on the sound they were written for
        block.Parameters.Add(new Parameter("pattern", pattern, 1));
        foreach ((string name, string value) in more) block.Parameters.Add(new Parameter(name, value, 1));
        HashSet<int> active = [.. Enumerable.Range(1, bars)];
        RenderRequest request = new(block, EngineRig.Spec.Templates["drums"], Rate, SamplesPerBar, 1, bars, active, new Dictionary<string, byte[]>(), 0, Path.GetTempPath(), null, null);
        IReadOnlyList<RenderOutput> outputs = await BuiltInRenderers.All.First(r => r.BlockType == "drums").RenderAsync(request, CancellationToken.None);
        return Wav.Decode(outputs.First(o => o.Role == "audio").Data).Samples;
    }

    private static int FirstSound(short[] x, int from = 0)
    {
        for (int i = from; i < x.Length; i++) if (x[i] != 0) return i;
        return -1;
    }

    private static long Energy(short[] x, int from, int to) => x.Skip(from).Take(to - from).Sum(s => (long)s * s);

    // issue 1837: in an ample 1 song a digit right after x X o is a step of its own (0.1.32 read one character per step)
    internal const string OldGrid = "kick:x7..X9..o3..77.. snare:....x7..1...x...";

    internal static string Song(int version, string grid, string kit) =>
        $"composition \"x\" {{ ample {version}  tempo 120  master-seed 1 }}\n\ndrums d at 1 for 1 {{\n  kit {kit}\n  pattern \"{grid}\"\n}}\n";

    internal static string BuiltPattern(string song) =>
        AmpleVersions.ForBuild(Parser.Parse(song, EngineRig.Spec)).Blocks.Single(b => b.Type == "drums").Parameters.Single(p => p.Name == "pattern").Value.Trim('"');

    // the 0.1.32 reading written without the new rule: every character a step of its own, a digit as the ample 2 step of the same level (x and the digit)
    internal static string OneCharacterPerStep(string grid) => string.Join(' ', grid.Split(' ').Select(lane =>
    {
        int colon = lane.IndexOf(':', StringComparison.Ordinal);
        return lane[..(colon + 1)] + string.Concat(lane[(colon + 1)..].Select(c => char.IsAsciiDigit(c) ? "x" + c : c.ToString()));
    }));

    [Fact]
    public async Task An_ample_1_song_plays_its_grid_as_0_1_32_did_and_as_its_migration()
    {
        string song = Song(1, OldGrid, "ample-legacy-v0.1.32");
        short[] played = await Render(BuiltPattern(song));
        Assert.Equal(await Render(OneCharacterPerStep(OldGrid)), played);
        string migrated = AmpleMigration.Plan(song, EngineRig.Spec, to: 2).Text;
        Assert.Contains("ample 2", migrated, StringComparison.Ordinal);
        Assert.Equal(played, await Render(BuiltPattern(migrated)));
        Assert.NotEqual(played, await Render(OldGrid));   // read as ample 2, x7 is one step and the rhythm moves
        // a flam with a digit after it (after 0.1.32, so no older sound to compare with): the migration keeps it too
        string flam = Song(1, "kick:f5..x7..f...f9..", "ample-legacy-v0.1.32");
        Assert.Equal(await Render(BuiltPattern(flam)), await Render(BuiltPattern(AmpleMigration.Plan(flam, EngineRig.Spec).Text)));
    }

    [Fact]
    public async Task A_strength_digit_is_the_old_level_digit_and_x0_is_silent()
    {
        Assert.Equal(await Render("kick:7..............."), await Render("kick:x7..............."));
        Assert.All(await Render("kick:x0..............."), s => Assert.Equal(0, s));
        Assert.Equal(await Render("kick:x..............."), await Render("kick:x...............", 1, ("nudge", "25")));   // no < or >: the nudge changes nothing
    }

    [Fact]
    public async Task A_nudge_moves_the_hit_by_the_nudge_of_the_block()
    {
        int plain = FirstSound(await Render("hat:....x..........."));
        Assert.Equal(4 * Step, plain);
        Assert.Equal(plain - (Step / 10), FirstSound(await Render("hat:....x<...........")));
        Assert.Equal(plain + (2 * Step / 10), FirstSound(await Render("hat:....x>>...........")));
        Assert.Equal(plain - (Step / 4), FirstSound(await Render("hat:....x<...........", 1, ("nudge", "25 %"))));
    }

    [Fact]
    public async Task A_flam_adds_a_soft_grace_hit_a_quarter_step_before()
    {
        short[] flam = await Render("snare:....f...........");
        Assert.Equal((4 * Step) - (Step / 4), FirstSound(flam));
        short[] plain = await Render("snare:....x...........");
        Assert.True(Energy(flam, 0, SamplesPerBar) > Energy(plain, 0, SamplesPerBar));
    }

    [Fact]
    public async Task A_roll_is_even_hits_inside_the_step()
    {
        short[] one = await Render("hat:x...............");
        short[] roll = await Render("hat:r4...............");
        Assert.Equal(0, FirstSound(roll));
        Assert.NotEqual(one, roll);
        Assert.All(roll.Skip(Step + 100).Take(SamplesPerBar - Step - 200), s => Assert.Equal(0, s));   // the roll stays inside its step (a hat is one step long)
    }

    [Fact]
    public async Task A_chance_is_seeded_and_the_same_seed_gives_the_same_hits()
    {
        string grid = "hat:x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?x?";
        short[] a = await Render(grid, 2, ("seed", "7"));
        Assert.Equal(a, await Render(grid, 2, ("seed", "7")));
        Assert.NotEqual(a, await Render(grid, 2, ("seed", "8")));
        // the hits that play are exactly those the one keep-or-drop rule names for the steps 0 to 31 of the song
        string planned = string.Concat(Enumerable.Range(0, 32).Select(k => DrumGrid.Plays(DrumGrid.VoiceKey(7, 0, "hat"), k, 50) ? "x" : "."));
        Assert.InRange(planned.Count(c => c == 'x'), 6, 26);
        Assert.Equal(await Render("hat:" + planned, 2), a);
        Assert.Equal(await Render("hat:xxxxxxxxxxxxxxxx", 1), await Render("hat:x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%x?100%", 1));
    }

    [Fact]
    public async Task A_longer_hit_lasts_more_steps()
    {
        short[] plain = await Render("hat:x...............");
        short[] longer = await Render("hat:x__...............");
        Assert.Equal(-1, FirstSound(plain, Step + 50));
        Assert.True(FirstSound(longer, Step + 50) is > 0 and < 3 * Step);
    }

    [Fact]
    public async Task NT12_a_voice_line_plays_as_the_grid_it_makes()
    {
        short[] programmed = await Render("snare:....x.......x...", 2, ("kick", "= euclid(5, 16)"), ("ghosts", "= snare | shift(1/16) | strength(2)"), ("seed", "3"));
        string baked = DrumHelpers.Effective("snare:....x.......x...", [("kick", "euclid(5, 16)", 0), ("ghosts", "snare | shift(1/16) | strength(2)", 0)], 16, 4, out _);
        Assert.Equal("snare:....x.......x... kick:x...x..x..x..x.. ghosts:.....x2.......x2..", baked);
        Assert.Equal(await Render(baked, 2, ("seed", "3")), programmed);
        Assert.Equal(await Render("kick:x...", 1), await Render("kick:x...", 1, ("seed", "3")));   // no voice line and no ?: nothing changes
    }

    [Fact]
    public async Task A_roll_with_a_velocity_step_gets_softer_at_every_hit()
    {
        short[] even = await Render("hat:r4...............");
        short[] softer = await Render("hat:r4-30...............");
        Assert.Equal(even.Take(Step / 4).ToArray(), softer.Take(Step / 4).ToArray());   // the first hit of the roll is the same
        long Energy(short[] x, int from) => x.Skip(from).Take(Step / 4).Sum(v => (long)v * v);
        Assert.True(Energy(softer, 3 * Step / 4) < Energy(even, 3 * Step / 4) / 4, "the fourth hit is at 10 of 100");
    }
}
