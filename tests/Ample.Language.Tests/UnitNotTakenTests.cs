namespace Ample.Language.Tests;

/// <summary>
/// A plain number with a unit its parameter does not take (owner, 2026-12-08): <c>pan 60 %</c> on a parameter without a unit,
/// <c>threshold -20 Hz</c> on a parameter in dB. The build reads the number and drops the unit. Ample 2 refuses it (AMP2113), ample 1 keeps it with the warning AMP2099, the migration
/// writes the number that was played (cut to the range), and a number outside the range stays the warning AMP2021 in both versions.
/// </summary>
public sealed class UnitNotTakenTests
{
    private static string Song(int version, string body) => $"composition \"u\" {{ ample {version}  tempo 120  master-seed 1 }}\n\n{body}";

    private const string Blocks =
        "pan p {\n  pan 60 %\n}\n\n" +
        "bitcrusher c {\n  bits 8 bit\n}\n\n" +
        "compressor k {\n  threshold -20 Hz\n}\n";

    private static IReadOnlyList<Diagnostic> Check(string text) => Parser.Parse(text, Corpus.Spec).Diagnostics;

    private static string Apply(string text, Fix fix)
    {
        string[] lines = text.Split('\n');
        string line = lines[fix.Line - 1];
        lines[fix.Line - 1] = line[..(fix.Col - 1)] + fix.Text + line[(fix.EndCol - 1)..];
        return string.Join('\n', lines);
    }

    [Fact]
    public void An_ample_2_song_refuses_a_unit_the_parameter_does_not_take()
    {
        List<Diagnostic> found = [.. Check(Song(2, Blocks)).Where(d => d.Code == "AMP2113")];
        Assert.Equal(3, found.Count);
        Assert.All(found, d => Assert.Equal(Severity.Error, d.Severity));
        Assert.Contains(found, d => d.Message == "pan has no unit: write pan 60 (-32..32).");
        Assert.Contains(found, d => d.Message == "bits has no unit: write bits 8 (2..16).");
        Assert.Contains(found, d => d.Message == "threshold takes dB, not Hz: write threshold -20 dB (-60..0 dB).");
        Assert.DoesNotContain(Check(Song(2, Blocks)), d => d.Code == "AMP2099");
    }

    [Theory]
    [InlineData("pan p {\n  pan 20\n}\n")]
    [InlineData("compressor k {\n  threshold -20 dB\n}\n")]
    [InlineData("compressor k {\n  threshold -20\n}\n")]
    [InlineData("filter f {\n  cutoff 1 kHz\n}\n")]
    [InlineData("pan p {\n  pan auto(1:0, 2:20)\n}\n")]
    [InlineData("chorus c {\n  mix 50 %\n}\n")]
    [InlineData("synth s at 1 for 1 {\n  sustain 70 %\n}\n")]
    [InlineData("drums d at 1 for 1 {\n  swing 30 %\n}\n")]
    [InlineData("midi-clip m at 1 for 4 {\n  chords Am F\n  bars 4 bars\n}\n")]
    public void A_number_alone_or_with_its_own_unit_is_no_error(string body)
    {
        Assert.DoesNotContain(Check(Song(2, body)), d => d.Code is "AMP2113" or "AMP2099");
        Assert.DoesNotContain(Check(Song(1, body)), d => d.Code is "AMP2113" or "AMP2099");
    }

    [Fact]
    public void An_ample_1_song_keeps_building_with_a_warning()
    {
        IReadOnlyList<Diagnostic> all = Check(Song(1, Blocks));
        Assert.DoesNotContain(all, d => d.Code == "AMP2113");
        List<Diagnostic> found = [.. all.Where(d => d.Code == "AMP2099")];
        Assert.Equal(3, found.Count);
        Assert.All(found, d => Assert.Equal(Severity.Warning, d.Severity));
        Assert.Contains(found, d => d.Message == "pan has no unit: write pan 60 (-32..32); the % is ignored.");
    }

    [Fact]
    public void The_fix_writes_the_number_the_build_plays()
    {
        string text = Song(2, "pan p {\n  pan 60 %\n}\n");
        Diagnostic d = Assert.Single(Check(text), x => x.Code == "AMP2113");
        Assert.NotNull(d.Fix);
        string fixedText = Apply(text, d.Fix!);
        Assert.Contains("  pan 32\n", fixedText, StringComparison.Ordinal);
        Assert.DoesNotContain(Check(fixedText), x => x.Code is "AMP2113" or "AMP2021");
    }

    [Fact]
    public void The_migration_drops_the_unit_and_writes_the_played_number()
    {
        string migrated = AmpleMigration.Plan(Song(1, Blocks), Corpus.Spec, to: 2).Text;
        Assert.Equal(Song(2, "pan p {\n  pan 32\n}\n\nbitcrusher c {\n  bits 8\n}\n\ncompressor k {\n  threshold -20\n}\n"), migrated);
        Assert.DoesNotContain(Check(migrated), d => d.Code is "AMP2113" or "AMP2099" or "AMP2021" || d.Severity == Severity.Error);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void A_number_outside_the_range_is_a_warning_in_both_versions(int version)
    {
        Diagnostic d = Assert.Single(Check(Song(version, "pan p {\n  pan 60\n}\n")), x => x.Code == "AMP2021");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.StartsWith("pan 60: 60 is outside the range of pan pan (-32 to 32)", d.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Played_is_the_number_cut_to_the_range()
    {
        TemplateParameterSpec pan = Corpus.Spec.Templates["pan"].ParameterSpecs["pan"];
        Assert.Equal("32", UnitValues.Played("60 %", pan));
        Assert.Equal("-32", UnitValues.Played("-90%", pan));
        Assert.Equal("12.5", UnitValues.Played("12.5 dB", pan));
        Assert.Null(UnitValues.Played("12", pan));
        Assert.Null(UnitValues.Played("auto(1:0, 2:20)", pan));
    }

    // import-audio reads offset in beats too and crossfade in beats and bars (ImportAudio, AudioCut.SamplesOf): those units are taken in both versions
    [Theory]
    [InlineData("offset 2 beats")]
    [InlineData("offset -1 beat")]
    [InlineData("offset 2Beats")]
    [InlineData("crossfade 1 bar")]
    [InlineData("crossfade 2 bars")]
    [InlineData("crossfade 2 beats")]
    public void Import_audio_takes_beats_and_bars_where_its_renderer_reads_them(string line)
    {
        string body = "import-audio a at 1 for 1 {\n  file a.wav\n  loop on\n  " + line + "\n}\n";
        Assert.DoesNotContain(Check(Song(2, body)), d => d.Code is "AMP2113" or "AMP2114" or "AMP2099" or "AMP2115");
        Assert.DoesNotContain(Check(Song(1, body)), d => d.Code is "AMP2113" or "AMP2114" or "AMP2099" or "AMP2115");
        Assert.Equal(Song(2, body), AmpleMigration.Plan(Song(1, body), Corpus.Spec, to: 2).Text);
    }

    [Theory]
    [InlineData("import-audio", "offset 2 bars", "offset takes s, not bars")]
    [InlineData("ambience", "crossfade 1 bar", "crossfade takes s, not bar")]
    public void Units_the_renderer_does_not_read_stay_refused(string type, string line, string message)
    {
        string body = type + " a at 1 for 1 {\n  file a.wav\n  " + line + "\n}\n";
        Diagnostic d = Assert.Single(Check(Song(2, body)), x => x.Code == "AMP2113");
        Assert.StartsWith(message, d.Message, StringComparison.Ordinal);
        Assert.Single(Check(Song(1, body)), x => x.Code == "AMP2099");
        Assert.Contains("\n  " + line.Split(' ')[0] + " " + line.Split(' ')[1] + "\n", AmpleMigration.Plan(Song(1, body), Corpus.Spec, to: 2).Text, StringComparison.Ordinal);
    }
}
