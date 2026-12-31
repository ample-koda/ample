using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ample.Core.Abstractions;
using Ample.Storage.Package;

namespace Ample.Cli.Tests;

/// <summary><c>ample tx export</c>: a package without a server, also with files that are not in the folder of the song.</summary>
public sealed class TxCommandTests : IDisposable
{
    private const string Head = "composition \"t\" { ample 4  tempo 120  master-seed 3 }\n";
    private readonly string folder = Directory.CreateTempSubdirectory("ample-txc-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private static string[] SpecArgs => ["--spec", Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec"), "--docs", Path.Combine(global::Ample.Testing.RepoRoot.Folder, "docs")];

    private static (int Code, string Output) Run(params string[] args)
    {
        using StringWriter output = new();
        int code = CliApplication.Run(args[0] == "build" ? [.. args, .. SpecArgs] : args, output);
        return (code, output.ToString());
    }

    private static string Import(string name, string file) => $"import-audio {name} at 1 for 1 {{\n  file {file}\n}}\n";

    private static string Song(params string[] files) => Head + string.Concat(files.Select((f, i) => Import("a" + i, f)))
        + "mixer mix {\n" + string.Concat(files.Select((_, i) => $"  from a{i}.audio -> audio{i + 1}\n")) + "}\nmaster out {\n  from mix.audio -> audio\n}\n";

    private static string Wav(string path, double step)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        short[] samples = [.. Enumerable.Range(0, 8820).Select(i => (short)(Math.Sin(i * step) * 8000))];
        File.WriteAllBytes(path, Ample.Audio.Engine.Wav.Encode(samples, 44100));
        return path;
    }

    private string Plain(string name, string song)
    {
        string plain = Path.Combine(folder, name);
        Directory.CreateDirectory(plain);
        File.WriteAllText(Path.Combine(plain, "song.amplet"), song);
        return plain;
    }

    private static string Sha(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file)));

    // the empty lock file of whoever uses the takes stays where locks do not go with their file; it says nothing about the project
    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Where(f => Path.GetFileName(f) != "takes-in-use.lock")
            .ToDictionary(f => Path.GetRelativePath(root, f), Sha, StringComparer.Ordinal);

    private static Dictionary<string, string> Entries(string package)
    {
        using TxPackage read = TxPackage.OpenAny(package, Directory.CreateTempSubdirectory("ample-txc-zip-").FullName);
        return read.Entries.ToDictionary(e => e.Path, e => e.Sha256, StringComparer.Ordinal);
    }

    // what is in the package builds by itself, and sounds as its master
    private void BuildsAsItsMaster(string package)
    {
        string made = Path.Combine(folder, "unpacked-" + Guid.NewGuid().ToString("N"));
        string master = string.Empty;
        using (TxPackage read = TxPackage.Open(package))
        {
            foreach (TxEntry e in read.Entries)
            {
                string to = Path.Combine(made, e.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                using FileStream file = File.Create(to);
                read.CopyTo(e, file);
                if (e.Role == AmpleTx.Roles.Master) master = to;
            }
        }

        string sound = Path.Combine(folder, Path.GetFileName(made) + ".wav");
        (int code, string text) = Run("build", Path.Combine(made, "song.amplet"), "--root", made, "--out", sound);
        Assert.True(code == 0, text);
        Assert.Equal(Sha(master), Sha(sound));
    }

    [Fact]
    public void A_plain_folder_gives_a_package_that_builds_by_itself_and_is_not_written()
    {
        string plain = Plain("plain", Song("samples/a.wav"));
        Wav(Path.Combine(plain, "samples", "a.wav"), 0.05);
        Wav(Path.Combine(plain, "samples", "unused.wav"), 0.07);
        Dictionary<string, string> before = Snapshot(plain);
        string package = Path.Combine(folder, "p.ampletx");
        (int code, string text) = Run("tx", "export", Path.Combine(plain, "song.amplet"), "--out", package);
        Assert.True(code == 0, text);
        Assert.Equal(before, Snapshot(plain));
        Assert.Equal(["master/song.wav", "samples/a.wav", "song.amplet"], Entries(package).Keys.Order(StringComparer.Ordinal));
        BuildsAsItsMaster(package);
    }

    [Fact]
    public void A_file_and_a_folder_from_elsewhere_go_in_at_the_name_the_song_gives_them()
    {
        string plain = Plain("virtual", Song("one/v.wav", "kit/deep/b.wav", "same/v.wav"));
        string elsewhere = Wav(Path.Combine(folder, "elsewhere", "other-name.wav"), 0.05), sounds = Path.Combine(folder, "sounds");
        string deep = Wav(Path.Combine(sounds, "deep", "b.wav"), 0.09);
        string package = Path.Combine(folder, "v.ampletx"), song = Path.Combine(plain, "song.amplet");
        string[] laid = ["--file", "one/v.wav=" + elsewhere, "--file", "same/v.wav=" + elsewhere, "--folder", "kit=" + sounds];
        (int code, string text) = Run(["tx", "export", song, "--out", package, .. laid]);
        Assert.True(code == 0, text);
        Dictionary<string, string> entries = Entries(package);
        Assert.Equal(["kit/deep/b.wav", "master/song.wav", "one/v.wav", "same/v.wav", "song.amplet"], entries.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(Sha(elsewhere), entries["one/v.wav"]);
        Assert.Equal(Sha(deep), entries["kit/deep/b.wav"]);
        Assert.DoesNotContain("elsewhere", File.ReadAllText(package), StringComparison.Ordinal);   // no path or name of this computer
        Assert.Single(Directory.GetFileSystemEntries(plain));
        BuildsAsItsMaster(package);
    }

    [Fact]
    public void A_file_laid_over_one_of_the_project_is_the_one_in_the_package()
    {
        string plain = Plain("over", Song("kit/a.wav"));
        string sounds = Path.Combine(folder, "over-sounds");
        Wav(Path.Combine(plain, "kit", "a.wav"), 0.05);
        Wav(Path.Combine(sounds, "a.wav"), 0.06);
        string best = Wav(Path.Combine(folder, "best.wav"), 0.09), package = Path.Combine(folder, "o.ampletx");
        (int code, string text) = Run("tx", "export", Path.Combine(plain, "song.amplet"), "--out", package, "--folder", "kit=" + sounds, "--file", "kit/a.wav=" + best);
        Assert.True(code == 0, text);
        Assert.Equal(Sha(best), Entries(package)["kit/a.wav"]);
        BuildsAsItsMaster(package);
    }

    [Fact]
    public void A_sample_folder_and_a_module_from_elsewhere_go_in()
    {
        string plain = Plain("kit", Head + "use beat@1.0 as b {\n}\ndrums d at 1 for 1 {\n  pattern kick:x...x...\n"
            + "  kit my/kit\n}\nmixer mix {\n  from d.audio -> audio1\n  from b.audio -> audio2\n}\n"
            + "master out {\n  from mix.audio -> audio\n}\n");
        string kit = Path.Combine(folder, "kits", "one"), modules = Path.Combine(folder, "mods");
        Wav(Path.Combine(kit, "kick.wav"), 0.05);
        Wav(Path.Combine(kit, "snare.wav"), 0.2);
        Wav(Path.Combine(kit, "hat.wav"), 0.4);
        Directory.CreateDirectory(modules);
        File.WriteAllText(Path.Combine(modules, "beat.module"), "module beat version 1.0\nample 4\noutput audio clip.audio\n\n" + Import("clip", "my/kit/snare.wav"));
        string package = Path.Combine(folder, "k.ampletx");
        (int code, string text) = Run("tx", "export", Path.Combine(plain, "song.amplet"), "--out", package, "--folder", "my/kit=" + kit, "--folder", "modules=" + modules);
        Assert.True(code == 0, text);

        // the hat is never played; the snare is not in the pattern, but the module reads it
        Assert.Equal(["master/song.wav", "modules/beat.module", "my/kit/kick.wav", "my/kit/snare.wav", "song.amplet"], Entries(package).Keys.Order(StringComparer.Ordinal));
        BuildsAsItsMaster(package);
    }

    [Fact]
    public void A_project_is_read_only_also_while_its_takes_are_used()
    {
        string project = Path.Combine(folder, "project");
        (int made, string how) = Run("new", project);
        Assert.True(made == 0, how);
        Wav(Path.Combine(project, "a.wav"), 0.05);
        Directory.CreateDirectory(Path.Combine(project, "songs"));
        string song = Path.Combine(project, "songs", "one.amplet"), package = Path.Combine(folder, "pr.ampletx");
        File.WriteAllText(song, Song("a.wav"));
        Dictionary<string, string> before = Snapshot(project);
        (int code, string text) = Run("tx", "export", song, "--out", package);
        Assert.True(code == 0, text);
        Assert.Equal(before, Snapshot(project));
        Assert.Contains("songs/one.amplet", Entries(package).Keys);
        string laid = Path.Combine(folder, "pr2.ampletx");
        (code, text) = Run("tx", "export", song, "--out", laid, "--file", "b.wav=" + Path.Combine(project, "a.wav"));   // the same through the copy that --file asks for
        Assert.True(code == 0, text);
        Assert.Equal(Entries(package), Entries(laid));
    }

    [Fact]
    public void Derived_a_zip_and_json_for_a_program()
    {
        string plain = Plain("derived", Head + Import("a", "x/v.wav") + "filter f {\n  type lowpass\n  cutoff 800\n  from a.audio -> audio\n}\nmaster out {\n  from f.audio -> audio\n}\n");
        string elsewhere = Wav(Path.Combine(folder, "e.wav"), 0.05), zip = Path.Combine(folder, "d.ampletx.zip");
        (int code, string text) = Run("tx", "export", Path.Combine(plain, "song.amplet"), "--out", zip, "--mode", "derived", "--no-master", "--json", "--file", "x/v.wav=" + elsewhere);
        Assert.True(code == 0, text);
        JsonNode said = JsonNode.Parse(text)!;
        Assert.Equal(zip, said["path"]!.GetValue<string>());
        Assert.Equal(Sha(zip), said["sha256"]!.GetValue<string>());
        Assert.False(said["masterIncluded"]!.GetValue<bool>());
        Assert.False(File.Exists(Path.Combine(folder, "d.ampletx")));   // only the zip was asked for
        string[] entries = [.. Entries(zip).Keys.Order(StringComparer.Ordinal)];
        Assert.Contains(entries, e => e.StartsWith("derived/", StringComparison.Ordinal));
        Assert.DoesNotContain("x/v.wav", entries);
    }

    [Fact]
    public void What_cannot_be_packed_is_said_and_leaves_nothing()
    {
        string plain = Plain("faults", Song("none.wav")), song = Path.Combine(plain, "song.amplet"), package = Path.Combine(folder, "f.ampletx");
        (int code, string text) = Run("tx", "export", song, "--out", package);
        Assert.Equal(1, code);
        Assert.Contains("AMP543", text, StringComparison.Ordinal);
        Assert.False(File.Exists(package));
        Assert.Contains("AMP5285", Run("tx", "export", song, "--out", Path.Combine(folder, "f.zip")).Output, StringComparison.Ordinal);
        File.WriteAllText(package, "mine");
        Assert.Contains("AMP5435", Run("tx", "export", song, "--out", package).Output, StringComparison.Ordinal);
        Assert.Equal("mine", File.ReadAllText(package));
        Assert.Equal(1, Run("tx", "export", Path.Combine(plain, "gone.amplet"), "--out", Path.Combine(folder, "g.ampletx")).Code);
    }

    [Theory]
    [InlineData("a.ampletx", "a.ampletx", false)]
    [InlineData("a.AMPLETX.ZIP", "a.AMPLETX", true)]
    [InlineData(null, "song-full.ampletx", false)]
    public void The_name_of_the_package_says_whether_it_is_a_zip(string? asked, string package, bool zipped)
    {
        Assert.Equal((Path.GetFullPath(package), zipped), TxCommands.TargetOf(asked, "x/song.amplet", "full"));
        Assert.Equal("AMP5285", Assert.Throws<AmpleException>(() => TxCommands.TargetOf(".ampletx", "x/song.amplet", "full")).DiagnosticCode);
    }

    [Fact]
    public void A_place_that_cannot_be_written_is_said_before_the_build_and_leaves_nothing()
    {
        Wav(Path.Combine(folder, "w", "audio", "v.wav"), 0.1);
        string plain = Plain("w", Song("audio/v.wav"));
        File.WriteAllText(Path.Combine(folder, "taken"), "a file");
        string song = Path.Combine(plain, "song.amplet");
        (int code, string text) = Run("tx", "export", song, "--out", Path.Combine(folder, "taken", "n.ampletx"));
        Assert.Equal(1, code);
        Assert.StartsWith("error AMP5285: The package cannot be written to ", text, StringComparison.Ordinal);
        (int silent, string nothing) = Run("tx", "export", song, "--out", Path.Combine(folder, "taken", "n.ampletx"), "--json");
        Assert.Equal((1, string.Empty), (silent, nothing));   // with --json the output has the object or nothing
        Assert.Equal(["song.amplet"], Directory.GetFiles(plain).Select(Path.GetFileName));
    }
}
