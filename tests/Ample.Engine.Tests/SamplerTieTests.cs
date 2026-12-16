using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>The pieces of a note that goes over a bar line are one note for the sampler: one strike, and in hold mode one held length (plan/findings.md 2026-12-01).</summary>
public sealed class SamplerTieTests
{
    private const int Rate = 8000;
    private const int Bar = Rate * 2;

    private static Task<short[]> Render(string mode, object[] notes, string? ties = null)
    {
        BlockNode block = new() { Type = "sampler", Name = "voice" };
        foreach ((string name, string value) in new[] { ("file", "hit.wav"), ("root", "60"), ("mode", mode), ("release", "20") }) block.Parameters.Add(new Parameter(name, value, 0));
        if (ties is not null) block.Parameters.Add(new Parameter("ties", ties, 0));
        return Render(block, notes);
    }

    // issue 1837 step: an ample 1 song struck every piece of a tied note again, as 0.1.32 did. The renderer reads that from the song's version; the migration
    // writes ties restrike only into a sampler that a note over a bar line can reach (owner, 2026-12-07)
    // the step to ample 3 writes math ample-legacy-v0.2.2 into the block (the old song keeps the platform maths, #2515); an added line goes right after the header,
    // so the line of the later step comes first
    private static readonly string LegacyMath = "  math " + MathReading.Legacy + "\n";

    private static string Song(int version, string mode, string notes, string extra = "") =>
        $"composition \"t\" {{ ample {version}{(version >= 3 ? "  takes 16" : "")}  tempo 120  master-seed 1 }}\n\nmidi-clip c {{\n  notes {notes}\n}}\n\n"
        + $"sampler voice {{\n{extra}  file hit.wav\n  root 60\n  mode {mode}\n  release 20\n  from c.notes -> notes\n}}\n";

    private const string Crossing = "1:2:4:60:100", Inside = "1:0:2:60:100";

    [Theory]
    [InlineData("oneshot")]
    [InlineData("hold")]
    public async Task An_ample_1_sampler_strikes_every_tied_piece_as_0_1_32_and_as_its_migration(string mode)
    {
        BlockNode Built(string song) => AmpleVersions.ForBuild(EngineRig.Parse(song)).Blocks.Single(b => b.Name == "voice");
        short[] played = await Render(Built(Song(1, mode, Crossing)), Tied, version: 1);
        Assert.Equal(await Render(mode, Struck), played);   // the 0.1.32 sound: the tie is ignored
        string migrated = AmpleMigration.Plan(Song(1, mode, Crossing), EngineRig.Spec).Text;
        Assert.Equal(Song(AmpleVersions.Current, mode, Crossing, LegacyMath + "  ties restrike\n"), migrated);
        Assert.Equal(played, await Render(Built(migrated), Tied));
        Assert.Equal(await Render(mode, Whole), await Render(Built(Song(2, mode, Crossing)), Tied));   // ample 2: one strike
    }

    [Theory]
    [InlineData("oneshot")]
    [InlineData("hold")]
    public async Task An_ample_1_sampler_without_ties_in_its_notes_migrates_without_a_word_and_the_version_keeps_the_old_reading(string mode)
    {
        Assert.Equal(Song(2, mode, Inside), AmpleMigration.Plan(Song(1, mode, Inside), EngineRig.Spec, to: 2).Text);
        BlockNode plain = AmpleVersions.ForBuild(EngineRig.Parse(Song(1, mode, Inside))).Blocks.Single(b => b.Name == "voice");
        Assert.DoesNotContain(plain.Parameters, p => p.Name == "ties");
        Assert.Equal(await Render(mode, Struck), await Render(plain, Tied, version: 1));   // the song's version alone plays the old reading
        Assert.Equal(await Render(mode, Whole), await Render(plain, Tied, version: 2));
    }

    // review of #2021 (P1-1): a sampler with sections (sampler 2.0) came after 0.1.32, so an ample 1 song means the joined tie with it; no step, no restrike
    [Fact]
    public async Task An_ample_1_sampler_with_sections_joins_its_ties_and_migrates_without_a_word()
    {
        const string sections = "  amp { release 20 ms }\n";
        using (SyntaxGate.Use(SyntaxGate.Implemented))
        {
            Assert.Equal(Song(AmpleVersions.Current, "hold", Crossing, LegacyMath + sections), AmpleMigration.Plan(Song(1, "hold", Crossing, sections), EngineRig.Spec).Text);
            BlockNode built = AmpleVersions.ForBuild(EngineRig.Parse(Song(1, "hold", Crossing, sections))).Blocks.Single(b => b.Name == "voice");
            Assert.NotEmpty(built.Sections);
            Assert.DoesNotContain(built.Parameters, p => p.Name == "ties");
            short[] joined = await Render(built, Tied, version: 2);
            Assert.Equal(joined, await Render(built, Tied, version: 1));
            Assert.NotEqual(joined, await Render(built, Struck, version: 2));   // the test can tell a join from a second strike
        }
    }

    private static async Task<short[]> Render(BlockNode block, object[] notes, int version = AmpleVersions.Current)
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-sampler-tie-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            // a sound that goes on for most of a bar and is not the same at any two places, so a second strike would be heard in the numbers
            short[] sample = [.. Enumerable.Range(0, Bar * 3 / 2).Select(i => (short)(((i * 37 % 4000) - 2000) * 8))];
            await File.WriteAllBytesAsync(Path.Combine(root, "hit.wav"), Wav.Encode(sample, Rate));
            Dictionary<string, byte[]> inputs = new(StringComparer.Ordinal) { ["notes"] = JsonSerializer.SerializeToUtf8Bytes(new { notes }) };
            RenderRequest request = new(block, EngineRig.Spec.Templates["sampler"], Rate, Bar, 1, 3, new HashSet<int> { 1, 2, 3 }, inputs, 5, root)
            {
                AmpleVersion = version,
            };
            IBlockRenderer renderer = BuiltInRenderers.All.First(r => r.BlockType == "sampler");
            return Wav.Decode((await renderer.RenderAsync(request, CancellationToken.None)).Single(o => o.Role == "audio").Data).Samples;
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // the same note the way the build hands it over: cut at the bar line, the second piece marked tie
    private static readonly object[] Whole = [new { bar = 1, beat = 2, beats = 4, pitch = 60, velocity = 100 }];
    private static readonly object[] Tied = [new { bar = 1, beat = 2, beats = 2, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0, beats = 2, pitch = 60, velocity = 100, tie = true }];
    private static readonly object[] Struck = [new { bar = 1, beat = 2, beats = 2, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0, beats = 2, pitch = 60, velocity = 100 }];

    [Theory]
    [InlineData("oneshot")]
    [InlineData("hold")]
    public async Task A_note_tied_over_a_bar_line_is_one_strike_and_one_continuous_sound(string mode)
    {
        short[] whole = await Render(mode, Whole);
        Assert.Equal(whole, await Render(mode, Tied));
        Assert.NotEqual(whole, await Render(mode, Struck));   // without the tie the second piece strikes again: the test can tell
    }

    [Theory]
    [InlineData("oneshot")]
    [InlineData("hold")]
    public async Task Ties_join_is_the_default_and_ties_restrike_strikes_every_piece_again_as_before(string mode)
    {
        Assert.Equal(await Render(mode, Tied), await Render(mode, Tied, "join"));
        Assert.Equal(await Render(mode, Whole), await Render(mode, Tied, "join"));
        Assert.Equal(await Render(mode, Struck), await Render(mode, Tied, "restrike"));   // the old sound: the tie is ignored
        Assert.NotEqual(await Render(mode, Tied, "join"), await Render(mode, Tied, "restrike"));
    }

    // 4000 frames a beat: a first piece at beat 0.0133 starts at 53.2 frames and lasts 15946.8, so it ends a frame before the bar line (findings 2026-12-07)
    [Theory]
    [InlineData("oneshot")]
    [InlineData("hold")]
    public async Task A_tie_whose_first_piece_starts_off_the_grid_is_one_strike(string mode)
    {
        object[] whole = [new { bar = 1, beat = 0.0133, beats = 7.9867, pitch = 60, velocity = 100 }];
        object[] tied = [new { bar = 1, beat = 0.0133, beats = 3.9867, pitch = 60, velocity = 100 }, new { bar = 2, beat = 0, beats = 4, pitch = 60, velocity = 100, tie = true }];
        Assert.Equal(await Render(mode, whole), await Render(mode, tied));
    }

    [Fact]
    public async Task A_tied_note_over_two_bar_lines_is_joined_in_hold_mode()
    {
        object[] pieces =
        [
            new { bar = 1, beat = 3, beats = 1, pitch = 60, velocity = 100 },
            new { bar = 2, beat = 0, beats = 4, pitch = 60, velocity = 100, tie = true },
            new { bar = 3, beat = 0, beats = 1, pitch = 60, velocity = 100, tie = true },
        ];
        object[] one = [new { bar = 1, beat = 3, beats = 6, pitch = 60, velocity = 100 }];
        Assert.Equal(await Render("hold", one), await Render("hold", pieces));
    }
}
