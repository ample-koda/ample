using System.Buffers.Binary;
using System.Text;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// A VST3 file is known twice (Vst3Host): right, and as ample 3 hosted it. The file here is only a header with the export of a VST3 plugin and the scan records are
/// written by the test, so this holds which reading a block gets, not what a real plugin sounds like.
/// </summary>
[Collection("ProcessWide")]
public sealed class Vst3HostReadingTests : IDisposable
{
    private const string Id = "vst3.maker.echo";
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-v3-" + Guid.NewGuid().ToString("N"));
    private readonly string? foldersBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
    private readonly string? glueBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
    private readonly string file;
    private readonly string hash;

    public Vst3HostReadingTests()
    {
        file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "plugins")).FullName, "echo.vst3");
        File.WriteAllBytes(file, Library("GetPluginFactory"));
        hash = ForeignPlugins.HashFile(file);
        string glue = Directory.CreateDirectory(Path.Combine(folder, "glue", "x64")).FullName;
        File.WriteAllText(Path.Combine(glue, OperatingSystem.IsWindows() ? "ample-plugin-glue.exe" : "ample-plugin-glue"), "no program");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(folder, "folders.json"));
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(folder, "glue"));
        ForeignPlugins.SetFolders([Path.Combine(folder, "plugins")]);
        Directory.CreateDirectory(ForeignPlugins.CacheFolder);
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", foldersBefore);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueBefore);
        Directory.Delete(folder, true);
    }

    // the smallest 64-bit library header that exports one name
    internal static byte[] Library(string export)
    {
        byte[] b = new byte[512];
        void U16(int at, int v) => BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(at), (ushort)v);
        void U32(int at, int v) => BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(at), v);
        const int Pe = 64, Optional = Pe + 24, Table = Optional + 120, Raw = 256, Rva = 0x1000;
        "MZ"u8.CopyTo(b);
        U32(60, Pe);
        "PE"u8.CopyTo(b.AsSpan(Pe));
        U16(Pe + 4, 0x8664);
        U16(Pe + 6, 1);
        U16(Pe + 20, 120);
        U16(Pe + 22, 0x2000);
        U16(Optional, 0x20b);
        U32(Optional + 112, Rva);
        U32(Table + 8, 256);
        U32(Table + 12, Rva);
        U32(Table + 16, 256);
        U32(Table + 20, Raw);
        U32(Raw + 24, 1);
        U32(Raw + 32, Rva + 40);
        U32(Raw + 40, Rva + 44);
        Encoding.ASCII.GetBytes(export).CopyTo(b, Raw + 44);
        return b;
    }

    private void Record(string end, string kind, params string[] names)
    {
        string list = string.Join(',', names.Select(n => $"{{\"key\":\"{n}\",\"name\":\"{n}\",\"min\":0,\"max\":1,\"default\":0,\"automatable\":true}}"));
        File.WriteAllText(Path.Combine(ForeignPlugins.CacheFolder, hash + end),
            $"[{{\"format\":\"vst3\",\"index\":0,\"name\":\"Echo\",\"vendor\":\"Maker\",\"uid\":\"ab\",\"version\":\"1.0.0\",\"kind\":\"{kind}\",\"params\":[{list}]}}]");
    }

    private void Both()
    {
        Record(".json", "instrument", "time", "cc-1");   // what a scan of 0.3.1 left behind: an effect that takes no notes was an instrument
        Record(".2.json", "effect", "time");
    }

    private static BlockNode Block(string type, string line = "") =>
        Parser.Parse($"{type} p {{\n  plugin \"{Id}\"\n{line}}}\n", Paths.Spec).Blocks.Single();

    [Fact]
    public void One_plugin_is_listed_with_both_readings_and_the_block_picks_one()
    {
        Both();
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = ForeignPlugins.Discover();
        Assert.Empty(problems);
        InstalledPlugin right = Assert.Single(plugins);
        Assert.Equal((Id, "effect", false), (right.Id, right.Kind, right.OldHost));
        InstalledPlugin old = right.With(legacy: true)!;
        Assert.Equal((Id, "instrument", true), (old.Id, old.Kind, old.OldHost));
        Assert.Same(right, right.With(legacy: false));
        Assert.Equal(Vst3Host.Legacy, old.Arguments[^1]);
        Assert.DoesNotContain(Vst3Host.Legacy, right.Arguments);
        Assert.NotEqual(PluginRender.Toolprint(right), PluginRender.Toolprint(old));
        Assert.Contains("\"host\":\"3\"", PluginRender.Toolprint(old), StringComparison.Ordinal);   // as 0.3.1 wrote it
        Assert.NotEqual(right.PrintName, old.PrintName);
        Assert.Equal(Id, old.PrintName);
    }

    [Fact]
    public void A_block_of_an_older_song_gets_a_renderer_where_it_did_and_ample_4_says_what_changed()
    {
        Both();
        using IDisposable open = PluginApprovals.AllowAllHere();
        PluginCatalog.Scan();
        StandardHost host = new();
        BlockNode plain = Block("plugin-instrument"), kept = Block("plugin-instrument", $"  vst3-host {Vst3Host.Legacy}\n");
        Assert.IsType<StandardRenderer>(host.RendererFor(kept, string.Empty));
        AmpleException refused = Assert.Throws<AmpleException>(() => host.RendererFor(plain, string.Empty));
        Assert.Equal("AMP5351", refused.DiagnosticCode);
        Assert.Contains(Vst3Host.Legacy, refused.Message, StringComparison.Ordinal);
        Assert.IsType<StandardEffectRenderer>(host.RendererFor(Block("plugin-effect"), string.Empty));
        Assert.Equal("instrument", PluginCatalog.Find(plain, 3)!.Kind);
        Assert.Equal("effect", PluginCatalog.Find(plain, 4)!.Kind);
        Assert.Contains("cc-1", PluginCatalog.For(Paths.Spec, plain, 3).Templates["plugin-instrument"].ParameterSpecs.Keys);
        Assert.DoesNotContain("cc-1", PluginCatalog.For(Paths.Spec, plain, 4).Templates["plugin-instrument"].ParameterSpecs.Keys);
    }

    [Fact]
    public void The_takes_of_the_two_hosts_never_mark_each_other_outdated()
    {
        Both();
        using IDisposable open = PluginApprovals.AllowAllHere();
        PluginCatalog.Scan();
        string project = Directory.CreateDirectory(Path.Combine(folder, "project")).FullName;
        InstalledPlugin old = PluginCatalog.Find(Block("plugin-effect"), 3)!;
        // the take of 0.3.1: kept under the id alone, made with another glue
        PluginToolprints.Write(project, Id, new StoredToolprint(Id, "plugin.x", "1", "machine-exact", PluginRender.Toolprint(old).Replace("\"3\"", "\"2\""), "Echo", "1.0.0"));
        StandardHost host = new();
        Assert.Equal("outdated", host.Status(Block("plugin-effect"), project, 3).State);
        Assert.Equal("ok", host.Status(Block("plugin-effect"), project, 4).State);
    }

    [Fact]
    public void A_file_scanned_only_by_an_older_AMPLE_plays_in_older_songs_and_waits_for_a_scan_for_the_rest()
    {
        Record(".json", "instrument", "time");
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = ForeignPlugins.Discover();
        Assert.Single(problems);
        InstalledPlugin only = Assert.Single(plugins);
        Assert.Same(only, only.With(legacy: true));
        Assert.Null(only.With(legacy: false));
        PluginSchema schema = PluginCatalog.SchemaOf(only);
        Assert.NotNull(schema.For(Block("plugin-instrument"), 3));
        Assert.Null(schema.For(Block("plugin-instrument"), 4));
    }

    [Fact]
    public void A_file_whose_old_scan_failed_plays_with_the_right_host_only()
    {
        Record(".2.json", "effect", "time");
        File.WriteAllText(Path.Combine(ForeignPlugins.CacheFolder, hash + ".blocked"), "exit 1");
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = ForeignPlugins.Discover();
        Assert.Contains("ample 3", Assert.Single(problems), StringComparison.Ordinal);
        Assert.Null(Assert.Single(plugins).With(legacy: true));
    }
}
