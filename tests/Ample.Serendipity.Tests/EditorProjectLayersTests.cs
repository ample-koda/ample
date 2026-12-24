using System.IO;
using Ample.Language;
using Ample.Storage.Projects;
using Ample.Testing;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The parses of the Studio's editor read the project's own layers (limits, capabilities), as the build and the server's editor do: a song that breaks a
/// limit of its project shows that problem on the board and in the error list, not only when it is built.
/// </summary>
public sealed class EditorProjectLayersTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-editor-layers-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private const string Song = "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100\"\n}\n\n"
        + "synth s at 1 for 1 {\n  osc 1 { wave saw }\n  osc 2 { wave square }\n  osc 3 { wave sine }\n}\n";

    private async Task<StudioSession> OpenWithAsync(Dictionary<string, string> capabilities, Dictionary<string, string> limits)
    {
        Directory.CreateDirectory(Path.Combine(folder, ProjectLayout.AmpleFolder));
        ProjectManifest m = ProjectFile.CreateNew(Guid.NewGuid(), "p", DateTimeOffset.UtcNow, 1);
        File.WriteAllText(Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile),
            ProjectFile.Serialize(m with { Settings = m.Settings with { Capabilities = capabilities, Limits = limits } }));
        return await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
    }

    [Fact]
    public async Task The_editor_parse_reads_the_projects_capabilities_and_limits()
    {
        using StudioSession session = await OpenWithAsync(new() { ["clock"] = "off" }, new() { ["oscillators"] = "2" });

        AmpleDocument doc = session.Parse(Song);
        Assert.False(doc.CapabilityPolicy.Allowed("clock"));   // the project switched it off
        Assert.Contains(doc.Diagnostics, d => d.Code == "AMP1126" && d.Message.Contains("limits.oscillators", StringComparison.Ordinal));

        Assert.False(session.Outline(Song).CapabilityPolicy.Allowed("clock"));   // the outline reads the same layers
    }

    [Fact]
    public async Task The_editor_parse_checks_the_files_a_block_names_as_the_build_does()
    {
        using StudioSession session = await OpenWithAsync([], []);

        // the preflight of the build: a MIDI file that is not in the project is an error on its line, before any build
        AmpleDocument doc = session.Parse("composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\nmidi hook {\n  file midi/missing.mid\n  track all\n}\n");
        Diagnostic missing = Assert.Single(doc.Diagnostics, d => d.Code == "AMP5501");
        Assert.Equal(4, missing.Line);
    }

    // the project every host is tested with (Ample.Testing.RuledProject): the board, the check and the notes of the Studio say what the server and the CLI say
    [Fact]
    public async Task The_Studio_reports_the_same_problems_as_every_other_host()
    {
        RuledProject.Create(folder);
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        static IEnumerable<(int, string, string)> Of(IEnumerable<Diagnostic> all) => all.Select(d => (d.Line, d.Code, d.Message));

        Assert.Empty(RuledProject.Missing(Of(session.Parse(RuledProject.Song).Diagnostics)));
        Assert.Empty(RuledProject.Missing(Of(session.Check(RuledProject.Song))));
        Assert.Throws<NoteBakeException>(() => NoteBake.Detach(RuledProject.Song, session.Spec, RuledProject.Clip, session.NoteOptions()));

        RuledProject.WriteSettings(folder, string.Empty);   // a hand edit of project.json while the Studio is open
        Assert.Equal(RuledProject.Problems.Count, RuledProject.Missing(Of(session.Parse(RuledProject.Song).Diagnostics)).Count);
    }

    // Pulse and Fuse read a song for play, the roll works out its notes, and an imported song plays live only when it may
    [Fact]
    public async Task Play_the_roll_and_an_imported_song_are_held_to_the_same_rules()
    {
        RuledProject.Create(folder);
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        static IEnumerable<(int, string, string)> Of(AmpleDocument doc) => doc.Diagnostics.Select(d => (d.Line, d.Code, d.Message));
        AmpleDocument outer = session.ParseForPlay(RuledProject.Importing);
        BlockNode import = outer.Blocks.Single(b => b.Type == "import-amplet");

        Assert.Empty(RuledProject.Missing(Of(session.ParseForPlay(RuledProject.Song))));
        Assert.Empty(RuledProject.Missing(Of(session.ParseForEdit(RuledProject.Song))));
        Assert.Null(NoteBake.Made(RuledProject.Song, session.Spec, RuledProject.Clip, session.NoteOptions()));
        Assert.Throws<NoteBakeException>(() => NoteBake.Bake(RuledProject.Song, session.Spec, RuledProject.Clip, null, null, session.NoteOptions()));
        Assert.Null(FuseChainHost.ImportsOf(session)(import, outer, out string why));
        Assert.Contains("has an error", why, StringComparison.Ordinal);

        RuledProject.WriteSettings(folder, string.Empty);
        session.ExpandedShare = TimeSpan.Zero;
        Assert.Equal(RuledProject.Problems.Count, RuledProject.Missing(Of(session.ParseForPlay(RuledProject.Song))).Count);
        Assert.NotNull(NoteBake.Made(RuledProject.Song, session.Spec, RuledProject.Clip, session.NoteOptions()));
        Assert.NotNull(FuseChainHost.ImportsOf(session)(import, outer, out why));
    }

    // a hand edit of project.json that is half done switched every rule off until the file could be read again
    [Fact]
    public async Task A_project_file_that_cannot_be_read_for_a_moment_keeps_the_rules()
    {
        RuledProject.Create(folder);
        using StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
        IReadOnlyList<string> Missing() => RuledProject.Missing(session.Parse(RuledProject.Song).Diagnostics.Select(d => (d.Line, d.Code, d.Message)));
        Assert.Empty(Missing());
        string file = Path.Combine(folder, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile);
        File.WriteAllText(file, "{ \"settings\": ");
        Assert.Empty(Missing());
        File.Delete(file);
        Assert.Empty(Missing());
        RuledProject.WriteSettings(folder, string.Empty);
        Assert.Equal(RuledProject.Problems.Count, Missing().Count);
    }

    // the owner's choice of 2026-12-22: the Studio's editor shows every check the web editor shows, in the model and in the Error List
    [Fact]
    public async Task The_error_list_has_the_checks_of_the_web_editor_too()
    {
        using StudioSession session = await OpenWithAsync([], []);
        const string song = "composition \"demo\" { ample 3  tempo 120  master-seed 1 }\n"
            + "settings { acestep.backend server  acestep.synthModelFile acestep-v15-turbo-Q5_K_M.gguf }\nlyrics words {\n  lang en\n"
            + "  file lyrics/a.lyr\n}\nai-voice voice at 1 for 4 {\n  voice clear lead\n  guidance 7\n}\n";
        AmpleDocument model = session.Parse(song);
        string[] editorOnly = [.. model.Diagnostics.Select(d => d.Code).Where(c => c is "AMP2013" or "AMP2014")];
        Assert.NotEmpty(editorOnly);
        IReadOnlyList<Diagnostic> shown = StudioSession.WithEditorRules(session.Check(song), model);
        Assert.Equal(editorOnly, shown.Select(d => d.Code).Where(c => c is "AMP2013" or "AMP2014"));   // each one once
    }
}
