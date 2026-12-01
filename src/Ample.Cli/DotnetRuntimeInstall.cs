using System.IO.Compression;
using System.Text.RegularExpressions;
using Ample.Core.Abstractions;
using Ample.Storage.Security;

namespace Ample.Cli;

/// <summary>
/// The .NET runtime bundle (<c>ample packs install dotnet-runtime</c>): the host and the two runtimes that the Windows studio (Stairway) and the tray hub need, as the folder
/// <c>runtime</c> next to the programs. They look there first (AppHostRelativeDotNet), so a person with no .NET 9 Desktop Runtime and no administrator permission can run them.
/// The pack is built by the release (<c>install/msi/build-runtime-bundle.ps1</c>) and listed with its SHA-256 in the signed release manifest, which is checked against the keys
/// that are built into the program before anything else is downloaded; the zip must match the manifest and hold exactly the expected shape. Windows x64 only.
/// </summary>
internal static partial class DotnetRuntimeInstall
{
    internal const string AssetName = "ample-dotnet-runtime-win-x64.zip";
    internal const string FolderName = "runtime";
    internal const long MaxPackBytes = 200L * 1024 * 1024;
    internal const long MaxUnpackedBytes = 600L * 1024 * 1024;
    internal const int MaxEntries = 4000;

    // what the zip may hold: everything under the version folders of the host and the two runtimes (major 9), the folders above them (as a zip tool writes them), the licences of
    // .NET and the note of the versions; nothing else, at no level
    [GeneratedRegex(
        @"^((host/fxr|shared/Microsoft\.NETCore\.App|shared/Microsoft\.WindowsDesktop\.App)/9\.\d+\.\d+/.*"
        + @"|(host|host/fxr|shared|shared/Microsoft\.NETCore\.App|shared/Microsoft\.WindowsDesktop\.App)/"
        + @"|LICENSE\.txt|ThirdPartyNotices\.txt|bundle\.json)$",
        RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AllowedPath();

    [GeneratedRegex(@"^host/fxr/9\.\d+\.\d+/hostfxr\.dll$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HostFxr();

    [GeneratedRegex(@"^shared/Microsoft\.NETCore\.App/9\.\d+\.\d+/hostpolicy\.dll$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex HostPolicy();

    [GeneratedRegex(@"^shared/Microsoft\.WindowsDesktop\.App/9\.\d+\.\d+/PresentationFramework\.dll$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Wpf();

    /// <summary>Whether this program can use the pack: a 64-bit Windows.</summary>
    internal static bool Supported() => OperatingSystem.IsWindows() && System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64;

    /// <summary>
    /// Installs the pack into <paramref name="into"/> (a folder named runtime). <paramref name="baseUrl"/> is the folder that holds the manifest and the pack (an https address of a
    /// release, or, for tests, a file or loopback address). <paramref name="verifyManifest"/> returns the signer's key id or throws; the default checks the keys built into the program.
    /// </summary>
    internal static async Task<int> RunAsync(
        TextWriter output, string into, string version, string baseUrl, Func<string, string>? verifyManifest, CancellationToken token, Action<int, string>? progress = null)
    {
        verifyManifest ??= ReleaseTrust.VerifyFile;
        if (Environment.IsPrivilegedProcess)
        {
            output.WriteLine("Do not run this as an administrator: the runtime bundle belongs to one person, in their own AMPLE folder. Run it as yourself.");
            return 2;
        }

        if (!Supported())
        {
            output.WriteLine("The runtime bundle is built for Windows x64 only.");
            return 2;
        }

        string final = Path.GetFullPath(into).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(Path.GetFileName(final), FolderName, StringComparison.Ordinal) || Path.GetDirectoryName(final) is not { Length: > 0 } parent || !Directory.Exists(parent))
        {
            output.WriteLine($"The runtime bundle goes into a folder named '{FolderName}' inside an existing folder (next to the AMPLE programs): '{into}' is not one.");
            return 2;
        }

        if (File.Exists(final) || (Directory.Exists(final) && new DirectoryInfo(final).Attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            output.WriteLine($"'{final}' is a file or a link, not a folder: nothing was installed.");
            return 2;
        }

        CleanLeftovers(parent);
        if (Directory.Exists(final) && FindInUse(final) is { } loaded)
        {
            output.WriteLine($"{InUseMessage} ({Path.GetFileName(loaded)} is loaded.) Nothing was changed.");
            return 1;
        }

        string temp = Path.Combine(Path.GetTempPath(), "ample-dotnet-runtime-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        string stage = final + ".installing-" + Environment.ProcessId;
        try
        {
            // 1. the manifest, checked against the keys built into the program BEFORE anything else is downloaded
            string manifest = Path.Combine(temp, $"ample-{version}.manifest.json");
            progress?.Invoke(5, $"Connecting to {new Uri(baseUrl).Host} for the release manifest");
            if (!await KodaBrowserInstall.TryFetchAsync(output, $"{baseUrl.TrimEnd('/')}/ample-{version}.manifest.json", manifest, 1024 * 1024, token).ConfigureAwait(false)
                || !await KodaBrowserInstall.TryFetchAsync(output, $"{baseUrl.TrimEnd('/')}/ample-{version}.manifest.json.sig", manifest + ".sig", 64 * 1024, token).ConfigureAwait(false))
            {
                return 1;
            }

            progress?.Invoke(10, "Checking the signature of the release manifest");
            try
            {
                string signer = verifyManifest(manifest);
                output.WriteLine($"The release manifest is signed by key {signer}.");
            }
            catch (AmpleException ex)
            {
                output.WriteLine("The release manifest is not signed by an AMPLE release key: " + ex.Message + " Nothing was installed.");
                return 1;
            }

            // 2. the pack, as the manifest lists it
            (string? sha256, long size) = KodaBrowserInstall.FindArtefact(manifest, AssetName);
            if (sha256 is null)
            {
                output.WriteLine($"{AssetName} is not listed in the release manifest of {version}. Nothing was installed.");
                return 1;
            }

            if (size <= 0 || size > MaxPackBytes)
            {
                output.WriteLine($"{AssetName} has an unreasonable size in the manifest ({size} bytes). Nothing was installed.");
                return 1;
            }

            string zip = Path.Combine(temp, AssetName);
            output.WriteLine($"Fetching {AssetName} ({size / 1024 / 1024} MB)...");
            progress?.Invoke(15, $"Downloading the .NET runtime bundle ({size / 1024 / 1024} MB)");
            if (!await KodaBrowserInstall.TryFetchAsync(output, $"{baseUrl.TrimEnd('/')}/{AssetName}", zip, MaxPackBytes, token).ConfigureAwait(false)) return 1;
            progress?.Invoke(70, "Checking the SHA-256 of the runtime bundle");
            string actual = Convert.ToHexStringLower(await KodaBrowserInstall.HashAsync(zip, token).ConfigureAwait(false));
            if (!string.Equals(actual, sha256, StringComparison.OrdinalIgnoreCase))
            {
                output.WriteLine("The download does not match the manifest (SHA-256). Nothing was installed.");
                return 1;
            }

            // 3. unpack into a staging folder next to the final one, with every entry checked first
            progress?.Invoke(75, "Unpacking the runtime bundle");
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            string? problem = Unpack(zip, stage);
            if (problem is not null)
            {
                output.WriteLine(problem + " Nothing was installed.");
                return 1;
            }

            // 4. switch: the old bundle (if any) is moved aside first and removed only when the new one is in place. A running program does NOT stop the move (Windows lets a folder
            // with loaded dlls be renamed, and only the later delete fails), so use is checked first, by opening every dll for writing (a loaded dll refuses that)
            progress?.Invoke(95, "Putting the runtime bundle in place");
            string? old = null;
            if (Directory.Exists(final))
            {
                if (FindInUse(final) is { } busy)
                {
                    TryDelete(stage);
                    output.WriteLine($"{InUseMessage} ({Path.GetFileName(busy)} is loaded.) Nothing was changed.");
                    return 1;
                }

                old = final + ".old-" + Environment.ProcessId;
                try
                {
                    Directory.Move(final, old);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    TryDelete(stage);
                    output.WriteLine(InUseMessage + " Nothing was changed.");
                    return 1;
                }
            }

            Directory.Move(stage, final);
            if (old is not null)
            {
                try
                {
                    Directory.Delete(old, recursive: true);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    output.WriteLine($"The new bundle is in place; the old one could not be removed completely: {old} (it is removed the next time this runs).");
                }
            }

            output.WriteLine($"Installed the runtime bundle: {final}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or HttpRequestException or InvalidDataException)
        {
            output.WriteLine("The runtime bundle could not be installed: " + ex.Message);
            return 1;
        }
        finally
        {
            // a locked temporary file must not hide the result; what stays is cleaned up by the next run
            TryDelete(temp);
            TryDelete(stage);
        }

        progress?.Invoke(100, "The runtime bundle is installed");
        return 0;
    }

    internal const string InUseMessage = "The runtime folder is in use (AMPLE Studio or the tray hub runs from it): close AMPLE Studio and the tray hub first, then try again.";

    /// <summary>
    /// The first dll under <paramref name="folder"/> that a running program has loaded, else null. Windows lets a folder with loaded dlls be renamed (only the later delete fails),
    /// so a move proves nothing; a loaded dll cannot be opened for writing, which is what this tries (nothing is written). A file that cannot be opened for another reason counts as in use.
    /// </summary>
    internal static string? FindInUse(string folder)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(folder, "*.dll", SearchOption.AllDirectories))
            {
                try
                {
                    using FileStream probe = new(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    return file;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return folder;
        }

        return null;
    }

    private static void TryDelete(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // stays behind; CleanLeftovers removes it the next time
        }
    }

    /// <summary>
    /// Removes what an earlier run left next to the bundle (runtime.installing-N, runtime.old-N, runtime.removing-N), unless the process N still runs (it may be at work).
    /// A link is never followed.
    /// </summary>
    internal static void CleanLeftovers(string parent)
    {
        string[] kinds = [FolderName + ".installing-", FolderName + ".old-", FolderName + ".removing-"];
        try
        {
            foreach (string dir in Directory.GetDirectories(parent, FolderName + ".*"))
            {
                string name = Path.GetFileName(dir);
                string? kind = kinds.FirstOrDefault(k => name.StartsWith(k, StringComparison.Ordinal));
                if (kind is null || !int.TryParse(name.AsSpan(kind.Length), out int pid)) continue;
                if (pid != Environment.ProcessId && IsRunning(pid)) continue;
                if (new DirectoryInfo(dir).Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
                TryDelete(dir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // cleaning up is best effort
        }
    }

    private static bool IsRunning(int pid)
    {
        try
        {
            using System.Diagnostics.Process process = System.Diagnostics.Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    /// <summary>
    /// Removes the runtime bundle: only a folder named runtime that holds a bundle.json (so never another folder by mistake) and is not a link. A program that runs from it
    /// (Stairway, the tray hub) has dlls loaded: that is checked first and nothing is touched, and the person is told to close it. Otherwise the folder is renamed aside whole
    /// and deleted; what a failed delete leaves is removed the next time.
    /// </summary>
    internal static int Remove(TextWriter output, string into)
    {
        string final = Path.GetFullPath(into).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!string.Equals(Path.GetFileName(final), FolderName, StringComparison.Ordinal))
        {
            output.WriteLine($"The runtime bundle is a folder named '{FolderName}': '{into}' is not one. Nothing was removed.");
            return 2;
        }

        if (Path.GetDirectoryName(final) is { Length: > 0 } parent) CleanLeftovers(parent);
        if (!Directory.Exists(final))
        {
            output.WriteLine("There is no runtime bundle to remove.");
            return 0;
        }

        if (new DirectoryInfo(final).Attributes.HasFlag(FileAttributes.ReparsePoint) || !File.Exists(Path.Combine(final, "bundle.json")))
        {
            output.WriteLine($"'{final}' is a link or does not hold a bundle.json, so it is not a runtime bundle made by AMPLE. Nothing was removed.");
            return 2;
        }

        if (FindInUse(final) is { } busy)
        {
            output.WriteLine($"{InUseMessage} ({Path.GetFileName(busy)} is loaded.) Nothing was removed.");
            return 1;
        }

        string aside = final + ".removing-" + Environment.ProcessId;
        try
        {
            Directory.Move(final, aside);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            output.WriteLine(InUseMessage + " Nothing was removed.");
            return 1;
        }

        try
        {
            Directory.Delete(aside, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            output.WriteLine($"The bundle is out of use, but a part could not be deleted: {aside} ({ex.Message})");
            return 1;
        }

        output.WriteLine("Removed the runtime bundle.");
        return 0;
    }

    private static string LimitMessage(long maxBytes) =>
        "The zip would unpack to more than " + (maxBytes >= 1024 * 1024 ? maxBytes / 1024 / 1024 + " MB." : maxBytes + " bytes.");

    /// <summary>
    /// Unpacks the bundle into <paramref name="stage"/> after checking every entry: no unsafe path, only the expected top level (the host, the two runtimes of major 9, the licences and
    /// bundle.json), a limit on the number of entries and on the bytes that are really produced, and the files that the host needs present. Returns the reason when the zip is refused
    /// (and leaves nothing behind), else null.
    /// </summary>
    internal static string? Unpack(string zipPath, string stage, long maxBytes = MaxUnpackedBytes)
    {
        using ZipArchive archive = ZipFile.OpenRead(zipPath);
        if (archive.Entries.Count > MaxEntries) return $"The zip holds more than {MaxEntries} entries.";
        long total = 0;
        bool fxr = false, policy = false, wpf = false, note = false;
        foreach (ZipArchiveEntry entry in archive.Entries)
        {
            string path = entry.FullName;
            string[] parts = path.Split('/', '\\');
            if (path.Length == 0 || path.StartsWith('/') || path.StartsWith('\\') || path.Contains(':') || path.Contains('\\') || parts.Contains("..") || path.Contains('\0'))
            {
                return $"The zip holds an unsafe path ('{path}').";
            }

            if (!AllowedPath().IsMatch(path)) return $"The zip holds a file that is not part of the bundle ('{path}').";
            total += entry.Length;
            if (total > maxBytes) return LimitMessage(maxBytes);
            fxr |= HostFxr().IsMatch(path);
            policy |= HostPolicy().IsMatch(path);
            wpf |= Wpf().IsMatch(path);
            note |= path == "bundle.json";
        }

        if (!fxr || !policy || !wpf || !note) return "The zip does not hold the expected bundle (the host, Microsoft.NETCore.App, Microsoft.WindowsDesktop.App and bundle.json).";

        string stageFull = Path.GetFullPath(stage).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        try
        {
            Directory.CreateDirectory(stage);
            long remaining = maxBytes;   // the bytes really produced count, not the size the zip says: every entry gets what is left
            foreach (ZipArchiveEntry entry in archive.Entries)
            {
                string target = Path.GetFullPath(Path.Combine(stage, entry.FullName));
                if (!target.StartsWith(stageFull, StringComparison.OrdinalIgnoreCase)) return $"The zip holds a path outside its folder ('{entry.FullName}').";
                if (entry.FullName.EndsWith('/'))
                {
                    Directory.CreateDirectory(target);
                    continue;
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                remaining -= Ample.Audio.IO.SafeZip.ExtractEntry(entry, target, remaining);
            }

            return null;
        }
        catch (AmpleException)
        {
            Directory.Delete(stage, recursive: true);
            return LimitMessage(maxBytes);
        }
        catch
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
            throw;
        }
    }
}
