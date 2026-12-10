using System.IO;
using System.Runtime.InteropServices;
using NAudio.Wave;

namespace Ample.Serendipity.Playback;

/// <summary>Opens a sound file of the project for listening (not for a build: the build decodes with the engine) and reads its waveform.</summary>
public static class SoundFiles
{
    /// <summary>The extensions the preview can open: WAV with the WAV reader, the rest with Media Foundation of Windows.</summary>
    public static IReadOnlyList<string> Extensions { get; } = [".wav", ".mp3", ".flac", ".m4a", ".aif", ".aiff", ".ogg"];

    /// <summary>Gets whether a path is a sound file by its extension.</summary>
    /// <param name="path">The path.</param>
    /// <returns>True for a sound file.</returns>
    public static bool IsSound(string path) => Extensions.Contains(Path.GetExtension(path ?? string.Empty).ToLowerInvariant());

    /// <summary>Opens a sound file as a seekable stream; the caller owns it.</summary>
    /// <param name="path">The full path (already checked to be inside the project).</param>
    /// <returns>The stream.</returns>
    /// <exception cref="InvalidDataException">The file cannot be read as sound on this machine.</exception>
    public static WaveStream Open(string path)
    {
        try
        {
            if (string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase)) return new WaveFileReader(path);
            return new MediaFoundationReader(path);
        }
        catch (Exception ex) when (ex is FormatException or COMException or InvalidOperationException or ArgumentException or EndOfStreamException)
        {
            throw new InvalidDataException(Path.GetFileName(path) + " cannot be played here: " + ex.Message, ex);
        }
    }

    /// <summary>Reads the waveform of a sound (the lowest and highest sample of each column over all channels).</summary>
    /// <param name="sound">The sound, read from its start (its position is moved).</param>
    /// <param name="columns">The columns.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The peaks.</returns>
    public static WavePeaks Peaks(WaveStream sound, int columns, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sound);
        sound.Position = 0;
        ISampleProvider samples = sound.ToSampleProvider();
        int channels = Math.Max(1, samples.WaveFormat.Channels);
        double seconds = sound.TotalTime.TotalSeconds;
        long frames = Math.Max(1, (long)(seconds * samples.WaveFormat.SampleRate));
        int count = (int)Math.Clamp(columns, 1, Math.Max(1, frames));
        float[] min = new float[count], max = new float[count];
        float[] buffer = new float[8192 * channels];
        long frame = 0;
        int read;
        while ((read = samples.Read(buffer, 0, buffer.Length)) > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            for (int i = 0; i < read; i++)
            {
                long f = frame + (i / channels);
                int column = (int)Math.Min(count - 1, f * count / frames);
                float v = buffer[i];
                if (v < min[column]) min[column] = v;
                if (v > max[column]) max[column] = v;
            }

            frame += read / channels;
        }

        sound.Position = 0;
        return new WavePeaks(min, max, seconds);
    }
}
