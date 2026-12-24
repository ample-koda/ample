using Ample.Audio.IO;
using Ample.Core.Tests.Instruments;

namespace Ample.Core.Tests;

/// <summary>
/// A General MIDI pack of a few kilobytes for a test (<see cref="Sf2Songs.Rich"/>, made in code: no download and no licence). It is found before every other pack folder, so
/// the test gives the same result on a machine with the real pack and on one without. A font that only lies in the project is not enough: the library of the machine
/// comes before it. No environment variable is set, so tests may run side by side.
/// </summary>
internal static class MiniGmPack
{
    /// <summary>Puts the pack in a project folder and gives it the first place for that folder; <see cref="Remove"/> ends it.</summary>
    /// <param name="projectRoot">The folder the renderers get as the project.</param>
    public static void Install(string projectRoot)
    {
        string packs = Path.Combine(projectRoot, "audio-packs"), folder = Path.Combine(packs, "licensed", "musescore-general");
        Directory.CreateDirectory(folder);
        File.WriteAllBytes(Path.Combine(folder, "MuseScore_General.sf2"), Sf2Songs.Rich());
        AmpleHome.RegisterBuildPacks(projectRoot, [packs]);
    }

    /// <summary>Takes the first place back; the files go with the project folder.</summary>
    /// <param name="projectRoot">The folder given to <see cref="Install"/>.</param>
    public static void Remove(string projectRoot) => AmpleHome.UnregisterBuildPacks(projectRoot);
}
