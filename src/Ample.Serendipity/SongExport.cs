using System.Globalization;
using System.IO;
using Ample.Core.Abstractions;

namespace Ample.Serendipity;

/// <summary>
/// H5: the song audio to a file. Where the file goes (the exports folder of the project, a free name next to older exports) and how the bytes get there: in
/// pieces with progress and a cancel that really stops, written to a temporary file next to the target and moved into place only when complete, so a stopped
/// export leaves nothing behind. Every path goes through <see cref="ProjectPathRules.Resolve"/>.
/// </summary>
public static class SongExport
{
    /// <summary>The folder of the project the exports go in.</summary>
    public const string Folder = "exports";

    private const int Piece = 256 * 1024;

    /// <summary>Gives the project path of the file an export of a song goes to: <c>exports/name.wav</c>, or <c>exports/name 2.wav</c> when that name is taken.</summary>
    /// <param name="songName">The song file name (any extension; only the name is used).</param>
    /// <param name="taken">Whether a project path is used already.</param>
    /// <returns>The project path.</returns>
    public static string TargetFor(string songName, Func<string, bool> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        string stem = Path.GetFileNameWithoutExtension(songName ?? string.Empty);
        foreach (char bad in Path.GetInvalidFileNameChars()) stem = stem.Replace(bad, '_');
        stem = stem.Trim().TrimEnd('.');
        if (stem.Length == 0) stem = "song";
        for (int n = 1; n < 10_000; n++)
        {
            string candidate = Folder + "/" + stem + (n == 1 ? string.Empty : " " + n.ToString(CultureInfo.InvariantCulture)) + ".wav";
            if (!taken(candidate)) return candidate;
        }

        throw new AmpleException("AMP5243", "There is no free name for the export.");
    }

    /// <summary>Copies the audio to the project path, reporting progress; stops at once when cancelled (nothing is left behind).</summary>
    /// <param name="root">The project folder.</param>
    /// <param name="relative">The project path of the file.</param>
    /// <param name="audio">The audio (a WAV stream).</param>
    /// <param name="progress">Gets 0 to 1 after each piece; may be null.</param>
    /// <param name="cancellationToken">Cancels the copy.</param>
    /// <returns>The full path of the file.</returns>
    public static async Task<string> WriteAsync(string root, string relative, Stream audio, Action<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        string full = ProjectPathRules.Resolve(root, relative);
        string folder = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(folder);
        full = ProjectPathRules.Resolve(root, relative);   // again after the folder exists: a link made in between is seen
        if (File.Exists(full) || Directory.Exists(full)) throw new AmpleException("AMP5243", $"There is already something called {relative}.");
        // security-ok: the name is fixed text plus a guid, in the folder that was just resolved
        string temp = Path.Combine(folder, ".export-" + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            long total = audio.CanSeek ? audio.Length : 0;
            long done = 0;
            byte[] buffer = new byte[Piece];
            await using (FileStream file = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None, Piece, useAsync: true))
            {
                int read;
                while ((read = await audio.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    done += read;
                    progress?.Invoke(total > 0 ? (double)done / total : 0);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temp, full, overwrite: false);
            progress?.Invoke(1);
            return full;
        }
        finally
        {
            try { if (File.Exists(temp)) File.Delete(temp); }
            catch (IOException) { /* a temporary file that stays is only a stray file */ }
        }
    }

    /// <summary>
    /// Writes the audio of a build to the file the person chose, in a format: the WAV of the build is copied (progress 0 to 0.5), then ffmpeg (the encoder the repository
    /// already uses for 'ample build --out x.mp3') writes the file next to the target and it is moved into place when complete. A stop kills ffmpeg and leaves nothing behind.
    /// Without ffmpeg a WAV is copied as it is (the build's own bit depth); MP3 and FLAC need ffmpeg.
    /// </summary>
    /// <param name="target">The full path (from <see cref="ExportOptions.Target"/>).</param>
    /// <param name="format">The format.</param>
    /// <param name="options">The options.</param>
    /// <param name="audio">The WAV of the build.</param>
    /// <param name="progress">Gets 0 to 1; may be null.</param>
    /// <param name="cancellationToken">Stops the export.</param>
    /// <returns>A note about what was done, or an empty text.</returns>
    public static async Task<string> RunAsync(string target, ExportFormat format, ExportFormatOptions options, Stream audio, Action<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(audio);
        string folder = Path.GetDirectoryName(Path.GetFullPath(target)) ?? throw new AmpleException("AMP5243", "That is not a file path.");
        Directory.CreateDirectory(folder);
        string source = Path.Combine(Path.GetTempPath(), "ample-export-" + Guid.NewGuid().ToString("N") + ".wav");   // security-ok: fixed text plus a guid
        // security-ok: fixed text plus a guid in the chosen folder; Media Foundation reads the format from the extension
        string output = Path.Combine(folder, ".export-" + Guid.NewGuid().ToString("N") + ExportOptions.Extension(format));
        try
        {
            await CopyAsync(audio, source, p => progress?.Invoke(p * 0.5), cancellationToken).ConfigureAwait(false);
            string note = string.Empty;
            string ffmpeg = FindFfmpeg() ?? string.Empty;
            if (format == ExportFormat.Mp3 && options.Engine != Mp3Engine.Ffmpeg)
            {
                // LAME and Media Foundation are libraries of this process: the encode runs on a worker, reads the WAV and stops at the next read when cancelled
                EngineStatus status = ExportEngines.Here().First(x => x.Engine == options.Engine);
                if (!status.Available) throw new AmpleException("AMP5351", ExportEngines.NameOf(options.Engine) + " cannot be used: " + status.Why + ".");
                void Step(double p) => progress?.Invoke(0.5 + (p * 0.5));
                await Task.Run(() => ExportEngines.EncodeNative(options.Engine, source, output, options, Step, cancellationToken), cancellationToken).ConfigureAwait(false);
            }
            else if (ffmpeg.Length == 0)
            {
                if (format != ExportFormat.Wav) throw new AmpleException("AMP5351", "ffmpeg is needed to write " + ExportOptions.Extension(format) + " but was not found on the PATH.");
                File.Move(source, output);
                note = " (ffmpeg was not found: the WAV is written as the build made it)";
            }
            else
            {
                progress?.Invoke(0.6);
                await RunFfmpegAsync(ffmpeg, ExportOptions.FfmpegArguments(source, output, format, options), cancellationToken).ConfigureAwait(false);
            }

            cancellationToken.ThrowIfCancellationRequested();
            File.Move(output, target, overwrite: true);   // the save dialog asked about replacing
            progress?.Invoke(1);
            return note;
        }
        finally
        {
            foreach (string leftover in new[] { source, output })
            {
                try { if (File.Exists(leftover)) File.Delete(leftover); }
                catch (IOException) { /* a stray temporary file */ }
            }
        }
    }

    private static async Task CopyAsync(Stream audio, string path, Action<double> progress, CancellationToken cancellationToken)
    {
        long total = audio.CanSeek ? audio.Length : 0;
        long done = 0;
        byte[] buffer = new byte[Piece];
        await using FileStream file = new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, Piece, useAsync: true);
        int read;
        while ((read = await audio.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
            done += read;
            progress(total > 0 ? (double)done / total : 0);
        }
    }

    /// <summary>Finds ffmpeg on the PATH (the machine names the program, never a project).</summary>
    /// <returns>The full path, or null.</returns>
    public static string? FindFfmpeg()
    {
        string extension = OperatingSystem.IsWindows() ? "ffmpeg.exe" : "ffmpeg";
        foreach (string dir in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            try
            {
                string candidate = Path.Combine(dir.Trim().Trim('"'), extension);   // security-ok: the folders of the PATH of the machine
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { /* a bad entry of the PATH */ }
        }

        return null;
    }

    private static async Task RunFfmpegAsync(string ffmpeg, IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        System.Diagnostics.ProcessStartInfo start = new(ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (string argument in arguments) start.ArgumentList.Add(argument);
        using System.Diagnostics.Process process = System.Diagnostics.Process.Start(start) ?? throw new AmpleException("AMP5351", "ffmpeg could not be started.");
        using CancellationTokenRegistration stop = cancellationToken.Register(() =>
        {
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { /* it ended meanwhile */ }
        });
        Task<string> error = process.StandardError.ReadToEndAsync(CancellationToken.None);
        _ = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0)
        {
            string why = (await error.ConfigureAwait(false)).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "unknown error";
            throw new AmpleException("AMP5351", "ffmpeg could not write the file: " + why + ".");
        }
    }
}
