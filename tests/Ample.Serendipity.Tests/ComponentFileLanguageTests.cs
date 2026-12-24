using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The language help of a component file (A11): its problems, the attributes and widgets inside #[...], and imports read only from inside the project.</summary>
public sealed class ComponentFileLanguageTests : IAsyncLifetime, IDisposable
{
    private static readonly string Root = FindRoot();
    private static readonly string Good = File.ReadAllText(Path.Combine(Root, "spec-tests", "components", "components", "triple-notes.amplec")).Replace("\r\n", "\n", StringComparison.Ordinal);
    private readonly string project = Path.Combine(Path.GetTempPath(), "ample-amplec-" + Guid.NewGuid().ToString("N"));

    private StudioSession session = null!;

    public async Task InitializeAsync() => session = await StudioSession.OpenAsync(project, StudioSession.FindAmpleRoot());

    public Task DisposeAsync() => Task.CompletedTask;

    public void Dispose()
    {
        session.Dispose();
        if (Directory.Exists(project)) Directory.Delete(project, recursive: true);
    }

    private static string FindRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }

    [Theory]
    [InlineData(".ample/secret.amplec")]
    [InlineData("./.AMPLE/secret.amplec")]
    public void An_import_in_the_private_folder_is_not_read(string path)
    {
        // a file a component imports is read as the build reads it: never the private folder (security finding 144)
        Directory.CreateDirectory(Path.Combine(project, ".ample"));
        File.WriteAllText(Path.Combine(project, ".ample", "secret.amplec"), "component secret {\n}\n");
        Assert.Null(session.ComponentFileOptions().ReadFile!(path));
    }

    [Fact]
    public void A_good_component_file_reads_without_errors_and_needs_no_composition_line()
    {
        AmpleDocument doc = ComponentFileLanguage.Parse(session, Good);
        Assert.DoesNotContain(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void A_broken_component_file_has_an_error()
    {
        AmpleDocument doc = ComponentFileLanguage.Parse(session, Good.Replace("  output notes: Notes\n", "  output notes: Nonsense\n", StringComparison.Ordinal));
        Assert.Contains(doc.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void Inside_an_attribute_the_attribute_names_are_proposed_and_the_word_is_replaced()
    {
        string text = "#[Disp\ncomponent x version 1.0.0 {\n}\n";
        (IReadOnlyList<CodeCompletion> items, int start)? found = ComponentFileLanguage.AttributeCompletions(text, 1, 7);
        Assert.NotNull(found);
        Assert.Contains(found!.Value.items, i => i.Label == "DisplayName" && i.Kind == "attribute");
        Assert.Equal(3, found.Value.start);   // "Disp" starts after "#["
    }

    [Fact]
    public void Inside_the_widget_attribute_the_widgets_are_proposed()
    {
        string text = "  #[Widget(\n";
        (IReadOnlyList<CodeCompletion> items, int start)? found = ComponentFileLanguage.AttributeCompletions(text, 1, 12);
        Assert.NotNull(found);
        Assert.NotEmpty(found!.Value.items);
        Assert.All(found.Value.items, i => Assert.Equal("widget", i.Kind));
    }

    [Fact]
    public void An_import_over_the_size_limit_reads_as_missing_so_the_parser_reports_it()
    {
        File.WriteAllText(Path.Combine(project, "big.amplec"), new string('a', (int)Ample.Audio.IO.ProjectPath.MaxTextBytes + 1));
        File.WriteAllText(Path.Combine(project, "fits.amplec"), new string('a', 1000));
        Func<string, string?> read = session.ComponentFileOptions().ReadFile!;
        Assert.Null(read("big.amplec"));
        Assert.Equal(1000, read("fits.amplec")!.Length);
        Assert.Null(read("../big.amplec"));   // a path that leaves the project is still missing
    }

    [Theory]
    [InlineData("component x {", 5)]       // not in an attribute
    [InlineData("#[Category(\"a\")] x", 19)] // the attribute is closed
    [InlineData("x #[Disp", 9)]             // text before the attribute
    public void Outside_an_open_attribute_the_language_answers(string text, int col) => Assert.Null(ComponentFileLanguage.AttributeCompletions(text, 1, col));

    [Fact]
    public void An_import_is_read_from_the_project_and_never_from_outside_it()
    {
        File.WriteAllText(Path.Combine(project, "inside.amplec"), "x");
        Func<string, string?> read = session.ComponentFileOptions().ReadFile!;
        Assert.Equal("x", read("inside.amplec"));
        Assert.Null(read("missing.amplec"));
        Assert.Null(read("../outside.amplec"));
        Assert.Null(read(Path.Combine(Path.GetTempPath(), "outside.amplec")));
    }

    [Theory]
    [InlineData("lib/drums.amplec", true)]
    [InlineData("lib/DRUMS.AMPLEC", true)]
    [InlineData("song.amplet", false)]
    public void Component_files_are_known_by_their_extension(string path, bool component) => Assert.Equal(component, ComponentFileLanguage.IsComponentFile(path));
}
