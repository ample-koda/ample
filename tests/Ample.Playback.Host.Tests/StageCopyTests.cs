using System.Security.Cryptography;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Playback.Host.Files;
using Ample.Storage.Projects;

namespace Ample.Playback.Host.Tests;

/// <summary>
/// A song plays in place, read-only: the stage in temp holds only what the build writes, every file is read from the song's folder through the engine's read folder,
/// and a killed host's copies are swept (review at take-over, 2026-12-21, PLAN.md items 1, 3 and 4).
/// </summary>
public class StageCopyTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();
    private readonly List<string> links = [];

    public void Dispose()
    {
        // the link only (a recursive delete of the folder refuses a junction); a link that was never made is passed over
        foreach (string link in links.Where(l => new DirectoryInfo(l).LinkTarget is not null || Directory.Exists(l))) Directory.Delete(link);
        Fakes.Delete(work);
        GC.SuppressFinalize(this);
    }

    /// <summary>A folder that shows another folder: a junction on Windows (no special rights needed), a symbolic link elsewhere.</summary>
    /// <param name="link">The new folder.</param>
    /// <param name="target">The folder it shows.</param>
    /// <returns>Whether the link was made.</returns>
    private static bool MakeLink(string link, string target)
    {
        if (OperatingSystem.IsWindows()) return Junction.TryCreate(link, target);
        Directory.CreateSymbolicLink(link, target);
        return Directory.Exists(link);
    }

    private string Stage => Path.Combine(work, "stage");

    // every file and folder under the root with its bytes, so a test sees any write, also an empty folder
    private static SortedDictionary<string, string> Snapshot(string root)
    {
        SortedDictionary<string, string> all = new(StringComparer.Ordinal);
        foreach (string entry in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
        {
            string relative = Path.GetRelativePath(root, entry);
            all[relative] = File.Exists(entry) ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(entry))) : "dir";
        }

        return all;
    }

    private string MakeProject(string song)
    {
        string project = Path.Combine(work, "p");
        Directory.CreateDirectory(Path.Combine(project, ProjectLayout.AmpleFolder));
        File.WriteAllText(Path.Combine(project, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile), "{\"id\":\"x\"}");
        Directory.CreateDirectory(Path.Combine(project, "songs"));
        Directory.CreateDirectory(Path.Combine(project, "samples"));
        File.WriteAllBytes(Path.Combine(project, "samples", "kick.wav"), [1, 2, 3]);
        File.WriteAllBytes(Path.Combine(project, "samples", "unused.wav"), [4, 5, 6]);
        Directory.CreateDirectory(Path.Combine(project, "components"));
        File.WriteAllText(Path.Combine(project, "components", "pad.amplet"), "component pad {\n  file samples/pad.wav\n}\n");
        File.WriteAllBytes(Path.Combine(project, "samples", "pad.wav"), [9]);
        File.WriteAllText(Path.Combine(project, "songs", "s.amplet"), song);
        return project;
    }

    // the files of the stage itself, without its private folder: what the player made in temp
    private static string[] StageFiles(string root) =>
        [.. Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(root, f).Replace('\\', '/'))
            .Where(f => !f.StartsWith(ProjectLayout.AmpleFolder + "/", StringComparison.Ordinal))];

    [Fact]
    public async Task A_song_inside_a_project_reads_the_project_in_place_and_writes_only_in_temp()
    {
        string project = MakeProject("ample 2\nsampler s {\n  file \"samples/kick.wav\"\n}\n");
        SortedDictionary<string, string> before = Snapshot(project);
        string root;
        using (PreparedSong prepared = await PlaybackOpener.PrepareAsync(Path.Combine(project, "songs", "s.amplet"), Stage, CancellationToken.None))
        {
            root = prepared.Root;
            Assert.NotEqual(project, root);
            Assert.StartsWith(Path.GetFullPath(Stage), root, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(Path.GetFullPath(project), prepared.ReadsFrom);
            Assert.Empty(StageFiles(root));   // nothing of the project is copied
            Assert.Equal(Path.Combine(project, "samples", "kick.wav"), Ample.Audio.Engine.EngineFiles.Resolve(root, "samples/kick.wav"));
            Assert.Equal(Path.Combine(project, "components", "pad.amplet"), Ample.Audio.Engine.EngineFiles.Resolve(root, "components/pad.amplet"));
            Assert.Empty(prepared.Warnings);
        }

        Assert.False(Directory.Exists(Path.GetDirectoryName(root)));
        Assert.Equal(root, Ample.Audio.Engine.EngineFiles.ReadRootOf(root));   // the read folder ends with the stage
        Assert.Equal(before, Snapshot(project));
    }

    [Theory]
    [InlineData("../outside.wav", "AMP5201")]
    [InlineData("C:/x/abs.wav", "AMP5202")]   // the colon is refused before the path is looked at
    [InlineData("/x/abs.wav", "AMP5201")]
    [InlineData(".ample/project.json", "AMP5202")]
    [InlineData("./.AMPLE/project.json", "AMP5202")]
    [InlineData("sub/../../outside.wav", "AMP5201")]
    public async Task A_loose_song_reads_only_inside_its_folder(string name, string code)
    {
        string folder = Path.Combine(work, "loose");
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        Directory.CreateDirectory(Path.Combine(folder, ".ample"));
        File.WriteAllText(Path.Combine(folder, ".ample", "project.json"), "{}");
        File.WriteAllBytes(Path.Combine(folder, "sub", "hat.wav"), [7]);
        File.WriteAllBytes(Path.Combine(work, "outside.wav"), [9]);
        string song = Path.Combine(folder, "a.amplet");
        File.WriteAllText(song, "ample 2\nsampler s { file sub/hat.wav }\n");
        SortedDictionary<string, string> before = Snapshot(folder);
        using (PreparedSong prepared = await PlaybackOpener.PrepareAsync(song, Stage, CancellationToken.None))
        {
            Assert.Equal(Path.Combine(folder, "sub", "hat.wav"), Ample.Audio.Engine.EngineFiles.Resolve(prepared.Root, "sub/hat.wav"));
            AmpleException refused = Assert.Throws<AmpleException>(() => Ample.Audio.Engine.EngineFiles.Resolve(prepared.Root, name));
            Assert.Equal(code, refused.DiagnosticCode);
            Assert.Empty(StageFiles(prepared.Root));
        }

        Assert.Equal(before, Snapshot(folder));
    }

    [Fact]
    public async Task An_sfz_and_its_samples_are_read_in_place_and_bounded_by_the_folder_of_the_song()
    {
        string folder = Path.Combine(work, "downloads");
        Directory.CreateDirectory(Path.Combine(folder, "keys"));
        Directory.CreateDirectory(Path.Combine(folder, "samples"));
        File.WriteAllText(Path.Combine(folder, "keys", "piano.sfz"), "<region> sample=../samples/c4.wav pitch_keycenter=60 lokey=0 hikey=127\n");
        File.WriteAllBytes(Path.Combine(folder, "samples", "c4.wav"), [1, 2, 3]);
        string song = Path.Combine(folder, "a.amplet");
        File.WriteAllText(song, "ample 2\nsampler s { sfz keys/piano.sfz }\n");
        using PreparedSong prepared = await PlaybackOpener.PrepareAsync(song, Stage, CancellationToken.None);
        string sfz = Ample.Audio.Engine.EngineFiles.Resolve(prepared.Root, "keys/piano.sfz");
        Assert.Equal(Path.Combine(folder, "keys", "piano.sfz"), sfz);
        // the bound of the SFZ reader is the read folder, as for a project SFZ in the Studio
        IReadOnlyList<(string RelativePath, string Hash)> used =
            Ample.Audio.Engine.Sfz.SfzReader.UsedFiles(sfz, Ample.Audio.Engine.EngineFiles.ReadRootOf(prepared.Root), projectJail: true);
        Assert.Contains(used, u => u.RelativePath.Replace('\\', '/').EndsWith("samples/c4.wav", StringComparison.Ordinal));
        Assert.Empty(StageFiles(prepared.Root));
    }

    [Fact]
    public async Task A_file_reached_through_a_link_that_leads_out_is_refused()
    {
        string outside = Path.Combine(work, "elsewhere");
        Directory.CreateDirectory(outside);
        File.WriteAllBytes(Path.Combine(outside, "secret.wav"), [1]);
        string folder = Path.Combine(work, "loose");
        Directory.CreateDirectory(folder);
        links.Add(Path.Combine(folder, "linked"));
        Assert.True(MakeLink(links[^1], outside));
        string song = Path.Combine(folder, "a.amplet");
        File.WriteAllText(song, "ample 2\nsampler s { file linked/secret.wav }\n");
        using PreparedSong prepared = await PlaybackOpener.PrepareAsync(song, Stage, CancellationToken.None);
        Assert.Equal("AMP5203", Assert.Throws<AmpleException>(() => Ample.Audio.Engine.EngineFiles.Resolve(prepared.Root, "linked/secret.wav")).DiagnosticCode);
    }

    private string MakeStage(string name, bool withLock, TimeSpan age)
    {
        string dir = Path.Combine(Stage, name);
        Directory.CreateDirectory(Path.Combine(dir, "project"));
        File.WriteAllText(Path.Combine(dir, "project", "x.wav"), "x");
        if (withLock) File.WriteAllText(Path.Combine(dir, PlaybackOpener.LockName), string.Empty);
        Directory.SetCreationTimeUtc(dir, DateTime.UtcNow - age);
        return dir;
    }

    [Fact]
    public async Task The_sweep_removes_what_a_killed_host_left_and_keeps_every_stage_in_use()
    {
        string hex = new('a', 32);
        string left = MakeStage("ample-vlc-" + hex, withLock: true, TimeSpan.Zero);                                  // its host is gone: nobody holds the lock
        string oldNoLock = MakeStage("ample-vlc-" + new string('b', 32), withLock: false, TimeSpan.FromHours(2));
        string newNoLock = MakeStage("ample-vlc-" + new string('c', 32), withLock: false, TimeSpan.Zero);           // may be being made right now
        string otherName = MakeStage("ample-vlc-" + new string('e', 31) + "g", withLock: false, TimeSpan.FromHours(2));   // not the shape a host makes
        string otherTool = MakeStage("ample-vlc-tests-x", withLock: false, TimeSpan.FromHours(2));
        string target = Path.Combine(work, "target");
        Directory.CreateDirectory(target);
        File.WriteAllText(Path.Combine(target, "keep.txt"), "k");
        string link = Path.Combine(Stage, "ample-vlc-" + new string('d', 32));
        links.Add(link);
        Assert.True(MakeLink(link, target));

        using PreparedSong inUse = await PlaybackOpener.PrepareAsync(WriteLooseSong(), Stage, CancellationToken.None);
        string held = Path.GetDirectoryName(inUse.Root)!;

        Assert.Equal(2, PlaybackOpener.SweepStages(Stage));
        Assert.False(Directory.Exists(left));
        Assert.False(Directory.Exists(oldNoLock));
        Assert.True(Directory.Exists(newNoLock));
        Assert.True(Directory.Exists(otherName));
        Assert.True(Directory.Exists(otherTool));
        Assert.True(File.Exists(Path.Combine(target, "keep.txt")));   // a link is never followed or removed
        Assert.True(File.Exists(Path.Combine(held, PlaybackOpener.LockName)));
        Assert.True(Directory.Exists(inUse.Root));
    }

    [Fact]
    public void The_sweep_of_a_folder_that_does_not_exist_is_nothing()
    {
        Assert.Equal(0, PlaybackOpener.SweepStages(Path.Combine(work, "none")));
    }

    private string WriteLooseSong()
    {
        string folder = Path.Combine(work, "song");
        Directory.CreateDirectory(folder);
        string song = Path.Combine(folder, "a.amplet");
        File.WriteAllText(song, "ample 2\n");
        return song;
    }
}
