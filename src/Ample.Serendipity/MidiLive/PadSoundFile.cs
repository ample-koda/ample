using System.IO;
using System.Security.Cryptography;
using Ample.Audio.Engine;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.MidiLive;

/// <summary>A sound file that was brought into the project for a pad.</summary>
/// <param name="Folder">Its folder in the project.</param>
/// <param name="Sample">Its name without the extension.</param>
/// <param name="Seconds">How long it is.</param>
public sealed record PadSoundCopy(string Folder, string Sample, double Seconds);

/// <summary>
/// Copies a sound file into the project for a pad: a WAV as it is, another kind as a 16-bit WAV. The folder and the name are made here, never taken from the text of the path; a name
/// that is taken gets a number, and the same file twice is one file. Off the window's thread.
/// </summary>
public static class PadSoundFile
{
    /// <summary>The longest sound of a pad, in seconds.</summary>
    public const int MostSeconds = 60;

    private const long MostBytes = 200L * 1024 * 1024;
    private const int MostName = 40;

    private static readonly HashSet<string> Devices =
        [.. new[] { "con", "prn", "aux", "nul" }, .. Enumerable.Range(0, 10).SelectMany(i => new[] { $"com{i}", $"lpt{i}" })];

    /// <summary>The folder of the sounds of a kit.</summary>
    /// <param name="block">The name of the drums block.</param>
    /// <returns>The folder in the project.</returns>
    public static string FolderOf(string block) => "samples/" + Plain(block, "pads") + "-pads";

    /// <summary>A name that a song and every file system can hold: small letters, digits and dashes.</summary>
    /// <param name="text">A name from outside.</param>
    /// <param name="without">The name when nothing of it is left.</param>
    /// <returns>The name.</returns>
    public static string Plain(string text, string without)
    {
        ArgumentNullException.ThrowIfNull(text);
        string letters = string.Concat(text.Normalize(System.Text.NormalizationForm.FormD).ToLowerInvariant()
            .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
            .Select(c => char.IsAsciiLetterOrDigit(c) ? c : '-'));
        string name = string.Join('-', letters.Split('-', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > MostName) name = name[..MostName].TrimEnd('-');
        if (name.Length == 0) name = without;
        // a file that is named like a note (c3) is a pitched sample in a folder, and CON or COM1 is a device of Windows
        return SampleSet.NoteOf(name) is not null || Devices.Contains(name) ? "pad-" + name : name;
    }

    /// <summary>Whether the file of a sound is there.</summary>
    /// <param name="root">The folder of the project.</param>
    /// <param name="sound">The sound.</param>
    /// <returns>True when it is.</returns>
    public static bool IsThere(string root, PadSound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        try
        {
            return File.Exists(ProjectPath.Resolve(new PhysicalFileSystem(), root, $"{sound.Folder}/{sound.Sample}.wav"));
        }
        catch (AmpleException)
        {
            return false;   // a path that leads out of the project is no file of it
        }
    }

    /// <summary>Copies a file.</summary>
    /// <param name="root">The folder of the project.</param>
    /// <param name="block">The drums block it is for.</param>
    /// <param name="path">The file: from Windows, or in the project.</param>
    /// <returns>The copy, or why there is none.</returns>
    public static (PadSoundCopy? Copy, string? Error) Copy(string root, string block, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string shown = Path.GetFileName(path);
        try
        {
            if (!SoundFiles.IsSound(path)) return (null, $"{shown} is not a sound file.");
            FileInfo file = new(path);
            if (!file.Exists) return (null, $"{shown} is not there.");
            if (file.Length > MostBytes) return (null, $"{shown} is larger than 200 MB.");
            (byte[] wav, double seconds) = Wav(path);
            if (seconds > MostSeconds) return (null, $"{shown} is longer than {MostSeconds} seconds.");
            if (seconds <= 0) return (null, $"{shown} has no sound.");
            _ = SampleSet.ReadWav(wav, 44_100);   // the reader of the engine has the last word: what it refuses is not copied
            string folder = FolderOf(block), sample = Plain(Path.GetFileNameWithoutExtension(path), "sound");
            return Write(root, folder, sample, wav) is { } name ? (new PadSoundCopy(folder, name, seconds), null) : (null, "There is no free file name for it.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException or InvalidDataException or FormatException or System.Runtime.InteropServices.COMException)
        {
            return (null, $"{shown} was not copied: {ex.Message}");
        }
    }

    // what the engine reads as it is; another kind is written anew. One file it cannot read would silence the whole folder
    private static bool IsRead(WaveFormat f) => f.Channels is 1 or 2
        && ((f.Encoding == WaveFormatEncoding.Pcm && f.BitsPerSample is 8 or 16 or 24 or 32) || (f.Encoding == WaveFormatEncoding.IeeeFloat && f.BitsPerSample == 32));

    // an extensible header says the same in another place: the first two bytes of its sub format are the plain code
    private static WaveFormat Plain(WaveFormat f)
    {
        if (f.Encoding != WaveFormatEncoding.Extensible) return f;
        byte[] more = f is WaveFormatExtraData { ExtraData: { Length: >= 8 } extra } ? extra : throw new InvalidDataException("its format is not known.");
        return WaveFormat.CreateCustomFormat((WaveFormatEncoding)BitConverter.ToUInt16(more, 6), f.SampleRate, f.Channels, f.AverageBytesPerSecond, f.BlockAlign, f.BitsPerSample);
    }

    // a WAV the engine reads keeps its bytes (its loops, its 24 bits), one with an extensible header its samples; everything else is decoded, up to the longest sound and no further
    private static (byte[] Bytes, double Seconds) Wav(string path)
    {
        using WaveStream sound = SoundFiles.Open(path);
        ISampleProvider samples;
        if (sound is WaveFileReader wav)
        {
            double length = wav.TotalTime.TotalSeconds;
            WaveFormat format = Plain(wav.WaveFormat);
            if (IsRead(format))
            {
                if (length > MostSeconds || wav.WaveFormat.Encoding != WaveFormatEncoding.Extensible) return (length > MostSeconds ? [] : File.ReadAllBytes(path), length);
                using MemoryStream same = new();
                using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(same), format))
                {
                    byte[] some = new byte[format.BlockAlign * 4096];   // whole frames: the reader refuses a size that cuts one, as the buffer of CopyTo does with 24 bits
                    int count;
                    while ((count = wav.Read(some, 0, some.Length)) > 0) writer.Write(some, 0, count);
                }

                return (same.ToArray(), length);
            }

            samples = new RawSourceWaveStream(wav, format).ToSampleProvider();
        }
        else
        {
            samples = sound.ToSampleProvider();
        }

        int channels = samples.WaveFormat.Channels, rate = samples.WaveFormat.SampleRate;
        if (channels > 2) throw new InvalidDataException("it has more than two channels.");
        using MemoryStream made = new();
        long frames = 0;
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(made), new WaveFormat(rate, 16, channels)))
        {
            float[] buffer = new float[rate * channels];
            int read;
            while ((read = samples.Read(buffer, 0, buffer.Length)) > 0 && frames <= (long)MostSeconds * rate)
            {
                writer.WriteSamples(buffer, 0, read);
                frames += read / channels;
            }
        }

        return (made.ToArray(), frames / (double)rate);
    }

    private static string? Write(string root, string folder, string sample, byte[] wav)
    {
        PhysicalFileSystem fs = new();
        for (int n = 1; n < 100; n++)
        {
            string name = n == 1 ? sample : sample + "-" + n.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string relative = folder + "/" + name + ".wav";
            string full = ProjectPath.Resolve(fs, root, relative);
            if (File.Exists(full))
            {
                if (IsSame(full, wav)) return name;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(full)!);
            full = ProjectPath.Resolve(fs, root, relative);   // again, now that the folder exists: no link may lead out of the project
            try
            {
                AtomicFile.WriteNew(full, wav, overwrite: false);
                return name;
            }
            catch (IOException) when (File.Exists(full))
            {
                // somebody made a file of that name meanwhile: the next number
            }
        }

        return null;
    }

    private static bool IsSame(string full, byte[] wav) =>
        new FileInfo(full).Length == wav.Length && SHA256.HashData(File.ReadAllBytes(full)).AsSpan().SequenceEqual(SHA256.HashData(wav));
}
