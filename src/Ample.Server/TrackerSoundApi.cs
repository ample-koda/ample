using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Plugins.Package;
using Microsoft.AspNetCore.Http;
using static Ample.Server.Routes;

namespace Ample.Server;

/// <summary>
/// The sound of a tracker as a download: the mix as one file, or a file for every channel or instrument in a zip. It is the same work as the export window of the Studio
/// (<see cref="TrackerAudio"/>); everything is made in a folder of its own outside the project, which is gone when the answer has been sent.
/// </summary>
internal static class TrackerSoundApi
{
    // the sound of a whole module keeps a processor busy: one at a time, the others wait
    private static readonly SemaphoreSlim One = new(1, 1);

    /// <summary>Makes the sound. (POST /api/tracker/export/sound)</summary>
    /// <param name="s">The project.</param>
    /// <param name="c">The request.</param>
    /// <returns>The file, or a zip with the parts.</returns>
    internal static async Task<IResult> Export(ProjectSession s, HttpContext c)
    {
        CancellationToken token = c.RequestAborted;
        JsonElement body = await Body(c).ConfigureAwait(false);
        string format = Opt(body, "format") ?? "wav";
        if (format is not ("wav" or "flac" or "mp3")) throw new AmpleException("AMP5458", "The format is wav, flac or mp3.");
        TrackerStems stems = (Opt(body, "stems") ?? "none") switch
        {
            "none" => TrackerStems.None,
            "channels" => TrackerStems.Channels,
            "instruments" => TrackerStems.Instruments,
            _ => throw new AmpleException("AMP5458", "The stems are none, channels or instruments."),
        };
        // a FLAC or an MP3 file is made of 16 bits here: a FLAC file cannot hold floats
        TrackerAudioOptions options = new(stems, Flag(body, "wholeBars"), format == "wav" && !Flag(body, "bits16"));
        (TrackerTarget target, _) = await TrackerApi.TargetAsync(s, Opt(body, "path"), Opt(body, "song"), Opt(body, "block"), token).ConfigureAwait(false);
        DirectoryInfo folder = Directory.CreateTempSubdirectory("ample-tracker-sound-");
        try
        {
            TrackerAudioResult made = await RenderAsync(s, target, options, folder.FullName, token).ConfigureAwait(false);
            List<string> files = [];
            foreach (string name in made.Names)
            {
                string wav = Path.Combine(folder.FullName, name);   // security-ok: the names are made by TrackerNewFiles.SafeStem
                files.Add(await EncodeAsync(wav, format, token).ConfigureAwait(false));
            }

            string answer = files.Count == 1 ? files[0] : await ZipAsync(files, Path.Combine(folder.FullName, "parts.zip"), token).ConfigureAwait(false);
            if (made.Warnings.Count > 0) c.Response.Headers["X-Ample-Warnings"] = Uri.EscapeDataString(JsonSerializer.Serialize(made.Warnings));
            string shown = files.Count == 1 ? Path.GetFileName(answer) : TrackerNewFiles.SafeStem(target.Block.Name) + ".zip";
            c.Response.RegisterForDispose(new Gone(folder));
            string type = files.Count > 1 ? "application/zip" : format switch { "wav" => "audio/wav", "flac" => "audio/flac", _ => "audio/mpeg" };
            return Results.File(new FileStream(answer, FileMode.Open, FileAccess.Read, FileShare.Read, 81_920, useAsync: true), type, shown);
        }
        catch
        {
            Gone.Remove(folder);
            throw;
        }
    }

    private static async Task<TrackerAudioResult> RenderAsync(ProjectSession s, TrackerTarget target, TrackerAudioOptions options, string folder, CancellationToken token)
    {
        await One.WaitAsync(token).ConfigureAwait(false);
        try
        {
            return await Task.Run(
                () => TrackerAudio.Write(
                    TrackerApi.FilesOf(s), target.Block, TrackerAudio.ClockOf(target.Block, 44_100), options,
                    name => new FileStream(Path.Combine(folder, name), FileMode.CreateNew, FileAccess.Write), null, token),   // security-ok: see above
                token).ConfigureAwait(false);
        }
        finally
        {
            One.Release();
        }
    }

    private static async Task<string> EncodeAsync(string wav, string format, CancellationToken token)
    {
        if (format == "wav") return wav;
        string to = Path.ChangeExtension(wav, "." + format);
        if (format == "flac")
        {
            await TxFlac.EncodeAsync(wav, to, token).ConfigureAwait(false);
        }
        else
        {
            byte[] mp3;
            await using (FileStream from = File.OpenRead(wav)) (mp3, _) = await EncodeMp3Async(from, token).ConfigureAwait(false);
            await File.WriteAllBytesAsync(to, mp3, token).ConfigureAwait(false);
        }

        File.Delete(wav);
        return to;
    }

    // sound does not get smaller in a zip, so it is stored as it is
    private static async Task<string> ZipAsync(IReadOnlyList<string> files, string path, CancellationToken token)
    {
        await using FileStream to = new(path, FileMode.CreateNew, FileAccess.ReadWrite);
        using System.IO.Compression.ZipArchive zip = new(to, System.IO.Compression.ZipArchiveMode.Create);
        foreach (string file in files)
        {
            await using Stream entry = zip.CreateEntry(Path.GetFileName(file), System.IO.Compression.CompressionLevel.NoCompression).Open();
            await using (FileStream from = File.OpenRead(file)) await from.CopyToAsync(entry, token).ConfigureAwait(false);
            File.Delete(file);
        }

        return path;
    }

    private static bool Flag(JsonElement body, string name) => body.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.True;

    /// <summary>Takes the folder away when the answer has been sent, or when it was not made.</summary>
    /// <param name="folder">The folder.</param>
    private sealed class Gone(DirectoryInfo folder) : IDisposable
    {
        /// <inheritdoc/>
        public void Dispose() => Remove(folder);

        /// <summary>Removes a folder; one that is held by another program is left to the system's own clean-up.</summary>
        /// <param name="folder">The folder.</param>
        internal static void Remove(DirectoryInfo folder)
        {
            try
            {
                folder.Delete(recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // a virus scanner can hold a file for a moment; it lies in the temporary folder
            }
        }
    }
}
