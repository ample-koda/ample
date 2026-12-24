using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>The host side of the glue: the header check, state files, the parameter limit, stored takes and the names made from a scan.</summary>
public sealed class GlueHostTests
{
    private static string Temp() => Directory.CreateTempSubdirectory("ample-glue-").FullName;

    [WindowsFact("the header of a system library")]
    public void A_library_header_says_its_bitness_and_exports_without_loading_it()
    {
        string kernel = Path.Combine(Environment.SystemDirectory, "kernel32.dll");
        PeFile? file = PeFile.Read(kernel);
        Assert.NotNull(file);
        Assert.True(file.IsLibrary);
        Assert.Equal(Environment.Is64BitOperatingSystem ? 64 : 32, file.Bits);
        Assert.Contains("LoadLibraryW", file.Exports);
        Assert.Null(PeFile.Read(typeof(GlueHostTests).Assembly.Location + ".missing"));
    }

    [Fact]
    public void A_text_file_is_not_a_library()
    {
        string folder = Temp();
        try
        {
            string path = Path.Combine(folder, "x.dll");
            File.WriteAllText(path, "MZ but nothing else");
            Assert.Null(PeFile.Read(path));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Theory]
    [InlineData("sha256:0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000", true)]
    [InlineData("sha256:00000000000000000000000000000000000000000000000000000000000000000", false)]
    [InlineData("sha256:000000000000000000000000000000000000000000000000000000000000000G", false)]
    [InlineData("sha256:../../0000000000000000000000000000000000000000000000000000000000", false)]
    [InlineData("", false)]
    public void A_state_id_has_the_shape_of_a_hash(string text, bool fits) => Assert.Equal(fits, PluginState.HexOf(text) is not null);

    private static string FakePlugin(string root, int parameters, int presets = 0)
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "a.big", "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(folder, "p.exe"), "x");
        string list = string.Join(',', Enumerable.Range(0, parameters).Select(i => $"{{\"id\":\"p{i}\",\"min\":0,\"max\":1,\"default\":0}}"));
        string named = string.Join(',', Enumerable.Range(0, presets).Select(i => $"{{\"name\":\"n{i}\",\"values\":{{}}}}"));
        File.WriteAllText(Path.Combine(folder, "plugin.json"),
            "{\"standard\":\"0.1\",\"id\":\"a.big\",\"version\":\"1.0.0\",\"kind\":\"instrument\",\"entry\":{\"windows\":\"p.exe\",\"linux\":\"p.exe\",\"macos\":\"p.exe\"},"
            + $"\"params\":[{list}],\"presets\":[{named}]}}");
        return folder;
    }

    [Fact]
    public void Four_thousand_parameters_are_accepted_and_one_more_is_refused_by_name_never_cut()
    {
        string root = Temp();
        try
        {
            string folder = FakePlugin(root, StandardPlugins.MaxParams);
            Assert.Equal(StandardPlugins.MaxParams, StandardPlugins.Read(folder).Params.Count);
            FakePlugin(root, StandardPlugins.MaxParams + 1);
            (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = StandardPlugins.Discover(root);
            Assert.Empty(plugins);
            Assert.Contains("4097", Assert.Single(problems), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Presets_over_the_limit_are_left_out_with_a_warning_that_says_how_many()
    {
        string root = Temp();
        try
        {
            InstalledPlugin plugin = StandardPlugins.Read(FakePlugin(root, 1, StandardPlugins.MaxParams + 3));
            Assert.Equal(StandardPlugins.MaxParams, plugin.Presets.Count);
            Assert.Contains("3 are left out", Assert.Single(plugin.Warnings), StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("Filter 1 Cutoff", "filter-1-cutoff")]
    [InlineData("  Délay / Mix!! ", "d-lay-mix")]
    [InlineData("", "")]
    public void A_name_becomes_a_slug(string name, string slug) => Assert.Equal(slug, ForeignPlugins.Slug(name));

    [Theory]
    [InlineData("1.3.0-beta2", "1.3.0")]
    [InlineData("2", "2.0.0")]
    [InlineData("v1.2", "1.2.0")]
    [InlineData("nothing", "0.0.0")]
    [InlineData("99999999999999999999.1.1", "999999.1.1")]
    public void A_version_text_becomes_major_minor_patch(string text, string version) => Assert.Equal(version, ForeignPlugins.Normalise(text));

    private static BlockNode Block(string type, string plugin)
    {
        BlockNode block = new() { Type = type, Name = "b" };
        block.Parameters.Add(new Parameter("plugin", plugin, 0));
        return block;
    }

    private static StoredToolprint Stored() => new("clap.x.y", "plugin.clap.x.y", "1.0.0", "machine-exact", "{\"file\":\"old\"}", "Y", "1.0");

    [Fact]
    public async Task A_missing_plugin_with_a_stored_take_is_replaced_by_the_stored_toolprint_and_without_one_it_is_an_error()
    {
        string project = Temp();
        try
        {
            StandardHost host = new(() => Path.Combine(project, "no-plugins"));
            BlockNode block = Block("plugin-instrument", "clap.x.y");
            Assert.Equal("AMP5001", Assert.Throws<AmpleException>(() => host.RendererFor(block, project)).DiagnosticCode);
            PluginToolprints.Write(project, "clap.x.y", Stored());
            IBlockRenderer stand = host.RendererFor(block, project);
            Assert.Equal("{\"file\":\"old\"}", stand.ToolprintJson);
            Assert.Equal("plugin.clap.x.y", stand.Id);
            Assert.Equal("missing", host.Status(block, project, AmpleVersions.Current).State);
            AmpleException refusal = await Assert.ThrowsAsync<AmpleException>(async () => await stand.RenderAsync(null!, CancellationToken.None));
            Assert.Contains("MISSING", refusal.Message, StringComparison.Ordinal);
            PluginToolprints.Accept(project, "clap.x.y");
            Assert.Null(PluginToolprints.Read(project, "clap.x.y"));
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void A_stored_toolprint_of_a_hostile_plugin_name_is_never_read_or_written()
    {
        string project = Temp();
        try
        {
            PluginToolprints.Write(project, "../x", Stored());
            PluginToolprints.Write(project, "a/b", Stored());
            Assert.False(Directory.Exists(Path.Combine(project, ".ample")));
            Assert.Null(PluginToolprints.Read(project, "..\\x"));
        }
        finally
        {
            Directory.Delete(project, true);
        }
    }

    [Fact]
    public void The_language_checks_the_state_and_tail_lines()
    {
        PluginSchema schema = new("a.b", "1.0.0", [], []);
        Assert.Null(schema.Problem("state", "sha256:" + new string('a', 64)));
        Assert.NotNull(schema.Problem("state", "sha256:abc"));
        Assert.NotNull(schema.Problem("state", "../../x"));
        Assert.Null(schema.Problem("tail", "4"));
        Assert.NotNull(schema.Problem("tail", "61"));
        Assert.NotNull(schema.Problem("tail", "long"));
        Assert.Equal("param-state", PluginSchema.LineOf("state"));
        Assert.True(PluginSchema.IsPluginBlock("plugin-effect"));
        Assert.False(PluginSchema.IsPluginBlock("synth"));
    }

    [Fact]
    public void A_parameter_written_over_a_state_is_sent_and_one_that_is_not_written_is_left_to_the_state()
    {
        string root = Temp();
        try
        {
            InstalledPlugin plugin = StandardPlugins.Read(FakePlugin(root, 2));
            Dictionary<string, double> values = new() { ["p0"] = 0, ["p1"] = 0.5 };
            Assert.Empty(PluginValues.Sent(plugin, values, new HashSet<string>(), hasState: true));
            Assert.Equal(["p0"], PluginValues.Sent(plugin, values, new HashSet<string> { "p0" }, hasState: true).Keys);
            Assert.Equal(["p1"], PluginValues.Sent(plugin, values, new HashSet<string>(), hasState: false).Keys);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
