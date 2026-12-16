using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using Ample.Core.Abstractions;

namespace Ample.Cli.Tests;

/// <summary>
/// The .NET runtime bundle (ample packs install dotnet-runtime): a signed manifest, the SHA-256, a zip of the expected shape only,
/// and a folder that is replaced whole or not at all.
/// </summary>
public sealed class DotnetRuntimeInstallTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("ample-cli-dotnetruntime-").FullName;

    public void Dispose()
    {
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
            // A locked file on Windows must not fail the run.
        }
    }

    /// <summary>The reason an install test cannot run here (#2523: these returned early and were reported as passed), or null.</summary>
    private static string? Missing(bool loadedByAnotherProcess) =>
        !DotnetRuntimeInstall.Supported() ? "the runtime pack is made for Windows x64 only"
        : Environment.IsPrivilegedProcess ? "the installer refuses an elevated process (run the tests without admin rights)"
        : loadedByAnotherProcess && !LoadedBundle.Possible() ? "PowerShell 7 (pwsh) is not installed here: it loads the bundle in another process"
        : null;

    /// <summary>An install test: Skipped with the reason where the runtime pack cannot be installed.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RuntimeFactAttribute(bool loadedByAnotherProcess = false) : FactAttribute
    {
        public override string? Skip { get => base.Skip ?? Missing(loadedByAnotherProcess); set => base.Skip = value; }
    }

    /// <summary>An install theory: Skipped with the reason where the runtime pack cannot be installed.</summary>
    [AttributeUsage(AttributeTargets.Method)]
    private sealed class RuntimeTheoryAttribute(bool loadedByAnotherProcess = false) : TheoryAttribute
    {
        public override string? Skip { get => base.Skip ?? Missing(loadedByAnotherProcess); set => base.Skip = value; }
    }

    private static string Sha(string path) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));

    private static IEnumerable<string> GoodEntries() =>
    [
        "bundle.json",
        "LICENSE.txt",
        "ThirdPartyNotices.txt",
        "host/fxr/9.0.19/hostfxr.dll",
        "shared/Microsoft.NETCore.App/9.0.19/hostpolicy.dll",
        "shared/Microsoft.NETCore.App/9.0.19/System.Private.CoreLib.dll",
        "shared/Microsoft.WindowsDesktop.App/9.0.19/PresentationFramework.dll",
    ];

    /// <summary>Makes a release folder with a bundle zip (the given entries) and a manifest that lists it.</summary>
    private string Release(IEnumerable<string> entries, string? shaOverride = null, bool list = true)
    {
        string release = Path.Combine(folder, "release");
        Directory.CreateDirectory(release);
        string zip = Path.Combine(release, DotnetRuntimeInstall.AssetName);
        using (FileStream fs = File.Create(zip))
        using (ZipArchive archive = new(fs, ZipArchiveMode.Create))
        {
            foreach (string name in entries)
            {
                ZipArchiveEntry entry = archive.CreateEntry(name);
                using StreamWriter w = new(entry.Open());
                w.Write("x");
            }
        }

        string artefacts = list ? $"{{ \"sha256\": \"{shaOverride ?? Sha(zip)}\", \"name\": \"{DotnetRuntimeInstall.AssetName}\", \"size\": {new FileInfo(zip).Length} }}" : string.Empty;
        File.WriteAllText(Path.Combine(release, "ample-9.9.9.manifest.json"), $"{{ \"schema\": 1, \"version\": \"9.9.9\", \"artefacts\": [ {artefacts} ] }}");
        File.WriteAllText(Path.Combine(release, "ample-9.9.9.manifest.json.sig"), "{}");
        return release;
    }

    private string Programs => Path.Combine(folder, "programs");

    private string Into => Path.Combine(Programs, DotnetRuntimeInstall.FolderName);

    private async Task<(int Code, string Text)> Run(string release, Func<string, string>? verify = null, string? into = null)
    {
        Directory.CreateDirectory(Programs);
        using StringWriter output = new();
        int code = await DotnetRuntimeInstall.RunAsync(output, into ?? Into, "9.9.9", new Uri(release + Path.DirectorySeparatorChar).AbsoluteUri, verify ?? (_ => "test-key"), CancellationToken.None);
        return (code, output.ToString());
    }

    /// <summary>Staging or moved-aside folders next to the bundle (the bundle itself is named exactly runtime).</summary>
    private string[] Leftovers() => [.. Directory.GetDirectories(Programs).Where(d => Path.GetFileName(d).StartsWith("runtime.", StringComparison.Ordinal))];

    [RuntimeFact]
    public async Task A_good_bundle_listed_in_a_verified_manifest_is_installed_and_leaves_no_staging_folder()
    {
        (int code, string text) = await Run(Release(GoodEntries()));
        Assert.Equal(0, code);
        Assert.Contains("Installed the runtime bundle", text, StringComparison.Ordinal);
        Assert.True(File.Exists(Path.Combine(Into, "host", "fxr", "9.0.19", "hostfxr.dll")));
        Assert.True(File.Exists(Path.Combine(Into, "bundle.json")));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact]
    public async Task A_zip_that_also_holds_the_folders_above_the_files_as_a_zip_tool_writes_them_is_accepted()
    {
        string[] folders = ["host/", "host/fxr/", "host/fxr/9.0.19/", "shared/", "shared/Microsoft.NETCore.App/", "shared/Microsoft.NETCore.App/9.0.19/", "shared/Microsoft.WindowsDesktop.App/"];
        (int code, _) = await Run(Release([.. folders, .. GoodEntries()]));
        Assert.Equal(0, code);
        Assert.True(File.Exists(Path.Combine(Into, "bundle.json")));
    }

    [RuntimeTheory]
    [InlineData("host/evil.dll")]
    [InlineData("shared/evil.dll")]
    [InlineData("shared/Microsoft.NETCore.App/evil.dll")]
    [InlineData("host/fxr/evil.dll")]
    public async Task A_file_right_in_a_folder_above_the_version_folders_is_refused(string bad)
    {
        (int code, string text) = await Run(Release([.. GoodEntries(), bad]));
        Assert.Equal(1, code);
        Assert.Contains("not part of the bundle", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
    }

    [RuntimeFact]
    public async Task A_manifest_that_is_not_signed_by_a_release_key_installs_nothing()
    {
        (int code, string text) = await Run(Release(GoodEntries()), verify: _ => throw new AmpleException("AMP5601", "no valid signature"));
        Assert.Equal(1, code);
        Assert.Contains("not signed by an AMPLE release key", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
    }

    [RuntimeFact]
    public async Task A_zip_that_does_not_match_the_sha_256_of_the_manifest_installs_nothing()
    {
        (int code, string text) = await Run(Release(GoodEntries(), shaOverride: new string('0', 64)));
        Assert.Equal(1, code);
        Assert.Contains("does not match the manifest", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact]
    public async Task A_bundle_that_the_manifest_does_not_list_installs_nothing()
    {
        (int code, string text) = await Run(Release(GoodEntries(), list: false));
        Assert.Equal(1, code);
        Assert.Contains("is not listed in the release manifest", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
    }

    [RuntimeTheory]
    [InlineData("../evil.dll")]
    [InlineData("shared/../../evil.dll")]
    [InlineData("/etc/evil.dll")]
    [InlineData("C:/evil.dll")]
    [InlineData("host\\fxr\\9.0.19\\hostfxr.dll")]
    [InlineData("tools/extra.exe")]
    [InlineData("shared/Microsoft.AspNetCore.App/9.0.19/x.dll")]
    [InlineData("host/fxr/8.0.1/hostfxr.dll")]
    public async Task A_zip_with_a_path_outside_the_bundle_is_refused_whole_and_leaves_nothing(string bad)
    {
        (int code, string text) = await Run(Release([.. GoodEntries(), bad]));
        Assert.Equal(1, code);
        Assert.Contains("Nothing was installed", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
        Assert.Empty(Leftovers());
        Assert.False(File.Exists(Path.Combine(folder, "evil.dll")));
    }

    [RuntimeTheory]
    [InlineData("host/fxr/9.0.19/hostfxr.dll")]
    [InlineData("shared/Microsoft.NETCore.App/9.0.19/hostpolicy.dll")]
    [InlineData("shared/Microsoft.WindowsDesktop.App/9.0.19/PresentationFramework.dll")]
    [InlineData("bundle.json")]
    public async Task A_zip_without_a_file_the_host_needs_is_refused(string missing)
    {
        (int code, string text) = await Run(Release(GoodEntries().Where(e => e != missing)));
        Assert.Equal(1, code);
        Assert.Contains("does not hold the expected bundle", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Into));
    }

    [RuntimeTheory]
    [InlineData("runtime-x")]
    [InlineData("other")]
    public async Task The_bundle_goes_only_into_a_folder_named_runtime(string leaf)
    {
        (int code, string text) = await Run(Release(GoodEntries()), into: Path.Combine(Programs, leaf));
        Assert.Equal(2, code);
        Assert.Contains("named 'runtime'", text, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Path.Combine(Programs, leaf)));
    }

    [RuntimeFact]
    public async Task Remove_deletes_a_bundle_and_nothing_else()
    {
        (int code, _) = await Run(Release(GoodEntries()));
        Assert.Equal(0, code);
        File.WriteAllText(Path.Combine(Programs, "keep.txt"), "keep");
        using StringWriter output = new();
        Assert.Equal(0, DotnetRuntimeInstall.Remove(output, Into));
        Assert.False(Directory.Exists(Into));
        Assert.Empty(Leftovers());
        Assert.True(File.Exists(Path.Combine(Programs, "keep.txt")));
        Assert.Equal(0, DotnetRuntimeInstall.Remove(output, Into));   // nothing there: not an error
    }

    [Fact]
    public void Remove_refuses_a_folder_that_is_not_a_bundle_or_not_called_runtime()
    {
        Directory.CreateDirectory(Into);
        File.WriteAllText(Path.Combine(Into, "mine.txt"), "mine");
        using StringWriter output = new();
        Assert.Equal(2, DotnetRuntimeInstall.Remove(output, Into));   // no bundle.json: not made by AMPLE
        Assert.True(File.Exists(Path.Combine(Into, "mine.txt")));
        Directory.CreateDirectory(Path.Combine(Programs, "other"));
        File.WriteAllText(Path.Combine(Programs, "other", "bundle.json"), "{}");
        Assert.Equal(2, DotnetRuntimeInstall.Remove(output, Path.Combine(Programs, "other")));
        Assert.True(Directory.Exists(Path.Combine(Programs, "other")));
    }

    [RuntimeFact]
    public async Task Remove_of_a_bundle_in_use_changes_nothing()
    {
        (int code, _) = await Run(Release(GoodEntries()));
        Assert.Equal(0, code);
        string held = Path.Combine(Into, "host", "fxr", "9.0.19", "hostfxr.dll");
        using FileStream hold = new(held, FileMode.Open, FileAccess.Read, FileShare.Read);
        using StringWriter output = new();
        Assert.Equal(1, DotnetRuntimeInstall.Remove(output, Into));
        Assert.Contains("in use", output.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(held));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact]
    public async Task An_older_bundle_is_replaced_whole_and_a_bundle_in_use_stops_the_replace_and_stays_as_it_was()
    {
        string release = Release(GoodEntries());
        Directory.CreateDirectory(Path.Combine(Into, "host", "fxr", "9.0.1"));
        File.WriteAllText(Path.Combine(Into, "host", "fxr", "9.0.1", "hostfxr.dll"), "old");
        (int code, _) = await Run(release);
        Assert.Equal(0, code);
        Assert.False(File.Exists(Path.Combine(Into, "host", "fxr", "9.0.1", "hostfxr.dll")), "the old bundle is gone, not mixed with the new one");
        Assert.True(File.Exists(Path.Combine(Into, "host", "fxr", "9.0.19", "hostfxr.dll")));
        Assert.Empty(Leftovers());

        // a program that runs from the folder holds a file open: the move fails, and nothing was changed
        string held = Path.Combine(Into, "host", "fxr", "9.0.19", "hostfxr.dll");
        using FileStream hold = new(held, FileMode.Open, FileAccess.Read, FileShare.Read);
        (int again, string text) = await Run(release);
        Assert.Equal(1, again);
        Assert.Contains("in use", text, StringComparison.Ordinal);
        Assert.True(File.Exists(held));
        Assert.Empty(Leftovers());
    }

    /// <summary>
    /// A real child process (pwsh) that loads a managed dll from a fake bundle, as Serendipity or the tray hub load hostfxr.dll from the runtime folder. An open FileStream does not
    /// model this: Windows lets a folder with a loaded dll be renamed, and only the later delete fails.
    /// </summary>
    private sealed class LoadedBundle : IDisposable
    {
        private readonly Process child;

        public LoadedBundle(string root, string work)
        {
            string fxr = Path.Combine(root, "host", "fxr", "9.0.19");
            Directory.CreateDirectory(fxr);
            File.WriteAllText(Path.Combine(root, "bundle.json"), "{}");
            Dll = Path.Combine(fxr, "hostfxr.dll");
            File.Copy(typeof(System.Linq.Enumerable).Assembly.Location, Dll, overwrite: true);
            string script = Path.Combine(work, "hold.ps1");
            string ready = Path.Combine(work, "ready.txt");
            File.WriteAllLines(script, ["param($dll, $ready)", "[void][Reflection.Assembly]::LoadFile($dll)", "Set-Content -LiteralPath $ready -Value 'loaded'", "Start-Sleep -Seconds 120"]);
            ProcessStartInfo start = new("pwsh") { UseShellExecute = false, CreateNoWindow = true };
            foreach (string a in new[] { "-NoProfile", "-NonInteractive", "-File", script, Dll, ready }) start.ArgumentList.Add(a);
            child = Process.Start(start) ?? throw new IOException("pwsh did not start.");
            DateTime until = DateTime.UtcNow.AddSeconds(30);
            while (!File.Exists(ready) && DateTime.UtcNow < until) Thread.Sleep(100);
            Assert.True(File.Exists(ready), "the child did not load the dll in time");
        }

        public string Dll { get; }

        public static bool Possible()
        {
            if (!OperatingSystem.IsWindows()) return false;
            try
            {
                using Process p = Process.Start(new ProcessStartInfo("pwsh", "-NoProfile -Command exit") { UseShellExecute = false, CreateNoWindow = true })!;
                p.WaitForExit(30000);
                return p.ExitCode == 0;
            }
            catch (System.ComponentModel.Win32Exception)
            {
                return false;
            }
        }

        public void Dispose()
        {
            try
            {
                if (!child.HasExited) child.Kill(entireProcessTree: true);
                child.WaitForExit(10000);
            }
            finally
            {
                child.Dispose();
            }
        }
    }

    [RuntimeFact(loadedByAnotherProcess: true)]
    public void Remove_of_a_bundle_whose_dll_a_running_program_has_loaded_refuses_without_a_stack_trace_and_changes_nothing()
    {
        string work = Path.Combine(folder, "work");
        Directory.CreateDirectory(work);
        using LoadedBundle running = new(Into, work);
        using StringWriter output = new();
        int code = DotnetRuntimeInstall.Remove(output, Into);
        Assert.Equal(1, code);
        Assert.Contains("close AMPLE Studio and the tray hub", output.ToString(), StringComparison.Ordinal);
        Assert.DoesNotContain("   at ", output.ToString(), StringComparison.Ordinal);
        Assert.True(File.Exists(running.Dll), "the bundle is still complete");
        Assert.True(File.Exists(Path.Combine(Into, "bundle.json")));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact(loadedByAnotherProcess: true)]
    public async Task An_update_over_a_bundle_whose_dll_a_running_program_has_loaded_refuses_and_leaves_the_old_bundle_complete()
    {
        string release = Release(GoodEntries());
        string work = Path.Combine(folder, "work");
        Directory.CreateDirectory(work);
        using LoadedBundle running = new(Into, work);
        (int code, string text) = await Run(release);
        Assert.Equal(1, code);
        Assert.Contains("close AMPLE Studio and the tray hub", text, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be installed", text, StringComparison.Ordinal);
        Assert.True(File.Exists(running.Dll), "the old bundle is still complete");
        Assert.False(File.Exists(Path.Combine(Into, "host", "fxr", "9.0.19", "PresentationFramework.dll")));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact]
    public async Task Folders_that_an_earlier_run_left_behind_are_cleaned_up_by_the_next_install_and_remove()
    {
        Directory.CreateDirectory(Programs);
        string[] stale = ["runtime.installing-2000000000", "runtime.old-2000000000", "runtime.removing-2000000000"];
        foreach (string name in stale) File.WriteAllText(Directory.CreateDirectory(Path.Combine(Programs, name)).FullName + Path.DirectorySeparatorChar + "x.txt", "x");
        Directory.CreateDirectory(Path.Combine(Programs, "runtime.other"));
        (int code, _) = await Run(Release(GoodEntries()));
        Assert.Equal(0, code);
        Assert.Equal(["runtime.other"], Leftovers().Select(Path.GetFileName));

        Directory.CreateDirectory(Path.Combine(Programs, stale[2]));
        using StringWriter output = new();
        Assert.Equal(0, DotnetRuntimeInstall.Remove(output, Into));
        Assert.Equal(["runtime.other"], Leftovers().Select(Path.GetFileName));
    }

    [RuntimeFact]
    public async Task When_the_new_bundle_cannot_be_put_in_place_the_old_one_is_put_back()
    {
        string release = Release(GoodEntries());
        string oldFile = Path.Combine(Into, "host", "fxr", "9.0.1", "hostfxr.dll");
        Directory.CreateDirectory(Path.GetDirectoryName(oldFile)!);
        File.WriteAllText(oldFile, "old");
        DotnetRuntimeInstall.BeforeMoveIntoPlace.Value = (_, _) => throw new IOException("injected: the move failed");
        try
        {
            (int code, string text) = await Run(release);
            Assert.Equal(1, code);
            Assert.Contains("injected", text, StringComparison.Ordinal);
            Assert.Equal("old", File.ReadAllText(oldFile));
            Assert.Empty(Leftovers());
        }
        finally
        {
            DotnetRuntimeInstall.BeforeMoveIntoPlace.Value = null;
        }
    }

    [RuntimeFact]
    public void A_moved_aside_bundle_without_a_bundle_in_place_is_put_back_and_not_deleted()
    {
        string aside = Path.Combine(Programs, "runtime.old-2000000000");
        Bundle(aside, "{}");
        DotnetRuntimeInstall.CleanLeftovers(Programs);
        Assert.Equal("{}", File.ReadAllText(Path.Combine(Into, "bundle.json")));
        Assert.Empty(Leftovers());

        // with a bundle in place, a moved-aside one is a leftover and goes
        Directory.CreateDirectory(aside);
        DotnetRuntimeInstall.CleanLeftovers(Programs);
        Assert.Empty(Leftovers());
        Assert.True(File.Exists(Path.Combine(Into, "bundle.json")));
    }

    [RuntimeFact]
    public void Every_moved_aside_bundle_is_kept_while_none_can_be_put_back()
    {
        string older = Path.Combine(Programs, "runtime.old-2000000001"), newer = Path.Combine(Programs, "runtime.old-2000000002");
        Bundle(older, "older");
        Bundle(newer, "newer");
        Directory.SetCreationTimeUtc(older, DateTime.UtcNow.AddHours(-2));
        Directory.SetCreationTimeUtc(newer, DateTime.UtcNow.AddHours(-1));

        // an open file in each stands for a scanner that holds them: the put-back fails
        using (FileStream holdOlder = new(Path.Combine(older, "bundle.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        using (FileStream holdNewer = new(Path.Combine(newer, "bundle.json"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            DotnetRuntimeInstall.CleanLeftovers(Programs);
        }

        Assert.True(Whole(older), "the older bundle was deleted while no bundle was in place");
        Assert.True(Whole(newer), "the newer bundle was deleted while no bundle was in place");

        // the next run can put the newest back, and then the other one goes
        DotnetRuntimeInstall.CleanLeftovers(Programs);
        Assert.Equal("newer", File.ReadAllText(Path.Combine(Into, "bundle.json")));
        Assert.Empty(Leftovers());
    }

    [RuntimeFact]
    public void An_incomplete_moved_aside_bundle_is_never_put_in_place()
    {
        string older = Path.Combine(Programs, "runtime.old-2000000001"), broken = Path.Combine(Programs, "runtime.old-2000000002");
        Bundle(older, "older");
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "bundle.json"), "broken");   // what a delete that stopped half way can leave
        Directory.SetCreationTimeUtc(older, DateTime.UtcNow.AddHours(-2));
        Directory.SetCreationTimeUtc(broken, DateTime.UtcNow.AddHours(-1));
        DotnetRuntimeInstall.CleanLeftovers(Programs);
        Assert.Equal("older", File.ReadAllText(Path.Combine(Into, "bundle.json")));
        Assert.Empty(Leftovers());

        // only an incomplete one: nothing is put in place, and it is kept
        Directory.Delete(Into, true);
        Directory.CreateDirectory(broken);
        File.WriteAllText(Path.Combine(broken, "bundle.json"), "broken");
        DotnetRuntimeInstall.CleanLeftovers(Programs);
        Assert.False(Directory.Exists(Into));
        Assert.True(Directory.Exists(broken));
    }

    private static bool Whole(string dir) => GoodEntries().All(name => File.Exists(Path.Combine(dir, name.Replace('/', Path.DirectorySeparatorChar))));

    /// <summary>A complete bundle folder (the files the zip check asks for) whose bundle.json holds <paramref name="note"/>.</summary>
    private static void Bundle(string dir, string note)
    {
        foreach (string name in GoodEntries())
        {
            string file = Path.Combine(dir, name.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, name == "bundle.json" ? note : "x");
        }
    }

    private string BigZip(string name, bool lie)
    {
        // two entries that each expand to 600 KB, so together they are over a 1 MB total
        string zip = Path.Combine(folder, name);
        using (FileStream fs = File.Create(zip))
        using (ZipArchive archive = new(fs, ZipArchiveMode.Create))
        {
            foreach (string entryName in GoodEntries())
            {
                using Stream w = archive.CreateEntry(entryName).Open();
                bool big = entryName is "host/fxr/9.0.19/hostfxr.dll" or "shared/Microsoft.NETCore.App/9.0.19/hostpolicy.dll";
                if (big) w.Write(new byte[600 * 1024]);
                else w.WriteByte((byte)'x');
            }
        }

        if (!lie) return zip;
        byte[] bytes = File.ReadAllBytes(zip);
        for (int i = 0; i + 30 < bytes.Length; i++)
        {
            // local file header (PK 03 04): uncompressed size at 22; central directory header (PK 01 02): at 24
            bool local = bytes[i] == 'P' && bytes[i + 1] == 'K' && bytes[i + 2] == 3 && bytes[i + 3] == 4;
            bool central = bytes[i] == 'P' && bytes[i + 1] == 'K' && bytes[i + 2] == 1 && bytes[i + 3] == 2;
            if (!local && !central) continue;
            int at = i + (local ? 22 : 24);
            bytes[at] = 1;
            bytes[at + 1] = bytes[at + 2] = bytes[at + 3] = 0;
        }

        File.WriteAllBytes(zip, bytes);
        return zip;
    }

    [Fact]
    public void A_zip_whose_entries_together_expand_beyond_the_total_is_refused_and_leaves_nothing()
    {
        string stage = Path.Combine(folder, "stage-over");
        string? problem = DotnetRuntimeInstall.Unpack(BigZip("over.zip", lie: false), stage, maxBytes: 1024 * 1024);
        Assert.NotNull(problem);
        Assert.Contains("more than", problem, StringComparison.Ordinal);
        Assert.False(Directory.Exists(stage), "nothing is left behind");
    }

    [Fact]
    public void A_zip_that_declares_small_sizes_cannot_produce_more_bytes_than_it_declares()
    {
        // the size check counts what the zip declares; this holds only because the zip reader hands out no more than that. If a runtime change breaks it, this fails.
        string stage = Path.Combine(folder, "stage-lying");
        Assert.Null(DotnetRuntimeInstall.Unpack(BigZip("lying.zip", lie: true), stage, maxBytes: 1024 * 1024));
        Assert.Equal(1, new FileInfo(Path.Combine(stage, "host", "fxr", "9.0.19", "hostfxr.dll")).Length);
    }
}
