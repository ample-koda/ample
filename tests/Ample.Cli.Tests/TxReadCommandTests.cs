using System.Text.Json.Nodes;
using Ample.Audio.Engine;
using Ample.Storage.Package;
using Ample.Storage.Projects;

namespace Ample.Cli.Tests;

/// <summary><c>ample tx info</c>, <c>check</c>, <c>import</c>, <c>pending</c>, <c>finish</c> and <c>take-back</c>, through the command people type.</summary>
[Trait("Category", "Package")]
public sealed class TxReadCommandTests : IDisposable
{
    private const string Song = "composition \"x\" { ample 4  tempo 100  master-seed 1 }\nimport-audio a at 1 for 1 {\n  file audio/a.wav\n}\n"
        + "master out {\n  from a.audio -> audio\n}\n";
    private static readonly byte[] Sound = Wav.Encode(new short[2000], 44100);
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-tx-").FullName;

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args, output);
        return (code, output.ToString());
    }

    private static (int Code, JsonNode Json) RunJson(params string[] args)
    {
        (int code, string output) = Run([.. args, "--json"]);
        return (code, JsonNode.Parse(output)!);   // one object and nothing else
    }

    private string Package(string name = "in.ampletx", string songPlace = "in.amplet", params TxSource[] more)
    {
        string path = Path.Combine(folder, name);
        TxWriter.Write(path, "full", new JsonObject { ["project"] = new JsonObject { ["name"] = "Demo" } },
        [
            new TxSource(songPlace, AmpleTx.Roles.Song, "text/plain", songPlace, songPlace, Text: Song),
            new TxSource("audio/a.wav", AmpleTx.Roles.Source, "audio/wav", "a.wav", "audio/a.wav", Bytes: Sound), .. more,
        ]);
        return path;
    }

    private string Project()
    {
        string project = Path.Combine(folder, "project");
        Assert.Equal(0, Run("new", project).Code);
        return project;
    }

    // without the lock files: who opens a project for writing names itself there
    private static string[] Files(string root) =>
        [.. Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(Path.GetDirectoryName(f)) != "locks")
            .Select(f => $"{Path.GetRelativePath(root, f)} {Convert.ToHexString(File.ReadAllBytes(f))}").Order(StringComparer.Ordinal)];

    [Fact]
    public void Info_shows_what_is_in_a_package_and_in_a_zip_of_it()
    {
        string package = Package();
        foreach (string path in (string[])[package, TxPackage.Compress(package)])
        {
            (int code, string text) = Run("tx", "info", path);
            Assert.Equal(0, code);
            Assert.StartsWith(Path.GetFileName(path) + ": full package", text, StringComparison.Ordinal);
            Assert.Contains("audio/a.wav", text, StringComparison.Ordinal);
            (code, JsonNode json) = RunJson("tx", "info", path);
            Assert.Equal((0, "in.amplet", 2), (code, json["song"]!.GetValue<string>(), json["entries"]!.AsArray().Count));
        }
    }

    [Fact]
    public void A_name_out_of_a_package_does_not_steer_the_terminal()
    {
        string package = Package(more: new TxSource("audio/\u001b[31m\u202egpj.wav", AmpleTx.Roles.Source, "audio/wav", "b", "b", Bytes: Sound));
        foreach (string command in (string[])["info", "check"])
        {
            string text = Run("tx", command, package).Output;
            Assert.DoesNotContain('\u001b', text);
            Assert.DoesNotContain('\u202e', text);
        }

        Assert.Contains("audio/?[31m?gpj.wav", Run("tx", "info", package).Output, StringComparison.Ordinal);
    }

    [Fact]
    public void Check_names_every_damaged_file_and_gives_exit_code_1()
    {
        string package = Package(more: new TxSource("audio/b.wav", AmpleTx.Roles.Source, "audio/wav", "b.wav", "audio/b.wav", Bytes: [1, 2, 3]));
        Assert.Equal(0, Run("tx", "check", package).Code);
        string text = File.ReadAllText(package);
        string damaged = text.Replace(Convert.ToBase64String([1, 2, 3]), Convert.ToBase64String([1, 2, 4]), StringComparison.Ordinal)
            .Replace("|  file audio/a.wav", "|  file audio/b.wav", StringComparison.Ordinal);
        Assert.NotEqual(text, damaged);
        File.WriteAllText(package, damaged);
        (int code, JsonNode json) = RunJson("tx", "check", package);
        Assert.Equal((1, false), (code, json["ok"]!.GetValue<bool>()));
        string[] named = [.. json["damaged"]!.AsArray().Select(d => d!.GetValue<string>())];
        Assert.Equal(2, named.Length);
        Assert.All(named, n => Assert.StartsWith("AMP5423", n, StringComparison.Ordinal));
    }

    [Fact]
    public void Check_and_a_dry_run_write_nothing_in_the_project()
    {
        string package = Package(), project = Project();
        string[] before = Files(project);
        (int code, JsonNode json) = RunJson("tx", "check", package, "--project", project);
        Assert.Equal((0, "in.amplet"), (code, json["plan"]!["song"]!["to"]!.GetValue<string>()));
        Assert.Equal(0, Run("tx", "import", package, "--project", project, "--dry-run").Code);
        string fresh = Path.Combine(folder, "fresh");
        Assert.Equal(0, Run("tx", "import", package, "--new-project", fresh, "--dry-run").Code);
        Assert.False(Directory.Exists(fresh));
        Assert.Equal(before, Files(project));
    }

    [Fact]
    public void An_import_that_changes_the_song_asks_for_convert()
    {
        string package = Package(), project = Project();
        Directory.CreateDirectory(Path.Combine(project, "audio"));
        File.WriteAllText(Path.Combine(project, "audio", "a.wav"), "another file");
        string[] before = Files(project);
        foreach (string[] more in (string[][])[[], ["--dry-run"]])
        {
            (int refused, string text) = Run(["tx", "import", package, "--project", project, .. more]);
            Assert.Equal(1, refused);
            Assert.Contains("--convert", text, StringComparison.Ordinal);
            Assert.Contains("- file audio/a.wav", text, StringComparison.Ordinal);
            Assert.Contains("+ file imported/in/audio/a.wav", text, StringComparison.Ordinal);
        }

        Assert.Equal(before, Files(project));
        (int code, JsonNode json) = RunJson("tx", "import", package, "--project", project, "--convert", "--song", "songs/mine");
        Assert.Equal((0, "songs/mine.amplet"), (code, json["song"]!.GetValue<string>()));
        Assert.Contains("imported/in/audio/a.wav", File.ReadAllText(Path.Combine(project, "songs", "mine.amplet")), StringComparison.Ordinal);
        Assert.Equal("another file", File.ReadAllText(Path.Combine(project, "audio", "a.wav")));
    }

    [Fact]
    public void The_sounds_go_to_the_folder_a_person_names()
    {
        string package = Package(), project = Project();
        Assert.Equal(1, Run("tx", "import", package, "--project", project, "--samples", "samples/x").Code);   // the song has to change for it
        Assert.Equal(0, Run("tx", "import", package, "--project", project, "--samples", "samples/x", "--convert").Code);
        Assert.Equal(Sound, File.ReadAllBytes(Path.Combine(project, "samples", "x", "a.wav")));
        Assert.Contains("file samples/x/a.wav", File.ReadAllText(Path.Combine(project, "in.amplet")), StringComparison.Ordinal);
        string[] before = Files(project);
        Assert.Equal(1, Run("tx", "import", package, "--project", project, "--samples", "../x", "--convert").Code);
        Assert.Equal(before, Files(project));
    }

    [Fact]
    public void A_new_project_needs_no_open_one_and_a_folder_that_is_free()
    {
        string package = Package(), fresh = Path.Combine(folder, "fresh");
        Assert.Equal(0, Run("tx", "import", package, "--new-project", fresh, "--name", "Mine").Code);
        Assert.Equal(Sound, File.ReadAllBytes(Path.Combine(fresh, "audio", "a.wav")));
        Assert.Equal("Mine", ProjectFile.Load(Path.Combine(fresh, ProjectLayout.AmpleFolder, ProjectLayout.ProjectFile)).Name);
        (int code, JsonNode json) = RunJson("tx", "import", package, "--new-project", fresh);
        Assert.Equal((1, false), (code, json["written"]!.GetValue<bool>()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("--project p --new-project q")]
    [InlineData("--project p --name n")]
    public void An_import_says_what_is_missing(string more)
    {
        (int code, string text) = Run(["tx", "import", Package(), .. more.Split(' ', StringSplitOptions.RemoveEmptyEntries)]);
        Assert.Equal(1, code);
        Assert.StartsWith("AMP5285", text, StringComparison.Ordinal);
    }

    [Fact]
    public void An_error_with_json_is_one_object_too()
    {
        (int code, JsonNode json) = RunJson("tx", "info", Path.Combine(folder, "none.ampletx"));
        Assert.Equal((1, "AMP5441"), (code, json["error"]!["code"]!.GetValue<string>()));
    }

    [Theory]
    [InlineData("finish", true)]
    [InlineData("take-back", false)]
    public void An_import_that_stopped_is_listed_and_finished_or_taken_back(string choice, bool there)
    {
        // what AMPLE leaves when it stops before the song moved
        string project = Project(), id = "20261228-000000-aaaaaa", ample = Path.Combine(project, ProjectLayout.AmpleFolder), stage = Path.Combine(ample, "tmp", "import-" + id);
        Directory.CreateDirectory(stage);
        Directory.CreateDirectory(Path.Combine(ample, "imports"));
        File.WriteAllText(Path.Combine(stage, "00000"), Song);
        string sha = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(stage, "00000"))));
        File.WriteAllText(Path.Combine(ample, "imports", id + ".pending.json"), new JsonObject
        {
            ["id"] = id,
            ["song"] = "in.amplet",
            ["package"] = "in.ampletx",
            ["recordFile"] = $".ample/imports/{id}-in.json",
            ["record"] = new JsonObject(),
            ["files"] = new JsonArray(new JsonObject { ["place"] = "in.amplet", ["staged"] = "00000", ["sha256"] = sha }),
        }.ToJsonString());
        Assert.Equal(id, Assert.Single(RunJson("tx", "pending", "--project", project).Json.AsArray())!["id"]!.GetValue<string>());
        Assert.Equal(0, Run("tx", choice, id, "--project", project).Code);
        Assert.Equal(there, File.Exists(Path.Combine(project, "in.amplet")));
        Assert.Contains("No import", Run("tx", "pending", "--project", project).Output, StringComparison.Ordinal);
        Assert.Equal(1, Run("tx", choice, "../x", "--project", project).Code);
    }
}
