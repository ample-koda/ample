using System.ComponentModel;
using System.Diagnostics;
using Ample.Audio.IO;
using Ample.Core.Abstractions;

namespace Ample.Audio.Engine;

/// <summary>
/// Reads an audio file of the project as WAV bytes. A WAV file is read as it is. Another format (mp3, flac, ogg, aiff, ...) is decoded once through ffmpeg
/// (it must be on the PATH) into 16-bit WAV; the file itself, not the decoded copy, is what the plan hashes, so the decoder is a tool of the machine,
/// like the other tools whose output a take records.
/// </summary>
public static class AudioFile
{
    /// <summary>Gets whether the bytes start like a RIFF/WAVE file.</summary>
    internal static bool IsWav(ReadOnlySpan<byte> bytes) => bytes.Length >= 12 && bytes[0] == 'R' && bytes[1] == 'I' && bytes[2] == 'F' && bytes[3] == 'F' && bytes[8] == 'W' && bytes[9] == 'A' && bytes[10] == 'V' && bytes[11] == 'E';

    /// <summary>
    /// Reads only the frames of the stretch that is used (start and end in seconds) of a 16-bit PCM WAV file that already has the wanted sample rate, as a small WAV of that stretch,
    /// and says where the stretch begins in the file. Anything else (another format, another rate that would need resampling with its context, no stretch asked for, the whole file) is read as
    /// <see cref="ReadWav"/> does, with a window start of 0 (issue 293). The stretch is cut with the same rounding as <see cref="AudioCut.Range"/>.
    /// </summary>
    internal static (byte[] Wav, int WindowStart, bool Windowed) ReadWavWindow(string path, int sampleRate, string? start, string? end, CancellationToken token = default)
    {
        double? startSeconds = AudioCut.Seconds(start), endSeconds = AudioCut.Seconds(end);
        bool asked = startSeconds is > 0 || endSeconds is > 0;
        if (!asked || !TryReadHeader(path, out WavHeader header) || header.Rate != sampleRate)
        {
            return (ReadWav(path, token), 0, false);
        }

        long total = header.DataBytes / header.BlockAlign;
        long from = Math.Min(total, (long)Math.Round((startSeconds ?? 0) * sampleRate));
        long to = endSeconds is double stop && stop > 0 ? Math.Min(total, (long)Math.Round(stop * sampleRate)) : total;
        to = Math.Max(from, to);
        if ((from == 0 && to == total) || to == from)
        {
            return (ReadWav(path, token), 0, false);
        }

        byte[] data = new byte[(to - from) * header.BlockAlign];
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            stream.Seek(header.DataStart + (from * header.BlockAlign), SeekOrigin.Begin);
            stream.ReadExactly(data);
        }

        short[] samples = new short[data.Length / 2];
        Buffer.BlockCopy(data, 0, samples, 0, data.Length);
        if (header.Channels == 1)
        {
            return (Wav.Encode(samples, sampleRate, token), (int)from, true);
        }

        short[] left = new short[samples.Length / 2], right = new short[samples.Length / 2];
        for (int i = 0; i < left.Length; i++)
        {
            left[i] = samples[2 * i];
            right[i] = samples[(2 * i) + 1];
        }

        return (StereoWav.Encode(new StereoBuffer(left, right), sampleRate), (int)from, true);
    }

    private readonly record struct WavHeader(int Channels, int Rate, int BlockAlign, long DataStart, long DataBytes);

    /// <summary>The format and the place of the data of a 16-bit PCM WAV file with one or two channels, without reading the data; false for anything else.</summary>
    private static bool TryReadHeader(string path, out WavHeader header)
    {
        header = default;
        try
        {
            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Span<byte> riff = stackalloc byte[12];
            if (stream.Read(riff) < 12 || !IsWav(riff))
            {
                return false;
            }

            int channels = 0, rate = 0, bits = 0, tag = 0;
            Span<byte> chunk = stackalloc byte[8];
            while (stream.Position + 8 <= stream.Length && stream.Read(chunk) == 8)
            {
                string id = System.Text.Encoding.ASCII.GetString(chunk[..4]);
                long size = BitConverter.ToUInt32(chunk[4..]);
                long body = stream.Position;
                if (id == "fmt " && size >= 16)
                {
                    byte[] format = new byte[16];
                    stream.ReadExactly(format);
                    tag = BitConverter.ToUInt16(format, 0);
                    channels = BitConverter.ToUInt16(format, 2);
                    rate = BitConverter.ToInt32(format, 4);
                    bits = BitConverter.ToUInt16(format, 14);
                }
                else if (id == "data")
                {
                    long available = stream.Length - body;
                    long bytes = Math.Min(size, available);
                    int blockAlign = channels * 2;
                    if (tag != 1 || bits != 16 || channels is < 1 or > 2 || rate <= 0 || bytes < blockAlign)
                    {
                        return false;
                    }

                    header = new WavHeader(channels, rate, blockAlign, body, bytes - (bytes % blockAlign));
                    return true;
                }

                stream.Seek(body + size + (size & 1), SeekOrigin.Begin);
            }
        }
        catch (IOException)
        {
            return false;
        }

        return false;
    }

    /// <summary>Reads the file as WAV bytes (decoding it with ffmpeg when it is not a WAV file).</summary>
    /// <param name="path">The full path.</param>
    /// <param name="token">Ends the decoder.</param>
    /// <returns>The WAV bytes.</returns>
    /// <exception cref="AmpleException">AMP5350 when the file cannot be decoded, or unpacks to more than <see cref="PackedAudio.MostBytes"/>.</exception>
    internal static byte[] ReadWav(string path, CancellationToken token = default)
    {
        long packed;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Span<byte> head = stackalloc byte[12];
            if (IsWav(head[..stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false)])) return File.ReadAllBytes(path);
            packed = stream.Length;
        }

        string name = Path.GetFileName(path);
        return Decoded(path, name, PackedAudio.MostBytes(packed), token, () => new AmpleException("AMP5350", PackedAudio.TooMuch(name, packed)));
    }

    /// <summary>
    /// The sound of a file of a person or a project as WAV bytes, with limits: no more of the file is read than <paramref name="most"/> and no larger WAV is made of it. What is
    /// decoded is what was read, also when another file is put at the path meanwhile.
    /// </summary>
    /// <param name="path">The full path.</param>
    /// <param name="most">The most bytes of the file, and of the WAV.</param>
    /// <param name="token">Ends the decoder.</param>
    /// <returns>The WAV bytes.</returns>
    /// <exception cref="AmpleException">AMP5350: it is too large, or cannot be decoded.</exception>
    internal static byte[] ReadWavWithin(string path, long most, CancellationToken token)
    {
        string name = Path.GetFileName(path);
        byte[] bytes;
        using (FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1, FileOptions.SequentialScan))
        {
            long length = stream.Length;
            if (length > most) throw TooLarge(name, most);
            bytes = new byte[length];
            int got = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
            if (got < bytes.Length || stream.ReadByte() >= 0) throw new AmpleException("AMP5350", $"The audio file '{name}' changes while it is read. Try again when it is saved.");
        }

        return IsWav(bytes) ? bytes : DecodeWav(bytes, name, most, token);
    }

    /// <summary>Bytes of a sound file that is not a WAV, decoded with ffmpeg to at most <paramref name="most"/> bytes of WAV.</summary>
    /// <param name="bytes">The bytes of the file.</param>
    /// <param name="name">Its name, for a message.</param>
    /// <param name="most">The most bytes of the WAV.</param>
    /// <param name="token">Ends the decoder.</param>
    /// <returns>The WAV bytes.</returns>
    /// <exception cref="AmpleException">AMP5350: it is too large, or cannot be decoded.</exception>
    internal static byte[] DecodeWav(byte[] bytes, string name, long most, CancellationToken token)
    {
        string copy = Path.Combine(Path.GetTempPath(), "ample-decode-" + Guid.NewGuid().ToString("N") + ".in");
        try
        {
            using (FileStream stream = new(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None)) stream.Write(bytes);
            return Decoded(copy, name, most, token);
        }
        finally
        {
            try { File.Delete(copy); } catch (IOException) { /* a temp file; the system cleans it */ }
        }
    }

    private static AmpleException TooLarge(string name, long most) =>
        new("AMP5350", FormattableString.Invariant($"The audio file '{name}' is larger than the {most} bytes that are read or decoded."));

    // ffmpeg stops writing soon after the limit, so a small file that holds hours of silence fills neither the disk nor the memory
    private static byte[] Decoded(string path, string name, long most, CancellationToken token, Func<AmpleException>? tooLarge = null)
    {
        token.ThrowIfCancellationRequested();
        string temp = Path.Combine(Path.GetTempPath(), "ample-decode-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            string ffmpeg = ProgramSearch.Ffmpeg()
                ?? throw new AmpleException("AMP5350", $"The audio file '{name}' is not a WAV file and ffmpeg was not found to decode it.");
            ProcessStartInfo start = new(ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            string limit = most.ToString(System.Globalization.CultureInfo.InvariantCulture);
            string[] arguments =
            [
                "-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-i", path, "-vn", "-c:a", "pcm_s16le", "-fs", limit, "-f", "wav", temp,
            ];
            foreach (string argument in arguments)
            {
                start.ArgumentList.Add(argument);
            }

            using Process process = Process.Start(start) ?? throw new AmpleException("AMP5350", $"The audio file '{name}' is not a WAV file and ffmpeg could not be started to decode it.");
            if (!Ended(process, DecodeLimit, token, out string error)) throw new AmpleException("AMP5350", $"Decoding '{name}' took too long.");
            if (process.ExitCode != 0 || !File.Exists(temp) || new FileInfo(temp).Length < 44)
            {
                string why = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "unknown format";
                throw new AmpleException("AMP5350", $"The audio file '{name}' cannot be decoded: {why}.");
            }

            if (new FileInfo(temp).Length >= most) throw tooLarge?.Invoke() ?? TooLarge(name, most);
            return File.ReadAllBytes(temp);
        }
        catch (Win32Exception)
        {
            throw new AmpleException("AMP5350", $"The audio file '{name}' is not a WAV file, "
                + "and ffmpeg is needed to read other formats but was not found on the PATH. Convert the file to WAV or install ffmpeg.");
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { /* a temp file; the system cleans it */ }
        }
    }

    private static readonly TimeSpan DecodeLimit = TimeSpan.FromMinutes(2), EncodeLimit = TimeSpan.FromMinutes(10);

    // how long a program that was ended gets to let go of its files
    private static readonly TimeSpan LettingGo = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Waits for a program that was started with both outputs redirected. The outputs are read beside the wait: a program that writes much never blocks on a full pipe, and one
    /// that hangs with its output open still meets the limit. At the limit or a cancel the program ends with all it started, and this returns only when they let go of their files
    /// (or after ten seconds).
    /// </summary>
    /// <param name="process">The program.</param>
    /// <param name="limit">The most time it gets.</param>
    /// <param name="token">Ends it.</param>
    /// <param name="error">What it wrote to its error output.</param>
    /// <returns>False when the limit passed.</returns>
    /// <exception cref="OperationCanceledException">The token ended it.</exception>
    private static bool Ended(Process process, TimeSpan limit, CancellationToken token, out string error)
    {
        Task<string> said = process.StandardError.ReadToEndAsync(CancellationToken.None);
        Task all = Task.WhenAll(said, process.StandardOutput.ReadToEndAsync(CancellationToken.None));
        bool ended;
        using (token.Register(() => Kill(process)))
        {
            ended = process.WaitForExit(limit);
            if (!ended) Kill(process);
        }

        // an output closes when the last program that has it is gone, also one that ffmpeg started
        if (!ended || token.IsCancellationRequested) process.WaitForExit(LettingGo);
        bool closed = all.Wait(LettingGo, CancellationToken.None);
        token.ThrowIfCancellationRequested();
        error = closed ? said.Result : string.Empty;
        return ended;
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            // it ended meanwhile
        }
    }

    /// <summary>The ffmpeg arguments that encode a WAV into the format named by the extension of <paramref name="target"/> (mp3 or flac), or null when it is not one of those.</summary>
    public static string[]? EncodeArguments(string wavPath, string target) => Path.GetExtension(target).ToLowerInvariant() switch
    {
        ".mp3" => ["-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-i", wavPath, "-vn", "-c:a", "libmp3lame", "-q:a", "2", target],
        ".flac" => ["-v", "error", "-nostdin", "-y", "-protocol_whitelist", "file", "-i", wavPath, "-vn", "-c:a", "flac", target],
        _ => null,
    };

    /// <summary>Writes WAV bytes to <paramref name="target"/>: as they are, or encoded through ffmpeg to mp3 or flac when the extension says so (ffmpeg must be on the PATH).</summary>
    /// <param name="wav">The WAV bytes.</param>
    /// <param name="target">The file; its folder is made.</param>
    /// <param name="token">Ends the encoder; the old file stays.</param>
    /// <exception cref="AmpleException">AMP5351 when ffmpeg is missing or fails.</exception>
    public static void WriteAs(byte[] wav, string target, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string full = Path.GetFullPath(target);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        if (!IsEncoded(full))
        {
            AtomicFile.WriteNew(full, wav, overwrite: true);
            return;
        }

        string temp = Path.Combine(Path.GetTempPath(), "ample-encode-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            File.WriteAllBytes(temp, wav);
            EncodeTo(temp, full, token);
        }
        finally
        {
            try { File.Delete(temp); } catch (IOException) { /* a temp file; the system cleans it */ }
        }
    }

    /// <summary>The rates that an mp3 can have.</summary>
    private static readonly int[] Mp3Rates = [8000, 11025, 12000, 16000, 22050, 24000, 32000, 44100, 48000];

    /// <summary>Whether a file of this name is encoded: mp3 or flac.</summary>
    /// <param name="target">The file.</param>
    /// <returns>True when it is.</returns>
    public static bool IsEncoded(string target) => EncodeArguments(string.Empty, target) is not null;

    /// <summary>Says before a long render that its sound cannot be written: the format has no such rate, or there is no ffmpeg.</summary>
    /// <param name="target">The file.</param>
    /// <param name="rate">Frames per second.</param>
    /// <exception cref="AmpleException">AMP5351: it cannot.</exception>
    public static void CheckEncoder(string target, int rate)
    {
        if (!IsEncoded(target)) return;
        if (Path.GetExtension(target).Equals(".mp3", StringComparison.OrdinalIgnoreCase) && !Mp3Rates.Contains(rate))
        {
            string all = string.Join(", ", Mp3Rates.Select(r => r.ToString(System.Globalization.CultureInfo.InvariantCulture)));
            throw new AmpleException("AMP5351", FormattableString.Invariant($"An mp3 cannot have {rate} frames per second: it has {all}. Write a .flac or a .wav, or choose another rate."));
        }

        if (ProgramSearch.Ffmpeg() is null) throw NoEncoder();
    }

    private static AmpleException NoEncoder() => new("AMP5351", "ffmpeg is needed to write mp3 or flac but was not found on the PATH. Write a .wav, or install ffmpeg.");

    /// <summary>Encodes a WAV file to mp3 or flac. The target is replaced only by a file that is complete; whatever goes wrong, the old one stays and nothing else is left.</summary>
    /// <param name="wav">The WAV file.</param>
    /// <param name="target">The file, with the extension of its format; its folder must exist.</param>
    /// <param name="token">Ends the encoder.</param>
    /// <exception cref="AmpleException">AMP5351 when ffmpeg is missing or fails.</exception>
    public static void EncodeTo(string wav, string target, CancellationToken token) => EncodeTo(wav, target, EncodeLimit, token);

    /// <summary>As the other, with a limit of its own (a test does not wait ten minutes).</summary>
    /// <param name="wav">The WAV file.</param>
    /// <param name="target">The file.</param>
    /// <param name="limit">The most time the encoder gets.</param>
    /// <param name="token">Ends the encoder.</param>
    internal static void EncodeTo(string wav, string target, TimeSpan limit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        string full = Path.GetFullPath(target), made = AtomicFile.ReserveTemp(full), format = Path.GetExtension(full)[1..].ToLowerInvariant();
        try
        {
            // the name of the temporary file does not say the format, so the arguments do
            string[] arguments = EncodeArguments(wav, full) ?? throw new AmpleException("AMP5351", Path.GetFileName(full) + " is no mp3 or flac.");
            arguments = [.. arguments[..^1], "-f", format, made];
            string ffmpeg = ProgramSearch.Ffmpeg() ?? throw NoEncoder();
            ProcessStartInfo start = new(ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (string argument in arguments) start.ArgumentList.Add(argument);
            using Process process = Process.Start(start) ?? throw new AmpleException("AMP5351", "ffmpeg could not be started to write " + Path.GetFileName(full) + ".");
            if (!Ended(process, limit, token, out string error)) throw new AmpleException("AMP5351", "Writing " + Path.GetFileName(full) + " took too long.");
            if (process.ExitCode != 0 || !File.Exists(made) || new FileInfo(made).Length == 0)
            {
                string why = error.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "unknown error";
                throw new AmpleException("AMP5351", "ffmpeg could not write " + Path.GetFileName(full) + ": " + why + ".");
            }

            File.Move(made, full, overwrite: true);
        }
        catch (Win32Exception)
        {
            throw NoEncoder();
        }
        finally
        {
            AtomicFile.TryDelete(made);   // after the move there is none
        }
    }
}
