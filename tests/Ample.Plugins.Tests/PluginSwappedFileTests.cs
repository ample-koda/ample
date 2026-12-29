using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using Ample.Core.Abstractions;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>
/// The approval is for the bytes that run. A file that was replaced by one of the same size with its old time put back looks unchanged to the list of plugins, which
/// remembers a hash by size and time; what starts a plugin or scans one reads the file itself.
/// </summary>
[Collection("ProcessWide")]
public sealed class PluginSwappedFileTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-swap-" + Guid.NewGuid().ToString("N"));
    private readonly string? foldersBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS");
    private readonly string? glueBefore = Environment.GetEnvironmentVariable("AMPLE_PLUGIN_GLUE");
    private readonly string file;
    private readonly PluginApprovals approvals;

    public PluginSwappedFileTests()
    {
        file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "plugins")).FullName, "echo.clap");
        File.WriteAllBytes(file, Library("clap_entry"));
        string glue = Directory.CreateDirectory(Path.Combine(folder, "glue", "x64")).FullName;
        File.WriteAllText(Path.Combine(glue, OperatingSystem.IsWindows() ? "ample-plugin-glue.exe" : "ample-plugin-glue"), "no program");
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", Path.Combine(folder, "folders.json"));
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", Path.Combine(folder, "glue"));
        ForeignPlugins.SetFolders([Path.Combine(folder, "plugins")]);
        approvals = new PluginApprovals(Path.Combine(folder, "approvals.json"));
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_SCAN_FOLDERS", foldersBefore);
        Environment.SetEnvironmentVariable("AMPLE_PLUGIN_GLUE", glueBefore);
        Directory.Delete(folder, true);
    }

    // the smallest 64-bit library header that exports one name; the last bytes are free
    private static byte[] Library(string export)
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

    private InstalledPlugin Echo() =>
        new("clap.echo", "Echo", "1.0.0", Path.Combine(folder, "no-such-program"), folder, "glue", [],
            new Dictionary<string, IReadOnlyDictionary<string, double>>(), null)
        {
            Foreign = new ForeignPlugin("clap", file, ForeignPlugins.HashFile(file), 0, "uid", "1.0", "maker", 64, true, true, []),
        };

    // other bytes, the same size, the time of the file put back
    private void Swap()
    {
        DateTime time = File.GetLastWriteTimeUtc(file);
        byte[] other = File.ReadAllBytes(file);
        other[^1] ^= 1;
        File.WriteAllBytes(file, other);
        File.SetLastWriteTimeUtc(file, time);
    }

    private static Task<PluginProcess> Start(InstalledPlugin plugin) => PluginProcess.StartAsync(
        plugin, new PluginSetup(44100, 512, 120, 0, new Dictionary<string, double>(), null), TimeSpan.FromSeconds(2), CancellationToken.None);

    [Fact]
    public async Task A_swapped_file_of_the_same_size_and_time_does_not_start()
    {
        InstalledPlugin plugin = Echo();
        approvals.Approve(plugin);
        using IDisposable use = PluginApprovals.Use(approvals);
        // the control: the approved file gets past the approval, and then there is no program
        Assert.Equal("AMP5270", (await Assert.ThrowsAsync<AmpleException>(() => Start(plugin))).DiagnosticCode);
        Swap();
        Assert.Equal("AMP5006", (await Assert.ThrowsAsync<AmpleException>(() => Start(plugin))).DiagnosticCode);
    }

    [WindowsFact("a file that is open cannot be written by others")]
    public void A_file_that_is_being_started_cannot_be_replaced()
    {
        InstalledPlugin plugin = Echo();
        approvals.Approve(plugin);
        using (approvals.Hold(plugin))
        {
            Assert.ThrowsAny<IOException>(Swap);
            Assert.ThrowsAny<Exception>(() => File.Delete(file));
            using IDisposable? second = approvals.Hold(plugin);   // two blocks can start one plugin at the same time
            Assert.NotNull(second);
        }

        Swap();
        Assert.Equal("AMP5006", Assert.Throws<AmpleException>(() => approvals.Hold(plugin)).DiagnosticCode);
    }

    [WindowsFact("the loader of Windows")]
    public void A_file_that_is_held_can_still_be_loaded()
    {
        File.Copy(Path.Combine(Environment.SystemDirectory, "version.dll"), file, overwrite: true);
        InstalledPlugin plugin = Echo();
        approvals.Approve(plugin);
        using IDisposable? held = approvals.Hold(plugin);
        nint library = NativeLibrary.Load(file);
        Assert.NotEqual(0, library);
        NativeLibrary.Free(library);
    }

    [Fact]
    public void A_glue_that_is_no_program_is_a_problem_of_that_plugin_and_not_the_end_of_the_list()
    {
        approvals.Approve(Echo());
        using IDisposable use = PluginApprovals.Use(approvals);
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = ForeignPlugins.Discover(scan: true);
        Assert.Empty(plugins);
        Assert.StartsWith(file + ": ", Assert.Single(problems), StringComparison.Ordinal);
    }

    [Fact]
    public void A_swapped_file_of_the_same_size_and_time_is_not_scanned()
    {
        approvals.Approve(Echo());
        using IDisposable use = PluginApprovals.Use(approvals);
        Swap();
        (IReadOnlyList<InstalledPlugin> plugins, IReadOnlyList<string> problems) = ForeignPlugins.Discover(scan: true);
        Assert.Empty(plugins);
        Assert.Contains("waiting for approval", Assert.Single(problems), StringComparison.Ordinal);
    }
}
