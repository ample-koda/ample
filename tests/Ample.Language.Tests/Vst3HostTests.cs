namespace Ample.Language.Tests;

/// <summary>The host of a VST3 plugin by the version of the song (Vst3Host): the step, the choice of the migration, what the parser accepts, and the identity of a take.</summary>
public sealed class Vst3HostTests
{
    private static string Song(int version, string body = "", string plugin = "vst3.maker.thing", string type = PluginSchema.BlockType) =>
        $"composition \"c\" {{ ample {version}  tempo 120  master-seed 7 }}\nmidi-clip m at 1 for 1 {{\n  notes \"1:0:1:60:90\"\n}}\n"
        + $"{type} p {{\n  plugin \"{plugin}\"\n{body}  from m.notes -> notes\n}}\n";

    private static BlockNode Played(string song) => AmpleVersions.ForBuild(Parser.Parse(song, Corpus.Spec)).Blocks.Single(b => b.Name == "p");

    private static string? Word(BlockNode block) => block.Parameters.LastOrDefault(p => p.Name == Vst3Host.Parameter)?.Value;

    [Theory]
    [InlineData(1, "", true)]
    [InlineData(3, "", true)]
    [InlineData(4, "", false)]
    [InlineData(3, "  vst3-host fixed\n", false)]
    [InlineData(4, "  vst3-host ample-legacy-v0.3.1\n", true)]
    [InlineData(4, "  vst3-host \"ample-legacy-v0.3.1\"   # as it was\n", true)]
    public void A_block_gets_the_host_of_its_line_or_of_its_songs_version(int version, string line, bool old)
    {
        AmpleDocument raw = Parser.Parse(Song(version, line), Corpus.Spec);
        Assert.Equal(old, Vst3Host.IsLegacy(raw.Blocks.Single(b => b.Name == "p"), AmpleVersions.Of(raw)));
        Assert.Equal(old, Vst3Host.IsLegacy(Played(Song(version, line)), AmpleVersions.Current));   // carried to the current version it is the same
    }

    [Theory]
    [InlineData("clap.maker.thing", PluginSchema.BlockType)]
    [InlineData("legacy.maker.thing", PluginSchema.EffectType)]
    [InlineData("eu.miauw.cat", PluginSchema.BlockType)]
    public void Another_format_has_one_host_and_gets_no_word(string plugin, string type)
    {
        BlockNode played = Played(Song(3, plugin: plugin, type: type));
        Assert.Null(Word(played));
        Assert.False(Vst3Host.IsLegacy(played, 3));
        Assert.Equal(plugin, Vst3Host.PrintName(plugin, legacy: false));
    }

    [Fact]
    public void The_step_writes_the_word_only_where_a_block_says_nothing()
    {
        Assert.Equal(Vst3Host.Legacy, Word(Played(Song(3))));
        Assert.Equal(Vst3Host.Legacy, Word(Played(Song(3, type: PluginSchema.EffectType))));
        Assert.Equal(Vst3Host.Fixed, Word(Played(Song(3, "  vst3-host fixed\n"))));
        Assert.Null(Word(Played(Song(4))));
    }

    [Fact]
    public void A_migration_keeps_the_old_host_unless_the_block_takes_the_new_sound()
    {
        SongMigrationPlan kept = AmpleMigration.Plan(Song(3), Corpus.Spec);
        Assert.Contains("vst3-host ample-legacy-v0.3.1", kept.Text, StringComparison.Ordinal);
        SongMigrationPlan taken = AmpleMigration.Plan(Song(3), Corpus.Spec, newSound: b => b.Name == "p");
        Assert.DoesNotContain("vst3-host", taken.Text, StringComparison.Ordinal);
        Assert.Contains("ample 4", taken.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void The_parser_reads_the_lines_of_the_plugin_as_the_host_of_the_block_has_them()
    {
        PluginSchema both = new("vst3.maker.thing", "1.0.0", [new("cutoff", "Cutoff", 0, 1, 0.5)], [])
        {
            Old = new PluginSchema("vst3.maker.thing", "1.0.0", [new("cutoff", "Cutoff", 0, 1, 0.5), new("midi-cc-1", "CC 1", 0, 1, 0)], []),
        };
        ParseOptions options = new() { PluginSchema = (id, _) => id == both.Id ? both : null };
        bool Refused(string song) => Parser.Parse(song, Corpus.Spec, options).Diagnostics.Any(d => d.Severity == Severity.Error);
        const string Line = "  midi-cc-1 0.2\n";
        Assert.False(Refused(Song(3, Line)), "ample 3 listed a parameter for each controller: such a line still reads");
        Assert.True(Refused(Song(4, Line)));
        Assert.False(Refused(Song(4, Line + "  vst3-host ample-legacy-v0.3.1\n")));
        Assert.False(Refused(Song(4, "  cutoff 0.2\n")));
    }

    [Fact]
    public void A_take_of_an_older_song_keeps_its_identity_and_the_right_host_has_one_of_its_own()
    {
        static string Names(BlockNode b) => string.Join(' ', Vst3Host.Identity(b).Select(p => p.Name + "=" + p.Value));
        BlockNode written = Parser.Parse(Song(3), Corpus.Spec).Blocks.Single(b => b.Name == "p");
        string before = string.Join(' ', written.Parameters.Select(p => p.Name + "=" + p.Value));   // what 0.3.1 made the identity from
        Assert.Equal(before, Names(Played(Song(3))));
        Assert.Equal(before, Names(Played(Song(4, "  vst3-host ample-legacy-v0.3.1\n"))));
        Assert.NotEqual(before, Names(Played(Song(4))));
        Assert.Equal(Names(Played(Song(4))), Names(Played(Song(3, "  vst3-host fixed\n"))));
    }
}
