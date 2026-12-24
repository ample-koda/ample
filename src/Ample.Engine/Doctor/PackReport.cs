using Ample.Audio.IO;

namespace Ample.Engine.Doctor;

/// <summary>M8: what the sound packs look like on this machine (no window): the folders in lookup order and whether the General MIDI SoundFont is found.</summary>
public static class PackReport
{
    /// <summary>The SoundFont that instruments need, as a path below a pack folder.</summary>
    public const string SoundFont = "licensed/musescore-general/MuseScore_General.sf2";

    /// <summary>The command that installs it.</summary>
    public const string InstallCommand = "ample packs install soundfont";

    /// <summary>Describes the pack folders and the SoundFont.</summary>
    /// <param name="folders">The folders in lookup order.</param>
    /// <param name="exists">Whether a folder exists.</param>
    /// <param name="soundFontPath">Where the SoundFont was found, or null.</param>
    /// <param name="shown">How a path is written, or null for the whole path (a server gives <see cref="DoctorPaths.Shown"/>).</param>
    /// <param name="places">The menus of the front, or null for the native Studio.</param>
    /// <returns>The check of the SoundFont, then one line per folder.</returns>
    public static IReadOnlyList<DoctorCheck> Checks(IReadOnlyList<string> folders, Func<string, bool> exists, string? soundFontPath, Func<string, string>? shown = null, DoctorPlaces? places = null)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(exists);
        shown ??= path => path;
        List<DoctorCheck> checks =
        [
            soundFontPath is not null
                ? new DoctorCheck("SoundFont (General MIDI)", DoctorState.Ok, shown(soundFontPath), string.Empty)
                : new DoctorCheck("SoundFont (General MIDI)", DoctorState.Warn, "not found in any pack folder", (places ?? DoctorPlaces.Studio).InstallSoundFont),
        ];
        checks.AddRange(folders.Select(f => new DoctorCheck(
            "Pack folder",
            DoctorState.Ok,
            exists(f) ? shown(f) : shown(f) + " (does not exist yet; it is only looked in when it does)",
            string.Empty)));
        return checks;
    }

    /// <summary>Reads the machine. A pack folder of the project that is a link out of the project is not looked in.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="deep">Also open the SoundFont and look through the pack folders for damaged ones (the Doctor; slow, never on the window's thread).</param>
    /// <param name="shown">How a path is written, or null for the whole path.</param>
    /// <param name="places">The menus of the front, or null for the native Studio.</param>
    /// <param name="cancellationToken">Stops the scan of the folders.</param>
    /// <returns>The checks.</returns>
    public static IReadOnlyList<DoctorCheck> Here(
        string projectRoot, bool deep = false, Func<string, string>? shown = null, DoctorPlaces? places = null, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<string> folders = [.. AmpleHome.PackFolders(AmpleHome.DefaultPath(), null, projectRoot).Where(f => DoctorPaths.StaysPut(projectRoot, f))];
        string? found = DoctorPaths.FindPackFile(projectRoot, SoundFont);
        IReadOnlyList<DoctorCheck> checks = Checks(folders, Directory.Exists, found, shown, places);
        if (!deep) return checks;
        string? problem = found is null ? null : DoctorPacks.SoundFontProblem(found);
        return [DoctorPacks.SoundFont(checks[0], problem), .. checks.Skip(1), .. DoctorPacks.Scan(folders, DoctorPacks.SoundFontProblem, shown, cancellationToken)];
    }
}
