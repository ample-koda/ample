using System.Buffers.Binary;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Live;

/// <summary>How long the sound file of a pad is, from its header.</summary>
public static class PadSoundLength
{
    /// <summary>The seconds of a sound.</summary>
    /// <param name="projectRoot">The project.</param>
    /// <param name="sound">The sound.</param>
    /// <returns>The seconds, or null when the file is not there or is no WAV.</returns>
    public static double? SecondsOf(string projectRoot, PadSound sound)
    {
        ArgumentNullException.ThrowIfNull(sound);
        try
        {
            using FileStream file = File.OpenRead(EngineFiles.Resolve(projectRoot, $"{sound.Folder}/{sound.Sample}.wav"));
            Span<byte> head = stackalloc byte[12];
            if (file.ReadAtLeast(head, 12, throwOnEndOfStream: false) < 12 || !head[..4].SequenceEqual("RIFF"u8) || !head[8..].SequenceEqual("WAVE"u8)) return null;
            Span<byte> chunk = stackalloc byte[8], format = stackalloc byte[16];
            uint perSecond = 0;
            while (file.ReadAtLeast(chunk, 8, throwOnEndOfStream: false) == 8)
            {
                long size = BinaryPrimitives.ReadUInt32LittleEndian(chunk[4..]), body = file.Position;
                if (chunk[..4].SequenceEqual("data"u8)) return perSecond == 0 ? null : Math.Min(size, file.Length - body) / (double)perSecond;
                if (chunk[..4].SequenceEqual("fmt "u8) && size >= 16)
                {
                    file.ReadExactly(format);
                    perSecond = BinaryPrimitives.ReadUInt32LittleEndian(format[8..]);
                }

                file.Position = body + size + (size % 2);
            }

            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or AmpleException)
        {
            return null;
        }
    }
}
