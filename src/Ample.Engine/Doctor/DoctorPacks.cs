using System.Buffers.Binary;
using Ample.Storage.Takes;

namespace Ample.Engine.Doctor;

/// <summary>
/// M9 and M1: the deeper checks of the Doctor (no window). A SoundFont that was found is also opened: a cut-off download or a file that is not a SoundFont
/// is named, not only a missing one. The pack folders are looked through for other SoundFonts (bounded: a few levels, a few hundred files, no links followed),
/// and the storage of the project says when it is over its soft limit or the disk is nearly full.
/// </summary>
public static class DoctorPacks
{
    /// <summary>How many SoundFont files a pack scan looks at, at most.</summary>
    public const int MaxFiles = 300;

    /// <summary>How deep below a pack folder a scan looks.</summary>
    public const int MaxDepth = 4;

    /// <summary>Says what is wrong with the start of a SoundFont file, or null when it looks whole.</summary>
    /// <param name="head">The first 12 bytes of the file (fewer when it is shorter).</param>
    /// <param name="length">The length of the file.</param>
    /// <returns>The problem, or null.</returns>
    public static string? SoundFontProblem(ReadOnlySpan<byte> head, long length)
    {
        if (length < 12 || head.Length < 12) return "the file is too short to be a SoundFont";
        bool riff = head[0] == (byte)'R' && head[1] == (byte)'I' && head[2] == (byte)'F' && head[3] == (byte)'F';
        bool sfbk = head[8] == (byte)'s' && head[9] == (byte)'f' && head[10] == (byte)'b' && head[11] == (byte)'k';
        if (!riff || !sfbk) return "the file is not a SoundFont (no RIFF sfbk header)";
        long declared = BinaryPrimitives.ReadUInt32LittleEndian(head[4..8]) + 8L;
        if (declared > length) return $"the file is cut off ({length:N0} of {declared:N0} bytes); install it again";
        return null;
    }

    /// <summary>Opens a SoundFont and checks its start.</summary>
    /// <param name="path">The file.</param>
    /// <returns>The problem, or null.</returns>
    public static string? SoundFontProblem(string path)
    {
        try
        {
            using FileStream s = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> head = stackalloc byte[12];
            int read = s.ReadAtLeast(head, 12, throwOnEndOfStream: false);
            return SoundFontProblem(head[..read], s.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // never the message of the exception: it holds the folders of this machine
            return ex is UnauthorizedAccessException ? "the file cannot be read (no permission)" : "the file cannot be read";
        }
    }

    /// <summary>The check of the General MIDI SoundFont: the one found is opened too.</summary>
    /// <param name="found">The check that <see cref="PackReport.Checks"/> made.</param>
    /// <param name="problem">What <see cref="SoundFontProblem(string)"/> said of the file, or null.</param>
    /// <returns>The check to show.</returns>
    public static DoctorCheck SoundFont(DoctorCheck found, string? problem) =>
        found.State != DoctorState.Ok || problem is null
            ? found
            : found with { State = DoctorState.Missing, Detail = found.Detail + ": " + problem, Hint = "Install it again with: " + PackReport.InstallCommand };

    /// <summary>Looks through the pack folders for SoundFonts that are damaged (bounded, no links followed).</summary>
    /// <param name="folders">The pack folders.</param>
    /// <param name="problemOf">Checks one file.</param>
    /// <param name="shown">How a path is written, or null for the whole path.</param>
    /// <param name="cancellationToken">Stops the scan.</param>
    /// <returns>One check per damaged file, or one line that they are fine; a note when the scan stopped at its limit.</returns>
    public static IReadOnlyList<DoctorCheck> Scan(
        IEnumerable<string> folders, Func<string, string?> problemOf, Func<string, string>? shown = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(problemOf);
        shown ??= path => path;
        EnumerationOptions options = new()
        {
            RecurseSubdirectories = true,
            MaxRecursionDepth = MaxDepth,
            IgnoreInaccessible = true,
            AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.System,
        };
        List<DoctorCheck> bad = [];
        int seen = 0;
        bool capped = false;
        foreach (string folder in folders.Where(Directory.Exists))
        {
            // every file, so a folder with many files and no SoundFont can be stopped too
            foreach (string file in Directory.EnumerateFiles(folder, "*", options))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!file.EndsWith(".sf2", StringComparison.OrdinalIgnoreCase)) continue;
                if (++seen > MaxFiles)
                {
                    capped = true;
                    break;
                }

                if (problemOf(file) is not { } problem) continue;
                bad.Add(new DoctorCheck("SoundFont in a pack", DoctorState.Warn, shown(file) + ": " + problem, "Replace or remove the file; songs that use it sound wrong or fail."));
            }

            if (capped) break;
        }

        int count = Math.Min(seen, MaxFiles);
        if (bad.Count == 0) bad.Add(new DoctorCheck("SoundFonts in the packs", DoctorState.Ok, $"{count} file(s) checked, all whole", string.Empty));
        if (capped) bad.Add(new DoctorCheck("SoundFonts in the packs", DoctorState.Warn, $"only the first {MaxFiles} files were checked", string.Empty));
        return bad;
    }

    /// <summary>The storage of the project as a check (M1): over the soft limit of the takes, or little free disk.</summary>
    /// <param name="o">The overview.</param>
    /// <param name="places">The menus of the front, or null for the native Studio.</param>
    /// <returns>The check.</returns>
    public static DoctorCheck Storage(StorageOverview o, DoctorPlaces? places = null)
    {
        ArgumentNullException.ThrowIfNull(o);
        places ??= DoctorPlaces.Studio;
        string used = $"takes use {DoctorReport.Size(o.DataBytes)}, {DoctorReport.Size(o.FreeBytes)} free on the disk";
        if (o.LowDisk) return new DoctorCheck("Storage", DoctorState.Missing, used + " (low)", places.FullDisk);
        if (o.OverLimit) return new DoctorCheck("Storage", DoctorState.Warn, used + $" (over the soft limit of {o.SoftLimitGb:0.#} GB)", places.CleanUp);
        return new DoctorCheck("Storage", DoctorState.Ok, used, string.Empty);
    }
}
