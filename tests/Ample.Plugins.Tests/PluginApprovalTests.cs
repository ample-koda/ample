using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>A plugin file runs only after the person approved that exact file; another hash asks again.</summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class PluginApprovalTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-approve-" + Guid.NewGuid().ToString("N"));

    public PluginApprovalTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private PluginApprovals Fresh() => new(Path.Combine(root, "approvals.json"));

    // a plugin of the Standard whose program is not a program: starting it fails with an OS error if the gate lets it through
    private InstalledPlugin Plugin(string program = "p.exe")
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "plugins", "a.b", "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(folder, "plugin.json"),
            "{\"standard\":\"0.1\",\"id\":\"a.b\",\"version\":\"1.0.0\",\"kind\":\"instrument\","
            + "\"entry\":{\"windows\":\"" + program + "\",\"linux\":\"" + program + "\",\"macos\":\"" + program + "\"},\"params\":[]}");
        File.WriteAllText(Path.Combine(folder, program), "not a program");
        return StandardPlugins.Read(folder);
    }

    private static PluginSetup Setup() => new(44100, 512, 120, 0UL, new Dictionary<string, double>(), null);

    [Fact]
    public void The_list_is_the_one_in_local_app_data_unless_the_variable_names_another_file()
    {
        string? before = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS");
        try
        {
            string other = Path.Combine(root, "other", "list.json");
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS", other);
            Assert.Equal(Path.GetFullPath(other), PluginApprovals.DefaultFile);
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS", string.Empty);
            string expected = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ample", "plugin-approvals.json");
            Assert.Equal(expected, PluginApprovals.DefaultFile);
        }
        finally
        {
            Environment.SetEnvironmentVariable("AMPLE_PLUGIN_APPROVALS", before);
        }
    }

    [Fact]
    public void Nothing_is_approved_without_a_list_or_with_a_list_that_cannot_be_read()
    {
        PluginApprovals approvals = Fresh();
        Assert.False(approvals.Allows("clap", new string('a', 64)));
        File.WriteAllText(Path.Combine(root, "approvals.json"), "{ not json");
        Assert.False(approvals.Allows("clap", new string('a', 64)));
    }

    [Fact]
    public void An_approval_is_for_that_format_and_that_hash_only()
    {
        PluginApprovals approvals = Fresh();
        string hash = new('a', 64);
        approvals.Approve("clap", hash, "x.clap");
        Assert.True(approvals.Allows("clap", hash));
        Assert.True(approvals.Allows("clap", hash.ToUpperInvariant()));
        Assert.False(approvals.Allows("vst3", hash));
        Assert.False(approvals.Allows("clap", new string('b', 64)));
        approvals.Revoke("clap", hash);
        Assert.False(approvals.Allows("clap", hash));
        Assert.Throws<AmpleException>(() => approvals.Approve("clap", "short", "x"));
    }

    [Fact]
    public void A_plugin_that_changed_after_it_was_approved_asks_again()
    {
        PluginApprovals approvals = Fresh();
        InstalledPlugin plugin = Plugin();
        Assert.False(approvals.Allows(plugin));
        Assert.Contains("not been approved", approvals.Why(plugin), StringComparison.Ordinal);
        approvals.Approve(plugin);
        Assert.True(approvals.Allows(plugin));
        File.WriteAllText(Path.Combine(plugin.Folder, "extra.dll"), "another build");
        Assert.False(approvals.Allows(plugin));
    }

    [Fact]
    public void A_foreign_file_is_approved_by_the_hash_of_the_file_read_again()
    {
        string file = Path.Combine(root, "x.clap");
        File.WriteAllText(file, "one");
        InstalledPlugin plugin = new("clap.x", "X", "1.0.0", string.Empty, root, "glue", [], new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Foreign = new ForeignPlugin("clap", file, ForeignPlugins.HashFile(file), 0, "uid", "1.0", "maker", 64, true, true, []),
        };
        PluginApprovals approvals = Fresh();
        approvals.Approve(plugin);
        Assert.True(approvals.Allows(plugin));
        File.WriteAllText(file, "two, longer");   // the scan record still names the old hash: the gate reads the file
        Assert.False(approvals.Allows(plugin));
    }

    [Fact]
    public async Task Starting_an_unapproved_plugin_is_refused_before_any_program_starts()
    {
        InstalledPlugin plugin = Plugin();
        using IDisposable use = PluginApprovals.Use(Fresh());
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => PluginProcess.StartAsync(plugin, Setup(), TimeSpan.FromSeconds(2), CancellationToken.None));
        Assert.Equal("AMP5006", refused.DiagnosticCode);
    }

    [Fact]
    public async Task The_test_that_the_gate_holds_fails_when_the_gate_is_open()
    {
        // the control: with every plugin counted as approved the same call gets past the gate (and fails on the missing program)
        InstalledPlugin plugin = Plugin();
        using IDisposable use = PluginApprovals.AllowAllHere();
        Exception error = await Assert.ThrowsAnyAsync<Exception>(() => PluginProcess.StartAsync(plugin, Setup(), TimeSpan.FromSeconds(2), CancellationToken.None));
        Assert.False(error is AmpleException { DiagnosticCode: "AMP5006" });
    }

    [Fact]
    public void The_host_says_unapproved_and_a_block_with_no_stored_take_is_refused_with_the_reason()
    {
        InstalledPlugin plugin = Plugin();
        string song = "plugin-instrument cat {\n  plugin \"a.b\"\n  version \"1\"\n}\n";
        BlockNode block = Parser.Parse(song, Paths.Spec).Blocks.Single();
        StandardHost host = new(() => Path.Combine(root, "plugins"));
        using (PluginApprovals.Use(Fresh()))
        {
            Assert.Equal("unapproved", host.Status(block, string.Empty, AmpleVersions.Current).State);
            Assert.Equal("AMP5006", Assert.Throws<AmpleException>(() => host.RendererFor(block, string.Empty)).DiagnosticCode);
        }

        PluginApprovals approved = Fresh();
        approved.Approve(plugin);
        using (PluginApprovals.Use(approved))
        {
            Assert.Equal("ok", host.Status(block, string.Empty, AmpleVersions.Current).State);
        }
    }
}

/// <summary>The take of a plugin block names the plugin id, its version and the hash of its files: a changed file shows in the song as outdated.</summary>
public sealed class PluginPinTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-pin-" + Guid.NewGuid().ToString("N"));

    public PluginPinTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private InstalledPlugin Plugin()
    {
        string folder = Directory.CreateDirectory(Path.Combine(root, "plugins", "a.b", "1.0.0")).FullName;
        File.WriteAllText(Path.Combine(folder, "plugin.json"),
            "{\"standard\":\"0.1\",\"id\":\"a.b\",\"version\":\"1.0.0\",\"kind\":\"instrument\","
            + "\"entry\":{\"windows\":\"p.exe\",\"linux\":\"p.exe\",\"macos\":\"p.exe\"},\"params\":[]}");
        File.WriteAllText(Path.Combine(folder, "p.exe"), "build one");
        return StandardPlugins.Read(folder);
    }

    [Fact]
    public void The_identity_of_a_take_holds_the_id_the_version_and_the_hash_and_a_changed_file_changes_it()
    {
        InstalledPlugin plugin = Plugin();
        string before = PluginRender.Toolprint(plugin);
        Assert.Contains("\"plugin\":\"a.b\"", before, StringComparison.Ordinal);
        Assert.Contains("\"version\":\"1.0.0\"", before, StringComparison.Ordinal);
        Assert.Equal(before, PluginRender.Toolprint(plugin));
        File.WriteAllText(Path.Combine(plugin.Folder, "p.exe"), "build two");
        Assert.NotEqual(before, PluginRender.Toolprint(plugin));
    }

    [Fact]
    public void A_hash_line_that_is_not_the_installed_file_is_not_run_and_the_take_plays_as_outdated()
    {
        InstalledPlugin plugin = Plugin();
        string project = Path.Combine(root, "project");
        Directory.CreateDirectory(project);
        PluginToolprints.Write(project, "a.b", new StoredToolprint("a.b", "plugin.a.b", "1", "machine-exact", PluginRender.Toolprint(plugin), "AB", "1.0.0"));
        string right = "sha256:" + PluginApprovals.HashOf(plugin);
        BlockNode Block(string pin) => Parser.Parse("plugin-instrument cat {\n  plugin \"a.b\"\n  version \"1\"\n  hash \"" + pin + "\"\n}\n", Paths.Spec).Blocks.Single();
        StandardHost host = new(() => Path.Combine(root, "plugins"));
        using IDisposable open = PluginApprovals.AllowAllHere();
        Assert.Equal("ok", host.Status(Block(right), project, AmpleVersions.Current).State);
        Assert.Equal("ok", host.Status(Block(right.ToUpperInvariant().Replace("SHA256", "sha256")), project, AmpleVersions.Current).State);
        string wrong = "sha256:" + new string('0', 64);
        PluginStatusInfo info = host.Status(Block(wrong), project, AmpleVersions.Current);
        Assert.Equal("outdated", info.State);
        Assert.Contains("pins", info.Text, StringComparison.Ordinal);
        Assert.Equal("outdated", host.Status(Block("not a hash"), project, AmpleVersions.Current).State);
        Assert.IsType<StoredTakeRenderer>(host.RendererFor(Block(wrong), project));
        PluginToolprints.Accept(project, "a.b");
        Assert.Equal("AMP5008", Assert.Throws<AmpleException>(() => host.RendererFor(Block(wrong), project)).DiagnosticCode);
    }

    [Fact]
    public void A_stored_take_of_another_build_is_kept_and_the_status_says_outdated()
    {
        InstalledPlugin plugin = Plugin();
        string project = Path.Combine(root, "project");
        Directory.CreateDirectory(project);
        PluginToolprints.Write(project, "a.b", new StoredToolprint("a.b", "plugin.a.b", "1", "machine-exact", PluginRender.Toolprint(plugin), "AB", "1.0.0"));
        BlockNode block = Parser.Parse("plugin-instrument cat {\n  plugin \"a.b\"\n}\n", Paths.Spec).Blocks.Single();
        StandardHost host = new(() => Path.Combine(root, "plugins"));
        using IDisposable open = PluginApprovals.AllowAllHere();
        Assert.Equal("ok", host.Status(block, project, AmpleVersions.Current).State);
        File.WriteAllText(Path.Combine(plugin.Folder, "p.exe"), "build two");
        PluginStatusInfo changed = host.Status(block, project, AmpleVersions.Current);
        Assert.Equal("outdated", changed.State);
        Assert.Contains("stored take is kept", changed.Text, StringComparison.Ordinal);
    }
}

/// <summary>The stored toolprint of a take is written through AtomicFile (the rule is held by BlackBoxTests; an interrupted write is covered by the AtomicFile tests).</summary>
public sealed class PluginToolprintWriteTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "ample-tp-" + Guid.NewGuid().ToString("N"));

    public PluginToolprintWriteTests() => Directory.CreateDirectory(root);

    public void Dispose() => Directory.Delete(root, true);

    private static StoredToolprint Stored(string toolprint) => new("a.b", "plugin.a.b", "1", "machine-exact", toolprint, "AB", "1.0.0");

    [Fact]
    public void A_write_replaces_the_toolprint_and_leaves_no_temporary_file()
    {
        PluginToolprints.Write(root, "a.b", Stored("{\"one\":1}"));
        PluginToolprints.Write(root, "a.b", Stored("{\"two\":2}"));
        Assert.Equal("{\"two\":2}", PluginToolprints.Read(root, "a.b")!.Toolprint);
        Assert.DoesNotContain(Directory.EnumerateFiles(Path.Combine(root, ".ample", "plugin-toolprints")), f => f.EndsWith(".ample-tmp", StringComparison.Ordinal));
    }
}

/// <summary>A program that ends before it answers is reported with its exit code and what it wrote, not only as "it stopped".</summary>
public sealed class PluginStoppedTests
{
    // node writes to the one stream and ends with the code we say, the same on every OS (the dotnet host prints its help to stdout on Linux)
    private static string Node()
    {
        string name = OperatingSystem.IsWindows() ? "node.exe" : "node";
        string? found = (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(d => Path.Combine(d, name)).FirstOrDefault(File.Exists);
        return found ?? throw new InvalidOperationException("node was not found on PATH; this test needs it to make a program that ends with a known code");
    }

    private static async Task<AmpleException> StartAsync(string script)
    {
        string program = Node();
        InstalledPlugin plugin = new("x.y", "XY", "1.0.0", string.Empty, Path.GetDirectoryName(program)!, program, [],
            new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        { Arguments = ["-e", script] };
        using IDisposable open = PluginApprovals.AllowAllHere();
        return await Assert.ThrowsAsync<AmpleException>(
            () => PluginProcess.StartAsync(plugin, new PluginSetup(44100, 512, 120, 0UL, new Dictionary<string, double>(), null), TimeSpan.FromSeconds(10), CancellationToken.None));
    }

    [Fact]
    public async Task A_program_that_stops_at_start_says_its_exit_code_and_what_it_wrote()
    {
        AmpleException failed = await StartAsync("process.stderr.write('boom'); process.exit(3)");
        Assert.Equal("AMP5270", failed.DiagnosticCode);
        Assert.Contains("it stopped", failed.Message, StringComparison.Ordinal);
        Assert.Contains("exit code 3", failed.Message, StringComparison.Ordinal);
        Assert.Contains("boom", failed.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_that_writes_garbage_and_ends_gives_the_bad_frame_and_the_exit_code()
    {
        AmpleException failed = await StartAsync("process.stdout.write('this is not a frame at all'); process.exit(4)");
        Assert.Equal("AMP5270", failed.DiagnosticCode);
        Assert.Contains("frame", failed.Message, StringComparison.Ordinal);
        Assert.Contains("exit code 4", failed.Message, StringComparison.Ordinal);
    }
}

/// <summary>The scan folders file: a file that cannot be read is said, not shown as an empty list.</summary>
[Collection("Plugin approvals (process-wide environment variable)")]
public sealed class PluginFoldersFileTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), "ample-folders-" + Guid.NewGuid().ToString("N") + ".json");
    private readonly string? before = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");

    public PluginFoldersFileTests() => Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", file);

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", before);
        File.Delete(file);
    }

    [Fact]
    public void Single_backslashes_make_invalid_json_and_the_problem_says_so()
    {
        File.WriteAllText(file, "{\"folders\":[\"D:\\Temp\\plugins\"]}");
        Assert.Empty(ForeignPlugins.Folders());
        Assert.Contains("not valid JSON", ForeignPlugins.FoldersProblem(), StringComparison.Ordinal);
    }

    [Fact]
    public void A_missing_file_and_a_good_file_have_no_problem()
    {
        Assert.Null(ForeignPlugins.FoldersProblem());
        File.WriteAllText(file, "{\"folders\":[\"D:\\\\Temp\\\\plugins\"]}");
        Assert.Null(ForeignPlugins.FoldersProblem());
    }
}
