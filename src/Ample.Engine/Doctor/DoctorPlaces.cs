namespace Ample.Engine.Doctor;

/// <summary>Where a front keeps the things the Doctor points at: the same rule, said with the names of the menus the person sees.</summary>
/// <param name="InstallSoundFont">How to get the General MIDI SoundFont.</param>
/// <param name="FullDisk">What to do on a full disk.</param>
/// <param name="CleanUp">Where takes are cleaned up.</param>
/// <param name="Backup">Where a backup is made.</param>
public sealed record DoctorPlaces(string InstallSoundFont, string FullDisk, string CleanUp, string Backup)
{
    /// <summary>Gets the places of the native Studio.</summary>
    public static DoctorPlaces Studio { get; } = new(
        "Install it in Tools > Sound packs (Install the General MIDI SoundFont) or with: " + PackReport.InstallCommand
            + ", or point the Studio at an existing audio-packs folder there.",
        "Free space on the disk, or move the take data in Tools > Project storage.",
        "Clean up in Tools > Project storage.",
        "Make one in Tools > Backups.");

    /// <summary>Gets the places of the web studio.</summary>
    public static DoctorPlaces Web { get; } = new(
        "Install it on the computer that runs AMPLE with: " + PackReport.InstallCommand,
        "Free space on the disk, or clean up in Projects > Storage.",
        "Clean up in Projects > Storage.",
        "Make one in Projects > Backups and export.");
}
