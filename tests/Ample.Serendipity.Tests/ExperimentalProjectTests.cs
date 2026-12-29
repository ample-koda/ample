using System.IO;
namespace Ample.Serendipity.Tests;

/// <summary>The experimental list of the project settings reaches the native Studio: the same diagnostics as the command line parse of the same project.</summary>
[Collection("Experimental syntax (process-wide AMPLE_EXPERIMENTAL)")]
public sealed class ExperimentalProjectTests : IDisposable
{
    private const string Song = "composition \"x\" { ample 1  tempo 100  master-seed 1 }\n\nfilter f {\n  model ladder\n  cutoff 800 Hz\n}\n";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-experimental-" + Guid.NewGuid().ToString("N"));

    // the classes of this collection set the process-wide variable; this one needs it off (the thread-static override does not follow an await to another thread)
    private readonly string? variableBefore = Environment.GetEnvironmentVariable("AMPLE_EXPERIMENTAL");

    public ExperimentalProjectTests() => Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", null);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_EXPERIMENTAL", variableBefore);
        TestFolders.DeleteWhenFree(folder);
    }

    private async Task<string> MakeProjectAsync(string[] experimental)
    {
        string root = Path.Combine(folder, "p" + experimental.Length);
        Directory.CreateDirectory(root);
        using (await Ample.Storage.Projects.ProjectStore.CreateAsync(new Ample.Audio.IO.PhysicalFileSystem(), new Ample.Audio.IO.SystemClock(),
            new Ample.Audio.IO.GuidV7Generator(), root, "p", null, CancellationToken.None))
        {
        }

        string file = Path.Combine(root, ".ample", "project.json");
        Ample.Storage.Projects.ProjectManifest manifest = Ample.Storage.Projects.ProjectFile.Parse(File.ReadAllText(file));
        File.WriteAllText(file, Ample.Storage.Projects.ProjectFile.Serialize(manifest with { Settings = manifest.Settings with { Experimental = experimental } }));
        return root;
    }

    private static string[] Codes(IEnumerable<Ample.Language.Diagnostic> found) => [.. found.Select(d => d.Code).Order(StringComparer.Ordinal)];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_studio_parse_and_the_command_line_parse_give_the_same_diagnostics(bool on)
    {
        using IDisposable none = Ample.Language.SyntaxGate.UseVariable(string.Empty);   // the environment variable is off
        string root = await MakeProjectAsync(on ? ["sections"] : []);
        using StudioSession session = await StudioSession.OpenAsync(root, StudioSession.FindAmpleRoot());
        string[] studio = Codes(session.Parse(Song).Diagnostics);
        using Ample.Engine.Modules.ModuleService modules = Ample.Engine.Modules.ModuleService.WithUserLibrary(root, new Ample.Audio.IO.SystemClock());
        string[] cli = Codes(modules.ParseExpanded(Song, session.Spec).Diagnostics);
        Assert.Equal(cli, studio);
        Assert.DoesNotContain(studio, c => c.StartsWith("AMP60", StringComparison.Ordinal));   // every feature ships (owner, 2026-12-10)
    }
}
