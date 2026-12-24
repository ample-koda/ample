using System.Text;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;

namespace Ample.Plugins;

/// <summary>
/// Makes FLAC files of the samples an import writes next to a tracker text. A sample stays a WAV file when a FLAC cannot give the same samples back (32-bit float, 8-bit), so the
/// sound never changes.
/// </summary>
public static class TrackerFlac
{
    /// <summary>The same import with its samples as FLAC.</summary>
    /// <param name="made">The import; its files are not written yet.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The import.</returns>
    /// <exception cref="AmpleException">AMP5461: ffmpeg is not on this computer or failed.</exception>
    public static async Task<TrackerImportResult> ShrinkAsync(TrackerImportResult made, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(made);
        if (!made.Files.Any(f => IsWav(f.Path))) return made;
        await Package.TxFlac.EnsureAvailableAsync(token).ConfigureAwait(false);
        Dictionary<string, string> renamed = new(StringComparer.Ordinal);
        List<(string Path, byte[] Bytes)> files = [];
        DirectoryInfo scratch = Directory.CreateTempSubdirectory("ample-tracker-flac-");
        try
        {
            foreach ((string path, byte[] bytes) in made.Files)
            {
                if (!IsWav(path) || await EncodeAsync(scratch.FullName, bytes, token).ConfigureAwait(false) is not { } flac)
                {
                    files.Add((path, bytes));
                    continue;
                }

                string next = path[..^4] + ".flac";
                files.Add((next, flac));
                renamed[Name(path)] = Name(next);
            }
        }
        finally
        {
            scratch.Delete(recursive: true);
        }

        // the samples of one import are in one folder, so the name of the file says which one it is
        string Changed(string path) => renamed.TryGetValue(Name(path), out string? next) ? path[..^Name(path).Length] + next : path;
        for (int i = 0; i < files.Count; i++)
        {
            if (files[i].Path.EndsWith(".ampletracker", StringComparison.Ordinal))
            {
                files[i] = (files[i].Path, Encoding.UTF8.GetBytes(TrackerSongPaths.Change(Encoding.UTF8.GetString(files[i].Bytes), Changed)));
            }
        }

        return made with { Files = files, Song = made.Song is { } song ? TrackerSongPaths.Change(song, Changed) : null };
    }

    private static async Task<byte[]?> EncodeAsync(string folder, byte[] wav, CancellationToken token)
    {
        string source = Path.Combine(folder, "in.wav"), flac = Path.Combine(folder, "out.flac"), back = Path.Combine(folder, "back.wav");
        await File.WriteAllBytesAsync(source, wav, token).ConfigureAwait(false);
        if (!Package.TxFlac.Supports(source)) return null;
        await Package.TxFlac.EncodeAsync(source, flac, token).ConfigureAwait(false);
        await Package.TxFlac.DecodeAsync(flac, back, Package.TxFlac.BitsOf(source), token).ConfigureAwait(false);
        return Package.TxFlac.DataSha(source) == Package.TxFlac.DataSha(back) ? await File.ReadAllBytesAsync(flac, token).ConfigureAwait(false) : null;
    }

    private static bool IsWav(string path) => path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase);

    private static string Name(string path) => path[(path.LastIndexOf('/') + 1)..];
}
