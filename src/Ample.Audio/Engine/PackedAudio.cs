namespace Ample.Audio.Engine;

/// <summary>
/// How much sound a packed file (mp3, flac, ogg, ...) may unpack to. Silence packs a thousand times and more, so a file of a few megabytes can hold gigabytes of sound (issue 3274).
/// </summary>
public static class PackedAudio
{
    /// <summary>What every file may unpack to, however small it is: 256 MiB, which is 25 minutes of stereo at 44.1 kHz, also when all of it is silence.</summary>
    public const long Always = 256L << 20;

    /// <summary>
    /// How many times its own size a file may unpack to when that is more than <see cref="Always"/>. Speech at 8 kbit/s unpacks about 90 times, mp3 at 128 kbit/s 11 times
    /// and FLAC 2 times, so an hour of stereo (about 660 MB) stays far below it.
    /// </summary>
    public const int Times = 256;

    /// <summary>The most bytes of WAV that are made of a packed file: never more than fit in one array.</summary>
    /// <param name="packed">The size of the file in bytes.</param>
    /// <returns>The limit in bytes.</returns>
    public static long MostBytes(long packed) => Math.Min(Array.MaxLength, Math.Max(Always, Math.Clamp(packed, 0, Array.MaxLength) * Times));

    /// <summary>What is said of a file that unpacks to more.</summary>
    /// <param name="name">The name of the file.</param>
    /// <param name="packed">Its size in bytes.</param>
    /// <returns>The message.</returns>
    public static string TooMuch(string name, long packed) => FormattableString.Invariant(
        $"The audio file '{name}' ({packed / 1048576.0:0.#} MB) unpacks to more than {MostBytes(packed) >> 20} MB of sound, which is not read. Use a shorter part of it, or make a WAV file of it.");
}
