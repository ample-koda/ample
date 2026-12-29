using Ample.Audio.Engine;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The id of a plugin and of its parameters stays when folders, versions or parameters are added, moved or removed, and the version a block plays with is a rule and not the
/// order of the folders. The files are headers and the scan records are written here: no plugin runs.
/// </summary>
[Collection("ProcessWide")]
public sealed class PluginIdentityTests : IDisposable
{
    private const string Id = "vst3.maker.echo";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-pid-" + Guid.NewGuid().ToString("N"));
    private readonly string? foldersBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
    private readonly string? glueBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
    private readonly IDisposable open = PluginApprovals.AllowAllHere();

    public PluginIdentityTests()
    {
        string glue = Directory.CreateDirectory(Path.Combine(folder, "glue", "x64")).FullName;
        File.WriteAllText(Path.Combine(glue, OperatingSystem.IsWindows() ? "ample-plugin-glue.exe" : "ample-plugin-glue"), "no program");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(folder, "folders.json"));
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(folder, "glue"));
        Directory.CreateDirectory(ForeignPlugins.CacheFolder);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", foldersBefore);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueBefore);
        PluginCatalog.Scan();
        open.Dispose();
        Directory.Delete(folder, true);
    }

    // a plugin file in a folder of its own, with the record a scan of it would leave
    private string File_(string at, string uid, string version = "1.0.0", params (string Key, string Title)[] parameters)
    {
        string dir = Directory.CreateDirectory(Path.Combine(folder, "plugins", at)).FullName, file = Path.Combine(dir, "echo.vst3");
        byte[] bytes = [.. Vst3HostReadingTests.Library("GetPluginFactory"), .. System.Text.Encoding.ASCII.GetBytes(uid + version + parameters.Length)];
        File.WriteAllBytes(file, bytes);
        string list = string.Join(',', parameters.Select(p => $"{{\"key\":\"{p.Key}\",\"name\":\"{p.Title}\",\"min\":0,\"max\":1,\"default\":0,\"automatable\":true}}"));
        string record = $"[{{\"format\":\"vst3\",\"index\":0,\"name\":\"Echo\",\"vendor\":\"Maker\",\"uid\":\"{uid}\",\"version\":\"{version}\",\"kind\":\"instrument\",\"params\":[{list}]}}]";
        foreach (string end in new[] { ".json", ".2.json" }) File.WriteAllText(Path.Combine(ForeignPlugins.CacheFolder, ForeignPlugins.HashFile(file) + end), record);
        return dir;
    }

    private static Dictionary<string, string> Found(params string[] folders)
    {
        ForeignPlugins.SetFolders(folders);
        return ForeignPlugins.Discover().Plugins.ToDictionary(p => p.Id, p => p.Foreign!.UniqueId);
    }

    [Fact]
    public void A_kept_scan_with_the_text_of_a_plugin_in_it_is_made_again()
    {
        string at = File_("a", "aa");
        string record = Path.Combine(ForeignPlugins.CacheFolder, ForeignPlugins.HashFile(Path.Combine(at, "echo.vst3")) + ".2.json");
        File.WriteAllText(record, "OB-Xf startup, version 1.1.2\r\n" + File.ReadAllText(record));
        Found(at);
        Assert.False(File.Exists(record));   // the glue of this test is no program: it was asked, and made no new one
    }

    [Fact]
    public void Two_plugins_with_one_name_keep_their_ids_when_the_folders_change()
    {
        string a = File_("a", "aa"), b = File_("b", "bb");
        Dictionary<string, string> first = Found(a, b);
        Assert.Equal(("aa", "bb"), (first[Id], first[Id + "-2"]));
        Assert.Equal(first, Found(b, a));                       // the other way round
        Assert.Equal("bb", Assert.Single(Found(b)).Value);
        Assert.Equal(Id + "-2", Assert.Single(Found(b)).Key);   // the first one is gone: the second does not take its name
        Assert.Equal(first, Found(b, a));
        ForeignPlugins.SetFolders([a, b]);
        Assert.Contains(ForeignPlugins.Discover().Problems, p => p.Contains(Id + "-2", StringComparison.Ordinal));
    }

    [Fact]
    public void A_plugin_keeps_its_number_when_the_one_before_it_gets_another_name()
    {
        string a = File_("a", "aa"), b = File_("b", "bb"), c = File_("c", "cc");
        Assert.Equal("cc", Found(a, b, c)[Id + "-3"]);
        string renamed = File_("b2", "bb");
        string record = Path.Combine(ForeignPlugins.CacheFolder, ForeignPlugins.HashFile(Path.Combine(renamed, "echo.vst3")));
        foreach (string end in new[] { ".json", ".2.json" }) File.WriteAllText(record + end, File.ReadAllText(record + end).Replace("Echo", "Delay", StringComparison.Ordinal));
        Dictionary<string, string> now = Found(a, renamed, c);
        Assert.Equal(("aa", "bb", "cc"), (now[Id], now["vst3.maker.delay"], now[Id + "-3"]));
    }

    [Fact]
    public void A_parameter_keeps_its_name_when_another_one_with_its_title_comes_before_it()
    {
        string old = File_("old", "aa", "1.0.0", ("7", "Gain"), ("9", "Gain"));
        ForeignPlugins.SetFolders([old]);
        Assert.Equal(["gain=7", "gain-2=9"], Assert.Single(ForeignPlugins.Discover().Plugins).Params.Select(p => p.Id + "=" + p.Key));
        string newer = File_("new", "aa", "1.1.0", ("3", "Gain"), ("9", "Gain"), ("7", "Gain"));
        ForeignPlugins.SetFolders([newer]);
        Assert.Equal(["gain-3=3", "gain-2=9", "gain=7"], Assert.Single(ForeignPlugins.Discover().Plugins).Params.Select(p => p.Id + "=" + p.Key));
    }

    private static BlockNode Block(string lines = "") => Parser.Parse($"plugin-instrument p {{\n  plugin \"{Id}\"\n{lines}}}\n", Paths.Spec).Blocks.Single();

    [Fact]
    public void Two_versions_are_both_there_and_a_block_with_a_take_keeps_the_one_it_was_made_with()
    {
        string one = File_("one", "aa", "1.0.0"), two = File_("two", "aa", "1.2.0"), project = Directory.CreateDirectory(Path.Combine(folder, "project")).FullName;
        foreach (string[] order in new[] { new[] { one, two }, [two, one] })
        {
            ForeignPlugins.SetFolders(order);
            PluginCatalog.Scan();
            Assert.Equal(["1.0.0", "1.2.0"], PluginCatalog.Plugins.Where(p => p.Id == Id).Select(p => p.Version).Order(StringComparer.Ordinal));
            Assert.Equal("1.2.0", PluginCatalog.Find(Block(), 4, project)!.Version);
            Assert.Equal("1.0.0", PluginCatalog.Find(Block("  version \"1.0\"\n"), 4, project)!.Version);
        }

        InstalledPlugin old = PluginCatalog.Plugins.Single(p => p.Id == Id && p.Version == "1.0.0");
        PluginToolprints.Write(project, old.PrintName, new StoredToolprint(Id, "plugin." + Id, "1.0.0", "unverified", PluginRender.Toolprint(old), "Echo", "1.0.0"));
        Assert.Equal("1.0.0", PluginCatalog.Find(Block(), 4, project)!.Version);
        StandardHost host = new();
        Assert.Equal("1.0.0", Assert.IsType<StandardRenderer>(host.RendererFor(Block(), project)).Version);
        PluginStatusInfo status = host.Status(Block(), project, 4);
        Assert.Equal("newer", status.State);
        Assert.Contains("1.2.0", status.Text, StringComparison.Ordinal);

        // a block that names the other version gets it, and its take does not mark the first one outdated
        BlockNode other = Block("  version \"1.2\"\n");
        Assert.Equal("1.2.0", Assert.IsType<StandardRenderer>(host.RendererFor(other, project)).Version);
        InstalledPlugin next = PluginCatalog.Plugins.Single(p => p.Id == Id && p.Version == "1.2.0");
        PluginToolprints.Write(
            project, PluginToolprints.NameFor(project, next.PrintName, "1.2"), new StoredToolprint(Id, "plugin." + Id, "1.2.0", "unverified", PluginRender.Toolprint(next), "Echo", "1.2.0"));
        Assert.Equal("ok", host.Status(other, project, 4).State);
        Assert.Equal("1.0.0", PluginCatalog.Find(Block(), 4, project)!.Version);

        // the person asks for the new one: the next render takes the newest
        PluginToolprints.Accept(project, old.PrintName);
        Assert.Equal("1.2.0", PluginCatalog.Find(Block(), 4, project)!.Version);
    }
}
