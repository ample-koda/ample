using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.Projects;

namespace Ample.Cli.Tests;

public sealed class BuildContextTests : IDisposable
{
    private const string ImportSong = "composition \"t\" { ample 1  tempo 120  master-seed 3 }\nimport-audio a at 1 for 1 {\n  file NAME\n}\nmaster out {\n  from a.audio -> audio\n}\n";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-ctx-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static string Repo
    {
        get
        {
            return global::Ample.Testing.RepoRoot.Folder;
        }
    }

    private static string[] SpecArgs => ["--spec", Path.Combine(Repo, "spec"), "--docs", Path.Combine(Repo, "docs")];

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args, output);
        return (code, output.ToString());
    }

    private static void WriteWav(string path)
    {
        byte[] data = new byte[8820 * 2];
        for (int i = 0; i < 8820; i++) BitConverter.GetBytes((short)(Math.Sin(i * 0.05) * 8000)).CopyTo(data, i * 2);
        using MemoryStream ms = new();
        using BinaryWriter w = new(ms);
        w.Write("RIFF"u8); w.Write(36 + data.Length); w.Write("WAVE"u8); w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1);
        w.Write(44100); w.Write(88200); w.Write((short)2); w.Write((short)16); w.Write("data"u8); w.Write(data.Length); w.Write(data);
        File.WriteAllBytes(path, ms.ToArray());
    }

    private static Dictionary<string, string> Snapshot(string root) => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
        .ToDictionary(f => Path.GetRelativePath(root, f), f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))), StringComparer.Ordinal);

    private string Project(string name = "p")
    {
        string project = Path.Combine(folder, name);
        Assert.Equal(0, Run("new", project).Code);
        WriteWav(Path.Combine(project, "a.wav"));
        File.WriteAllText(Path.Combine(project, "song.amplet"), ImportSong.Replace("NAME", "a.wav", StringComparison.Ordinal));
        return project;
    }

    [Fact]
    public void A_file_next_to_the_song_is_read_through_root_and_nothing_is_written_there()
    {
        string plain = Path.Combine(folder, "plain");
        Directory.CreateDirectory(plain);
        WriteWav(Path.Combine(plain, "a.wav"));
        File.WriteAllText(Path.Combine(plain, "song.amplet"), ImportSong.Replace("NAME", "a.wav", StringComparison.Ordinal));
        Dictionary<string, string> before = Snapshot(plain);
        (int code, string text) = Run(["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "o.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        Assert.True(File.Exists(Path.Combine(folder, "o.wav")));
        Assert.Equal(before, Snapshot(plain));
    }

    [Fact]
    public void A_loaded_project_is_byte_identical_after_a_build()
    {
        string project = Project();
        Dictionary<string, string> before = Snapshot(project);
        (int code, string text) = Run(["build", Path.Combine(project, "song.amplet"), "--root", project, "--out", Path.Combine(folder, "o.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        Assert.Equal(before, Snapshot(project));
        Assert.False(File.Exists(Path.Combine(project, "ample.lock")));
    }

    [Fact]
    public void A_linked_sub_folder_of_the_files_is_read_and_the_source_folder_is_byte_identical_after_the_build()
    {
        string plain = Path.Combine(folder, "linked");
        Directory.CreateDirectory(Path.Combine(plain, "samples", "deep"));
        WriteWav(Path.Combine(plain, "samples", "deep", "a.wav"));
        File.WriteAllText(Path.Combine(plain, "song.amplet"), ImportSong.Replace("NAME", "samples/deep/a.wav", StringComparison.Ordinal));
        Dictionary<string, string> before = Snapshot(plain);
        (int code, string text) = Run(["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "l.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        Assert.Equal(before, Snapshot(plain));
    }

    [Fact]
    public async Task A_write_through_a_link_of_the_stage_into_the_source_folder_is_found_after_the_build()
    {
        string plain = Path.Combine(folder, "guard");
        Directory.CreateDirectory(Path.Combine(plain, "samples"));
        WriteWav(Path.Combine(plain, "samples", "a.wav"));
        string song = Path.Combine(plain, "song.amplet");
        File.WriteAllText(song, ImportSong.Replace("NAME", "samples/a.wav", StringComparison.Ordinal));
        using BuildContext context = await BuildContext.OpenAsync(new ContextRequest(song, null, plain, false, [], [], null, null, null, true), CancellationToken.None);
        context.VerifyUntouched();
        Assert.True(Directory.Exists(Path.Combine(context.ReadRoot, "samples")));
        File.WriteAllText(Path.Combine(context.ReadRoot, "samples", "written.txt"), "x");
        AmpleException ex = Assert.Throws<AmpleException>(context.VerifyUntouched);
        Assert.Equal("AMP5496", ex.DiagnosticCode);
        Assert.Contains("written.txt", ex.Message, StringComparison.Ordinal);
    }

    // --cache t/cache for t/song.amplet: the build writes its takes there itself. Anything else in the folder, also beside the takes, is still found
    [Fact]
    public async Task A_cache_inside_the_folder_of_the_song_is_written_by_the_build_and_the_rest_is_still_checked()
    {
        string plain = Path.Combine(folder, "own-cache"), cache = Path.Combine(plain, "cache");
        Directory.CreateDirectory(plain);
        WriteWav(Path.Combine(plain, "a.wav"));
        string song = Path.Combine(plain, "song.amplet");
        File.WriteAllText(song, ImportSong.Replace("NAME", "a.wav", StringComparison.Ordinal));
        foreach (int run in new[] { 1, 2 })
        {
            (int code, string text) = Run(["build", song, "--cache", cache, "--out", Path.Combine(plain, $"x{run}.wav"), .. SpecArgs]);
            Assert.True(code == 0, text);
        }

        using BuildContext context = await BuildContext.OpenAsync(new ContextRequest(song, null, plain, false, [], [], null, null, cache, true), CancellationToken.None);
        File.WriteAllText(Path.Combine(cache, ".ample", "take.txt"), "x");
        context.VerifyUntouched();
        File.WriteAllText(Path.Combine(cache, "written.txt"), "x");
        Assert.Contains("written.txt", Assert.Throws<AmpleException>(context.VerifyUntouched).Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_folder_of_the_files_itself_is_no_cache()
    {
        string plain = Path.Combine(folder, "same");
        Directory.CreateDirectory(plain);
        string song = Path.Combine(plain, "song.amplet");
        File.WriteAllText(song, ImportSong.Replace("NAME", "a.wav", StringComparison.Ordinal));
        ContextRequest request = new(song, null, plain, false, [], [], null, null, Path.Combine(plain, "x", ".."), true);
        AmpleException ex = await Assert.ThrowsAsync<AmpleException>(async () => await BuildContext.OpenAsync(request, CancellationToken.None));
        Assert.Contains("--cache", ex.Message, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(plain, ".ample")));
    }

    [Fact]
    public async Task A_change_in_a_folder_folder_during_the_build_is_found_afterwards()
    {
        string plain = Path.Combine(folder, "guard-folder");
        Directory.CreateDirectory(plain);
        string sounds = Path.Combine(folder, "guard-sounds");
        Directory.CreateDirectory(sounds);
        WriteWav(Path.Combine(sounds, "a.wav"));
        string song = Path.Combine(plain, "song.amplet");
        File.WriteAllText(song, ImportSong.Replace("NAME", "snd/a.wav", StringComparison.Ordinal));
        ContextRequest request = new(song, null, plain, false, [], [], null, null, null, true) { Folders = ["snd=" + sounds] };
        using BuildContext context = await BuildContext.OpenAsync(request, CancellationToken.None);
        context.VerifyUntouched();
        File.WriteAllText(Path.Combine(sounds, "written.txt"), "x");
        AmpleException ex = Assert.Throws<AmpleException>(context.VerifyUntouched);
        Assert.Equal("AMP5496", ex.DiagnosticCode);
        Assert.Contains("written.txt", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_virtual_file_is_read_and_without_it_the_build_fails()
    {
        string plain = Path.Combine(folder, "v");
        Directory.CreateDirectory(plain);
        string other = Path.Combine(folder, "elsewhere.wav");
        WriteWav(other);
        File.WriteAllText(Path.Combine(plain, "song.amplet"), ImportSong.Replace("NAME", "virtual/v.wav", StringComparison.Ordinal));
        string[] common = ["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "v.wav"), .. SpecArgs];
        (int code, string text) = Run([.. common, "--file", "virtual/v.wav=" + other]);
        Assert.True(code == 0, text);
        Assert.NotEqual(0, Run(common).Code);
        Assert.Single(Directory.GetFileSystemEntries(plain));
    }

    [Fact]
    public void Save_project_makes_a_project_that_builds_with_the_files_the_song_used_and_refuses_a_folder_that_is_not_empty()
    {
        string project = Project();
        Dictionary<string, string> before = Snapshot(project);
        string saved = Path.Combine(folder, "saved");
        string[] songArgs = ["build", Path.Combine(project, "song.amplet")];
        (int code, string text) = Run([.. songArgs, "--root", project, "--set", "strict=true", "--save-project", saved, "--out", Path.Combine(folder, "o.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        Assert.True(File.Exists(Path.Combine(saved, "a.wav")));
        Assert.True(File.Exists(Path.Combine(saved, "song.amplet")));
        Assert.True(ProjectFile.Parse(File.ReadAllText(Path.Combine(saved, ".ample", "project.json"))).Settings.Strict);
        Assert.Equal(before, Snapshot(project));
        (code, text) = Run(["build", Path.Combine(saved, "song.amplet"), "--project", saved, "--out", Path.Combine(folder, "o2.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        (code, text) = Run(["build", Path.Combine(project, "song.amplet"), "--root", project, "--save-project", saved, "--out", Path.Combine(folder, "o3.wav"), .. SpecArgs]);
        Assert.NotEqual(0, code);
        Assert.Contains("AMP5495", text, StringComparison.Ordinal);
    }

    [Fact]
    public void A_setting_on_the_command_line_is_the_setting_in_project_json_and_the_default_is_the_same_as_leaving_it_out()
    {
        string project = Project();
        string baseJson = File.ReadAllText(Path.Combine(project, ".ample", "project.json"));
        JsonObject withFile = (JsonObject)JsonNode.Parse(baseJson)!;
        withFile["settings"] ??= new JsonObject();
        ((JsonObject)withFile["settings"]!)["strict"] = true;
        ((JsonObject)withFile["settings"]!)["limits"] = new JsonObject { ["oscillators"] = "4" };
        string viaCommandLine = BuildContext.Apply(baseJson, new JsonObject { ["strict"] = true, ["limits"] = new JsonObject { ["oscillators"] = "4" } });
        Assert.Equal(ProjectFile.Serialize(ProjectFile.Parse(withFile.ToJsonString())), ProjectFile.Serialize(ProjectFile.Parse(viaCommandLine)));
        string withDefault = BuildContext.Apply(baseJson, new JsonObject { ["strict"] = false });
        Assert.Equal(ProjectFile.Serialize(ProjectFile.Parse(baseJson)), ProjectFile.Serialize(ProjectFile.Parse(withDefault)));
        (int code, string text) = Run(["build", Path.Combine(project, "song.amplet"), "--root", project, "--set", "colour=red", "--out", Path.Combine(folder, "o.wav"), .. SpecArgs]);
        Assert.NotEqual(0, code);
        Assert.Contains("AMP5494", text, StringComparison.Ordinal);
        string[] both = ["build", Path.Combine(project, "song.amplet"), "--project", project, "--set", "strict=true", "--out", Path.Combine(folder, "o.wav")];
        Assert.Contains("AMP5492", Run([.. both, .. SpecArgs]).Output, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("../a.wav")]
    [InlineData("a/../../b.wav")]
    [InlineData("a/../b.wav")]
    [InlineData("..")]
    [InlineData("./a.wav")]
    [InlineData("/etc/x.wav")]
    [InlineData("\\a.wav")]
    [InlineData("a\\b.wav")]
    [InlineData("C:/x.wav")]
    [InlineData("C:x.wav")]
    [InlineData("c:\\x.wav")]
    [InlineData("%2e%2e/x.wav")]
    [InlineData("a/%2e%2e/x.wav")]
    [InlineData("a%5cb.wav")]
    [InlineData(".ample/takes/x")]
    [InlineData(".AMPLE/x")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("a//b.wav")]
    [InlineData("a/")]
    [InlineData("CON")]
    [InlineData("a/NUL.wav")]
    [InlineData("a\0b.wav")]
    [InlineData("a:b.wav")]
    [InlineData("\\\\server\\share\\x.wav")]
    public void A_name_of_a_virtual_file_that_is_not_a_plain_relative_path_is_refused(string name)
    {
        AmpleException ex = Assert.Throws<AmpleException>(() => BuildContext.CheckVirtualName(name));
        Assert.Equal("AMP5493", ex.DiagnosticCode);
    }

    [Theory]
    [InlineData("kick.wav")]
    [InlineData("samples/kick.wav")]
    [InlineData("a/b/c d.wav")]
    public void A_plain_relative_name_is_allowed(string name) => Assert.Equal(name, BuildContext.CheckVirtualName(name));

    private string FolderSong(string name, string file)
    {
        string plain = Path.Combine(folder, name);
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "song.amplet"), ImportSong.Replace("NAME", file, StringComparison.Ordinal));
        return plain;
    }

    [Fact]
    public void A_virtual_folder_is_read_through_the_same_check_and_nothing_is_written_into_it_or_the_files_folder()
    {
        string plain = FolderSong("vf", "snd/deep/a.wav");
        string sounds = Path.Combine(folder, "sounds-vf");
        Directory.CreateDirectory(Path.Combine(sounds, "deep"));
        WriteWav(Path.Combine(sounds, "deep", "a.wav"));
        Dictionary<string, string> before = Snapshot(sounds), beforeRoot = Snapshot(plain);
        string[] common = ["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "vf.wav"), .. SpecArgs];
        (int code, string text) = Run([.. common, "--folder", "snd=" + sounds]);
        Assert.True(code == 0, text);
        Assert.NotEqual(0, Run(common).Code);
        Assert.Equal(before, Snapshot(sounds));
        Assert.Equal(beforeRoot, Snapshot(plain));
    }

    [Theory]
    [InlineData("snd/../outside.wav")]
    [InlineData("snd/./../outside.wav")]
    [InlineData("snd/deep/../../outside.wav")]
    [InlineData("snd/..\\outside.wav")]
    [InlineData("snd\\..\\outside.wav")]
    [InlineData("snd/%2e%2e/outside.wav")]
    [InlineData("snd/%2E%2E%2Foutside.wav")]
    [InlineData("snd//outside.wav")]
    [InlineData("snd/C:/outside.wav")]
    [InlineData("SND/a.wav")]
    [InlineData("snd/link/outside.wav")]
    public void A_virtual_folder_cannot_be_left_by_any_spelling_or_a_link(string name)
    {
        string plain = FolderSong("vfe-" + Math.Abs(name.GetHashCode(StringComparison.Ordinal)), name);
        string sounds = Path.Combine(folder, "sounds-e-" + Math.Abs(name.GetHashCode(StringComparison.Ordinal)));
        Directory.CreateDirectory(Path.Combine(sounds, "deep"));
        WriteWav(Path.Combine(sounds, "a.wav"));
        string outside = Path.Combine(folder, "outside-" + Math.Abs(name.GetHashCode(StringComparison.Ordinal)));
        Directory.CreateDirectory(outside);
        WriteWav(Path.Combine(outside, "outside.wav"));
        WriteWav(Path.Combine(Path.GetDirectoryName(sounds)!, "outside.wav"));
        if (name == "snd/link/outside.wav") TestLinks.Folder(Path.Combine(sounds, "link"), outside);   // a junction on Windows, a symbolic link elsewhere
        (int code, string text) = Run(["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "e.wav"), .. SpecArgs, "--folder", "snd=" + sounds]);
        string link = Path.Combine(sounds, "link");
        if (Directory.Exists(link)) Directory.Delete(link, false);
        Assert.NotEqual(0, code);
        Assert.False(File.Exists(Path.Combine(folder, "e.wav")), text);
    }

    [Fact]
    public void A_packs_folder_finds_a_pack_that_is_nowhere_else_and_is_not_written()
    {
        string plain = Path.Combine(folder, "pk");
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "song.amplet"),
            "composition \"t\" { ample 1  tempo 120  master-seed 3 }\ndrums d at 1 for 1 {\n  pattern kick:x...x...\n  kit pack:free/zz-cli-test/kit\n}\nmaster out {\n  from d.audio -> audio\n}\n");
        string packs = Path.Combine(folder, "extra-packs");
        string kit = Path.Combine(packs, "free", "zz-cli-test", "kit");
        Directory.CreateDirectory(kit);
        WriteWav(Path.Combine(kit, "kick.wav"));
        Dictionary<string, string> before = Snapshot(packs), beforeRoot = Snapshot(plain);
        string[] common = ["build", Path.Combine(plain, "song.amplet"), "--root", plain, "--out", Path.Combine(folder, "pk.wav"), .. SpecArgs];
        Assert.Equal(0, Run(common).Code);   // a kit that is not found falls back to the built-in sound
        byte[] without = File.ReadAllBytes(Path.Combine(folder, "pk.wav"));
        (int code, string text) = Run([.. common, "--packs", packs]);
        Assert.True(code == 0, text);
        Assert.NotEqual(without, File.ReadAllBytes(Path.Combine(folder, "pk.wav")));
        Assert.Equal(before, Snapshot(packs));
        Assert.Equal(beforeRoot, Snapshot(plain));
    }

    [Fact]
    public void A_pack_folder_above_the_program_or_above_the_project_is_never_searched()
    {
        string above = Path.Combine(folder, "above");
        string project = Path.Combine(above, "inner", "project");
        Directory.CreateDirectory(Path.Combine(above, "audio-packs"));
        Directory.CreateDirectory(project);
        IReadOnlyList<string> folders = Ample.Audio.IO.AmpleHome.PackFolders(Path.Combine(folder, "home"), null, project);
        Assert.DoesNotContain(Path.Combine(above, "audio-packs"), folders);
        Assert.Contains(Path.Combine(project, "audio-packs"), folders);
    }

    // plan/takebank step 2: two builds never write one takebank; the second is refused with the holder's name, never a disk I/O error halfway
    [Fact]
    public async Task A_second_build_on_a_cache_that_a_running_build_holds_is_refused_before_it_writes()
    {
        string plain = Path.Combine(folder, "plain");
        Directory.CreateDirectory(plain);
        WriteWav(Path.Combine(plain, "a.wav"));
        string song = Path.Combine(plain, "song.amplet");
        File.WriteAllText(song, ImportSong.Replace("NAME", "a.wav", StringComparison.Ordinal));
        string cache = Path.Combine(folder, "cache");
        (int code, string text) = Run(["build", song, "--cache", cache, "--out", Path.Combine(folder, "o.wav"), .. SpecArgs]);
        Assert.True(code == 0, text);
        Dictionary<string, string> before = Snapshot(Path.Combine(cache, ".ample", "data"));

        using (InstanceLock held = await InstanceLock.AcquireAsync(new Ample.Audio.IO.PhysicalFileSystem(), new Ample.Audio.IO.SystemClock(), cache))
        {
            File.AppendAllText(song, "# changed\n");
            (code, text) = Run(["build", song, "--cache", cache, "--out", Path.Combine(folder, "o2.wav"), .. SpecArgs]);
        }

        Assert.Equal(1, code);
        Assert.Contains("AMP5204", text, StringComparison.Ordinal);
        Assert.DoesNotContain("SQLite", text, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(folder, "o2.wav")));
        Assert.Equal(before, Snapshot(Path.Combine(cache, ".ample", "data")));
    }

    [Fact]
    public void The_three_loaders_use_the_one_shared_project_finder()
    {
        string cli = Path.Combine(Repo, "src", "Ample.Cli");
        foreach (string file in new[] { "BuildCommands.cs", "ControlCommands.cs", "DapCommands.cs" })
        {
            string text = File.ReadAllText(Path.Combine(cli, file));
            Assert.DoesNotContain("static string FindProject(", text, StringComparison.Ordinal);
            Assert.Contains("BuildContext.", text, StringComparison.Ordinal);
        }
    }
}
