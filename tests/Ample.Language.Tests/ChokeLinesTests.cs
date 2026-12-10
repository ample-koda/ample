namespace Ample.Language.Tests;

/// <summary>choke of drums and drum-voice: one rule per line (they add up as the quoted rules), self names the voice of its rule, the older forms read as before.</summary>
public sealed class ChokeLinesTests
{
    private static AmpleDocument Song(string choke, string type = "drums")
    {
        // drum-voice is not shipped yet: every implemented feature is on for these parses; its voices come after the choke lines
        using IDisposable gate = SyntaxGate.Use(SyntaxGate.Implemented);
        string voices = type == "drum-voice" ? "  voice open { preset 808-hat }\n  voice crash { preset 808-hat }\n" : "";
        return Parser.Parse(
            $"composition \"c\" {{ ample 2  tempo 120  master-seed 1 }}\n\n{type} d at 1 for 1 {{\n  pattern open:x.x. crash:x...\n{choke}{voices}}}\n", Corpus.Spec);
    }

    private static string? Choke(AmpleDocument doc) => doc.Blocks.Single(b => b.Name == "d").Parameters.SingleOrDefault(p => p.Name == "choke")?.Value;

    [Theory]
    [InlineData("drums")]
    [InlineData("drum-voice")]
    public void Several_lines_are_the_quoted_rules_in_their_order(string type)
    {
        AmpleDocument lines = Song("  choke open: self, hat, pedal\n  choke crash: self\n", type);
        Assert.DoesNotContain(lines.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(Choke(Song("  choke \"open: self, hat, pedal; crash: self\"\n", type)), Choke(lines));
        Assert.Equal([5], lines.Blocks.Single(b => b.Name == "d").Parameters.Single(p => p.Name == "choke").MoreLines);
    }

    [Theory]
    [InlineData("  choke open:hat\n", "open:hat")]
    [InlineData("  choke \"open:hat; crash:crash\"\n", "open:hat; crash:crash")]
    [InlineData("  choke crash:crash\n", "crash:crash")]
    public void The_older_forms_read_as_before(string line, string value)
    {
        AmpleDocument doc = Song(line);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal(value, Choke(doc));
    }

    [Fact]
    public void Self_names_the_voice_of_its_rule()
    {
        Assert.Equal(DrumChoke.Rules("crash:crash; open:open,hat"), DrumChoke.Rules("crash: self; open: SELF, hat"), new RuleComparer());
        Assert.Equal("crash:ride", DrumChoke.WithoutSelf("crash: self, ride"));
    }

    [Theory]
    [InlineData("  choke self: hat\n")]
    [InlineData("  choke self\n")]
    [InlineData("  choke open:hat\n  choke self:crash\n")]
    public void Self_before_the_colon_is_an_error(string line) =>
        Assert.Contains(Song(line).Diagnostics, d => d.Code == "AMP2290" && d.Message.Contains("crash: self", StringComparison.Ordinal));

    [Fact]
    public void A_voice_with_a_rule_on_two_lines_is_an_error()
    {
        Diagnostic e = Assert.Single(Song("  choke open: hat\n  choke OPEN: pedal\n").Diagnostics, d => d.Severity == Severity.Error);
        Assert.Equal("AMP1109", e.Code);
        Assert.Contains("The choke rule of open is given twice", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Another_parameter_given_twice_is_still_an_error() =>
        Assert.Contains(Song("  swing 10\n  swing 20\n").Diagnostics, d => d.Code == "AMP1109");

    [Fact]
    public void An_edit_writes_the_rules_back_on_the_first_line_and_a_removal_takes_every_line()
    {
        AmpleDocument doc = Song("  choke open: self, hat\n  swing 10\n  choke crash: self\n");
        string set = Edits.Apply(doc.Text, Edits.SetParameter(doc, "d", "choke", "open:hat;crash:crash").Edits);
        Assert.Contains("  choke open:hat;crash:crash\n  swing 10\n}", set, StringComparison.Ordinal);
        string removed = Edits.Apply(doc.Text, Edits.RemoveParameter(doc, "d", "choke").Edits);
        Assert.DoesNotContain("choke", removed, StringComparison.Ordinal);
        Assert.Contains("  swing 10\n}", removed, StringComparison.Ordinal);
    }

    private sealed class RuleComparer : IEqualityComparer<DrumChoke.Rule>
    {
        public bool Equals(DrumChoke.Rule a, DrumChoke.Rule b) => a.Voice == b.Voice && a.HasColon == b.HasColon && a.Closers.SequenceEqual(b.Closers);

        public int GetHashCode(DrumChoke.Rule r) => r.Voice.GetHashCode(StringComparison.Ordinal);
    }
}
