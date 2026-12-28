namespace Ample.Language.Tests;

/// <summary>
/// A name that is there twice in a component, an instance or a module, and two statements on one line (security finding 214): a diagnostic for the person, never
/// an exception of a dictionary. The editor reads the song as it is; the build reads it with the components written out.
/// </summary>
public sealed class DoubledNamesTests
{
    private const string Echo = "component koda.fx.echo version 1.0.0 {\n  input audio: Audio\n  property feedback: Percent = 30%\n"
        + "  output audio: Audio\n  process {\n    emit audio |> delay(time=250ms, feedback=feedback)\n  }\n}\n\n";

    private const string Up = "component koda.notes.up version 1.0.0 {\n  input source: Notes\n  property semitones: Int = 2\n"
        + "  output notes: Notes\n  process {\n    emit source |> transpose(semitones)\n  }\n}\n\n";

    private const string Sources = "midi-clip melody at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\npiano lead at 1 for 1 {\n  from melody.notes -> notes\n}\n\n";

    private const string EchoInstance = "koda.fx.echo space {\n  from lead.audio -> audio\n}\n";

    private const string UpInstance = "koda.notes.up higher at 1 for 1 {\n  from melody.notes -> source\n}\n";

    private static string Song(string body) => "composition \"x\" { ample 3  tempo 100  master-seed 1 }\n\n" + body;

    private static string Doubled(string text, string line) => text.Replace(line, line + line, StringComparison.Ordinal);

    // the codes the editor shows (the song as it is) and the ones the build and ample check show (the song with its components written out)
    private static (string[] Editor, string[] Build, string Text) Codes(string song, ModuleResolver? modules = null)
    {
        ExpandedSong expanded = ModuleExpander.Expand(song, Corpus.Spec, modules ?? (_ => null));
        IEnumerable<string> build = Parser.Parse(expanded.Text, Corpus.Spec).Diagnostics.Select(d => d.Code).Concat(expanded.Diagnostics.Select(d => d.Code));
        return ([.. Parser.Parse(song, Corpus.Spec).Diagnostics.Select(d => d.Code).Distinct()], [.. build.Distinct()], expanded.Text);
    }

    public static TheoryData<string, string, string> Shapes => new()
    {
        { "an audio input", "AMP2201", Doubled(Echo, "  input audio: Audio\n") + Sources + EchoInstance },
        { "a notes input", "AMP2201", Doubled(Up, "  input source: Notes\n") + Sources + UpInstance },
        { "a property of an audio component", "AMP2201", Doubled(Echo, "  property feedback: Percent = 30%\n") + Sources + EchoInstance },
        { "a property of a notes component", "AMP2201", Doubled(Up, "  property semitones: Int = 2\n") + Sources + UpInstance },
        { "a private property", "AMP2201", Up.Replace("  output", "  private property step: Int = 3\n  private property step: Int = 4\n  output", StringComparison.Ordinal) + Sources + UpInstance },
        { "an output", "AMP2201", Doubled(Echo, "  output audio: Audio\n") + Sources + EchoInstance },
        { "an audio instance", "AMP2002", Echo + Sources + EchoInstance + EchoInstance },
        { "a notes instance", "AMP2002", Up + Sources + UpInstance + UpInstance },
        { "an instance with a log level", "AMP2002", Up + Sources + string.Concat(Enumerable.Repeat(UpInstance.Replace("  from", "  logging.level info\n  from", StringComparison.Ordinal), 2)) },
        { "a value of an instance", "AMP1109", Up + Sources + UpInstance.Replace("  from", "  semitones 3; semitones 4\n  from", StringComparison.Ordinal) },
        { "a source of an audio instance", "AMP2008", Echo + Sources + EchoInstance.Replace("-> audio", "-> audio; from lead.audio -> audio", StringComparison.Ordinal) },
        { "a source of a notes instance", "AMP2008", Up + Sources + UpInstance.Replace("-> source", "-> source; from melody.notes -> source", StringComparison.Ordinal) },
        { "a reader of a notes instance", "AMP2008", Up + Sources + UpInstance + "piano second at 1 for 1 {\n  from higher.notes -> notes; from higher.notes -> notes\n}\n" },
        { "a reader of an audio instance", "AMP2008", Echo + Sources + EchoInstance + "volume quiet {\n  from space.audio -> audio; from space.audio -> audio\n}\n" },
    };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void A_doubled_name_is_a_diagnostic_in_the_editor_and_in_the_build(string shape, string code, string body)
    {
        (string[] editor, string[] build, _) = Codes(Song(body));
        Assert.True(editor.Contains(code), $"{shape}, editor: {string.Join(' ', editor)}");
        Assert.True(build.Contains(code), $"{shape}, build: {string.Join(' ', build)}");
    }

    [Fact]
    public void Two_connections_on_one_line_are_both_written()
    {
        string audio = Echo + Sources + EchoInstance + EchoInstance.Replace("space", "hall", StringComparison.Ordinal)
            + "mixer both {\n  from space.audio -> audio1; from hall.audio -> audio2; from lead.audio -> audio3   # all\n}\n";
        (string[] editor, string[] build, string text) = Codes(Song(audio));
        Assert.DoesNotContain("AMP2008", editor.Concat(build));
        Assert.Matches(@"from \S*space__\S+ -> audio1; from \S*hall__\S+ -> audio2; from lead\.audio -> audio3", text);

        const string Module = "ample 3\nmodule keys version 1.0\ninput notes\noutput audio a.audio\n\npiano a {\n  from in.notes -> notes\n}\n";
        ModuleResolver modules = name => name == "keys" ? new ModuleSource("keys", Module, "test") : null;
        const string One = "use keys as one {\n  from melody.notes -> notes\n}\n";
        string used = Song(Sources + One + One.Replace("one", "two", StringComparison.Ordinal)
            + "mixer both {\n  from one.audio -> audio1; from two.audio -> audio2\n}\n");
        text = Codes(used, modules).Text;
        Assert.Matches(@"from ""one/a""\.audio -> audio1; from ""two/a""\.audio -> audio2", text);
        Assert.Contains("AMP2002", Codes(used.Replace("as two", "as one", StringComparison.Ordinal), modules).Build);
    }
}
