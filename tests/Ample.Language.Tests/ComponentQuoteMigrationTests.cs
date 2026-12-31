namespace Ample.Language.Tests;

/// <summary>The migration of a component file to ample 4 keeps what a text with a backslash read, as the migration of a song does (QuoteMigration).</summary>
public class ComponentQuoteMigrationTests
{
    private static string File(int version, string property, string process) =>
        $"ample {version}\n\ncomponent demo.fx.say version 1.0.0 {{\n  id \"com.demo.say\"\n  input source: Notes\n  property label: String = {property}\n  property copies: Int = 2\n"
        + $"  output notes: Notes\n  process {{\n    {process}\n  }}\n}}\n";

    private static List<string> Read(string file)
    {
        ComponentFile read = ComponentFileMigration.Read(file.Split('\n'));
        return [.. read.Definitions.Select(d => d.Doc?.Summary ?? string.Empty), .. read.Definitions.SelectMany(d => d.Inputs).Select(i => i.Name + i.Fallback),
            .. read.Definitions.SelectMany(d => d.Properties.Select(p => $"{p.Name}={p.Default}").Concat(d.ProcessBody.Select(l => l.TrimEnd())).Prepend(d.Name)),
            .. read.Definitions.SelectMany(d => d.Attributes.Concat(d.Inputs.SelectMany(i => i.Attributes))).SelectMany(a => a.Args),
            .. read.Issues.Select(i => i.Code)];
    }

    [Theory]
    [InlineData("\"a \\\" /* b */\"", "emit source")]
    [InlineData("\"plain\"", "emit source   /* c */")]
    [InlineData("\"a\\\\\" /* b */", "emit source")]
    [InlineData("\"a \\\" # b\"", "emit source")]
    [InlineData("\"a \\\" }\"", "emit source")]
    [InlineData("\"a\\\\\" # c }", "emit source")]
    [InlineData("\"plain\"", "emit source |> transpose(0) # \"a \\\" /* b */\"")]
    public void What_a_file_of_ample_3_reads_is_the_same_after_the_migration_or_the_file_is_refused(string property, string process)
    {
        string file = File(3, property, process);
        string migrated;
        try
        {
            migrated = ComponentFileMigration.Plan(file, Corpus.Spec).Text;
        }
        catch (InvalidOperationException refused)
        {
            Assert.Contains("the file is left as it is", refused.Message, StringComparison.Ordinal);
            return;
        }

        Assert.Equal(Read(file), Read(migrated));
    }

    /// <summary>Not only the properties and the process: an attribute of the component or of an input that would read another text refuses the file.</summary>
    [Theory]
    [InlineData("component demo", "[Tags(\"a \\\" /* b */\")]\ncomponent demo")]
    [InlineData("  input source", "  [Tags(\"a \\\" /* b */\")]\n  input source")]
    [InlineData("component demo", "[Tags(\"a\\\\\" /* b */)]\ncomponent demo")]
    [InlineData("  input source", "  [Tags(\"a\\\\\" /* b */)]\n  input source")]
    public void An_attribute_reads_the_same_after_the_migration_or_the_file_is_refused(string at, string with)
    {
        string file = File(3, "\"plain\"", "emit source").Replace(at, with, StringComparison.Ordinal);
        string? migrated = null;
        try
        {
            migrated = ComponentFileMigration.Plan(file, Corpus.Spec).Text;
        }
        catch (InvalidOperationException refused)
        {
            Assert.Contains("the file is left as it is", refused.Message, StringComparison.Ordinal);
        }

        if (migrated is not null) Assert.Equal(Read(file), Read(migrated));
    }

    [Fact]
    public void A_comment_the_old_reading_took_out_of_a_text_is_written_as_spaces()
    {
        Assert.Contains("= \"a \\\"        \"\n", ComponentFileMigration.Plan(File(3, "\"a \\\" /* b */\"", "emit source"), Corpus.Spec).Text, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"a\\\\\" # c }")]
    [InlineData("\"a\\\\\"   # c {")]
    public void A_text_whose_reading_moves_and_cannot_be_written_refuses_the_file(string property)
    {
        InvalidOperationException refused = Assert.Throws<InvalidOperationException>(() => ComponentFileMigration.Plan(File(3, property, "emit source"), Corpus.Spec));
        Assert.StartsWith("Not migrated: demo.fx.say reads label: String = ", refused.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_component_inside_a_song_keeps_its_text_too()
    {
        string song = "composition \"g\" { ample 3  tempo 100  master-seed 1 }   # the song\n" + File(3, "\"a \\\" /* b */\"", "emit source").Split('\n', 2)[1];
        string migrated = AmpleMigration.Plan(song, Corpus.Spec).Text;
        Assert.Equal(4, AmpleVersions.OfText(migrated));
        Assert.Equal(Label(song), Label(migrated));

        static string? Label(string text) => Parser.Parse(text, Corpus.Spec).Components.Single().Properties.Single(p => p.Name == "label").Default;
    }

    [Fact]
    public void A_file_of_ample_4_keeps_a_comment_sign_in_a_text() =>
        Assert.Contains("label=\"a \\\" /* b */\"", Read(File(4, "\"a \\\" /* b */\"", "emit source")));
}
