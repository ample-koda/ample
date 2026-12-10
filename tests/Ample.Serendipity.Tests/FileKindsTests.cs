using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>What a dropped file makes (web/lib/file-kinds.mjs) and where a file from outside goes: only inside the project, never over a file.</summary>
public sealed class FileKindsTests
{
    private static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return dir ?? throw new DirectoryNotFoundException("spec");
    }

    [Theory]
    [InlineData("song/a.MID", "midi")]
    [InlineData("x.wav", "audio")]
    [InlineData("x.flac", "audio")]
    [InlineData("gm.sf2", "soundfont")]
    [InlineData("words.lrc", "lyrics")]
    [InlineData("beat.ampleseq", "sequence")]
    [InlineData("a.amplet", "song")]
    [InlineData("noext", null)]
    [InlineData("x.exe", null)]
    public void A_path_has_the_kind_of_its_extension(string path, string? id) => Assert.Equal(id, FileKinds.KindOf(path)?.Id);

    [Fact]
    public void A_folder_is_a_kit_and_each_kind_finds_its_own_block_first()
    {
        Assert.Equal("folder", FileKinds.KindOf("kits/808", isFolder: true)!.Id);
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(RepoRoot()).LoadSpecData();
        foreach (string id in new[] { "midi", "audio", "soundfont", "lyrics", "folder" })
        {
            FileKindInfo kind = FileKinds.All.First(k => k.Id == id);
            IReadOnlyList<(string Block, string Param)> blocks = FileKinds.BlocksFor(kind, spec.Templates.Values);
            Assert.NotEmpty(blocks);
            Assert.Equal(kind.Block, blocks[0].Block);
        }

        Assert.Empty(FileKinds.BlocksFor(FileKinds.KindOf("a.amplet"), spec.Templates.Values));
    }

    [Theory]
    [InlineData("assets/x.mid", "assets/x.mid")]
    [InlineData("my file.wav", "\"my file.wav\"")]
    [InlineData("a\"b.wav", "\"a\\u0022b.wav\"")]
    public void A_path_value_is_quoted_only_when_it_needs_it(string path, string value) => Assert.Equal(value, FileKinds.FormatValue(path));

    [Fact]
    public void Only_a_path_inside_the_project_has_a_project_path()
    {
        string root = Directory.CreateTempSubdirectory("ample-kinds-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            Assert.Equal("assets/x.mid", FileKinds.ProjectPath(root, Path.Combine(root, "assets", "x.mid")));
            Assert.Equal("assets/x.mid", FileKinds.ProjectPath(root + Path.DirectorySeparatorChar, Path.Combine(root, "assets", ".", "x.mid")));
            Assert.Null(FileKinds.ProjectPath(root, Path.Combine(root, "..", "x.mid")));
            Assert.Null(FileKinds.ProjectPath(root, Path.Combine(root, "assets", "..", "..", "x.mid")));
            Assert.Null(FileKinds.ProjectPath(root, root + "-other" + Path.DirectorySeparatorChar + "x.mid"));   // a neighbour whose name starts with the root's
            Assert.Null(FileKinds.ProjectPath(root, root));
            Assert.Null(FileKinds.ProjectPath(root, @"C:\Windows\x.mid"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void A_file_from_outside_goes_to_the_folder_of_its_kind_under_a_safe_free_name()
    {
        string root = Directory.CreateTempSubdirectory("ample-kinds-").FullName;
        try
        {
            FileKindInfo midi = FileKinds.KindOf("a.mid")!;
            string first = FileKinds.CopyTarget(root, midi, "My Song!.MID")!;
            Assert.Equal(Path.Combine(root, "assets", "midi", "My-Song.mid"), first);
            Directory.CreateDirectory(Path.GetDirectoryName(first)!);
            File.WriteAllText(first, "x");
            Assert.Equal(Path.Combine(root, "assets", "midi", "My-Song-2.mid"), FileKinds.CopyTarget(root, midi, "My Song!.mid"));
            Assert.Equal(Path.Combine(root, "assets", "midi", "file.mid"), FileKinds.CopyTarget(root, midi, "...mid"));
            Assert.Equal(Path.Combine(root, "assets", "midi", "evil.mid"), FileKinds.CopyTarget(root, midi, @"..\..\evil.mid"));
            Assert.Null(FileKinds.CopyTarget(root, midi, "a.exe"));   // the extension must be one of the kind
            Assert.Equal(Path.Combine(root, "samples", "gm.sf2"), FileKinds.CopyTarget(root, FileKinds.KindOf("gm.sf2")!, "gm.sf2"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }

    // a junction needs no rights on Windows (a symlink does); pwsh makes it, with a fixed command and the paths in the environment
    internal static bool MakeJunction(string link, string target)
    {
        System.Diagnostics.ProcessStartInfo start = new("pwsh") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string arg in new[] { "-NoProfile", "-NonInteractive", "-Command", "New-Item -ItemType Junction -Path $env:AMPLE_LINK -Target $env:AMPLE_TARGET | Out-Null" })
        {
            start.ArgumentList.Add(arg);
        }

        start.Environment["AMPLE_LINK"] = link;
        start.Environment["AMPLE_TARGET"] = target;
        try
        {
            using System.Diagnostics.Process? run = System.Diagnostics.Process.Start(start);
            if (run is null) return false;
            run.WaitForExit(60_000);
            return Directory.Exists(link) && new DirectoryInfo(link).LinkTarget is not null;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    [Fact]
    public void A_junction_inside_the_project_that_leads_out_is_outside()
    {
        string root = Directory.CreateTempSubdirectory("ample-kinds-").FullName;
        string outside = Directory.CreateTempSubdirectory("ample-out-").FullName;
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "assets"));
            string link = Path.Combine(root, "assets", "midi");
            if (!MakeJunction(link, outside)) return;   // no pwsh here: nothing to check
            Assert.Null(FileKinds.ProjectPath(root, Path.Combine(link, "x.mid")));
            Assert.Null(FileKinds.CopyTarget(root, FileKinds.KindOf("a.mid")!, "x.mid"));
        }
        catch (IOException)
        {
            // making a link needs developer mode or elevation on Windows; without it there is nothing to check here
        }
        catch (UnauthorizedAccessException)
        {
        }
        finally
        {
            if (Directory.Exists(Path.Combine(root, "assets", "midi"))) Directory.Delete(Path.Combine(root, "assets", "midi"));
            Directory.Delete(root, recursive: true);
            Directory.Delete(outside, recursive: true);
        }
    }
}
