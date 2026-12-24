using System.IO;
using Ample.Audio.IO;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Engine.Tracker;
using Ample.Language;

namespace Ample.Serendipity.Tracker;

/// <summary>What is exported: the music as it is now, and the block that says how it plays.</summary>
/// <param name="Name">The name of the block or the file.</param>
/// <param name="Root">The project folder.</param>
/// <param name="Load">Reads it again, off the UI thread: the module, and the block. It throws when it cannot be read.</param>
/// <param name="GoTo">Shows a place in the pattern editor; null when there is none.</param>
public sealed record TrackerExportSource(string Name, string Root, Func<CancellationToken, (TrackerLoaded Loaded, BlockNode Block)> Load, Action<Ample.Tracker.TrackerPlace>? GoTo)
{
    /// <summary>Gets what takes the text of the editor over, on the UI thread, before <see cref="Load"/> reads it; null when there is no editor.</summary>
    public Action? Refresh { get; init; }

    /// <summary>Gets the format that is chosen first: that of the module when it is a text, which has no original file.</summary>
    public string First { get; init; } = "original";
}

/// <summary>Writes the files of an export where the person wants them. The window only asks; this does the work, off the UI thread.</summary>
public static class TrackerExportJob
{
    /// <summary>Writes a module file or a text with its samples.</summary>
    /// <param name="source">What is exported.</param>
    /// <param name="target">One of <see cref="TrackerExporter.Targets"/>.</param>
    /// <param name="subsong">The order list, from 1.</param>
    /// <param name="accepted">The plan that the person saw.</param>
    /// <param name="path">The full path of the main file. The save dialog asked about replacing it; the samples of a text are never written over a file.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The files that were written.</returns>
    /// <exception cref="AmpleException">It cannot be written, the music changed after the losses were seen, or it would go over the original.</exception>
    public static IReadOnlyList<string> WriteModule(TrackerExportSource source, string target, int subsong, string accepted, string path, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        (TrackerLoaded loaded, _) = source.Load(token);
        string full = Path.GetFullPath(path), folder = Path.GetDirectoryName(full) ?? throw new AmpleException("AMP5243", "That is not a file path.");
        if (loaded.Files.Any(f => string.Equals(Path.GetFullPath(f.Full), full, StringComparison.OrdinalIgnoreCase)))
        {
            throw new AmpleException("AMP5810", $"{Path.GetFileName(full)} is a file that this music is made of. Choose another name: the original is never written over (AMP7121).");
        }

        TrackerExportPlan plan = TrackerExporter.Plan(loaded, Path.GetFileName(full), target, subsong, token);
        IReadOnlyList<(string Path, byte[] Bytes)> files = TrackerExporter.Write(loaded, plan, accepted, subsong, token);
        string[] places = [full, .. files.Skip(1).Select(f => Inside(folder, f.Path))];
        if (places.Skip(1).FirstOrDefault(File.Exists) is { } there) throw new AmpleException("AMP5810", $"{Path.GetFileName(there)} is there already. Choose another name or folder (AMP7121).");
        List<string> made = [];
        try
        {
            // the samples first: a text that is there has all it names
            for (int i = files.Count - 1; i >= 0; i--)
            {
                token.ThrowIfCancellationRequested();
                Directory.CreateDirectory(Path.GetDirectoryName(places[i])!);
                AtomicFile.WriteNew(places[i], files[i].Bytes, overwrite: i == 0);
                made.Add(places[i]);
            }
        }
        catch
        {
            // the main file is the last one, so what is taken back is only what was new
            foreach (string file in made) AtomicFile.TryDelete(file);
            throw;
        }

        return places;
    }

    /// <summary>Writes the sound: one file, or a file for every part in a folder.</summary>
    /// <param name="source">What is exported.</param>
    /// <param name="options">The parts, the length and the samples.</param>
    /// <param name="format">WAV, FLAC or MP3.</param>
    /// <param name="encoder">How FLAC and MP3 are made.</param>
    /// <param name="path">The full path of the file; for parts the folder.</param>
    /// <param name="progress">Gets 0 to 1.</param>
    /// <param name="token">Stops the work.</param>
    /// <returns>The files and what a listener should know.</returns>
    public static async Task<(IReadOnlyList<string> Files, IReadOnlyList<string> Notes)> WriteSoundAsync(
        TrackerExportSource source, TrackerAudioOptions options, ExportFormat format, ExportFormatOptions encoder, string path, Action<double>? progress, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(options);
        string full = Path.GetFullPath(path);
        bool parts = options.Stems != TrackerStems.None;
        string folder = parts ? full : Path.GetDirectoryName(full) ?? throw new AmpleException("AMP5243", "That is not a file path.");
        Directory.CreateDirectory(folder);
        List<(string Name, string Temp)> made = [];
        List<string> written = [];
        // what is made first goes to temporary files next to the end, so a stop or an error leaves nothing that looks finished
        Stream Open(string name)
        {
            FileStream stream = AtomicFile.CreateTemp(Path.Combine(folder, name), out string temp);   // security-ok: the name is made by TrackerNewFiles.SafeStem
            made.Add((name, temp));
            return stream;
        }

        try
        {
            double share = format == ExportFormat.Wav ? 1 : 0.6;
            TrackerAudioResult result = await Task.Run(() =>
            {
                (_, BlockNode block) = source.Load(token);
                return TrackerAudio.Write(TrackerHosts.Files(source.Root), block, TrackerAudio.ClockOf(block, 44_100), options, Open, p => progress?.Invoke(p * share), token);
            }, token).ConfigureAwait(false);
            string extension = ExportOptions.Extension(format);
            string Place(string name) => parts ? Path.Combine(folder, Path.ChangeExtension(name, extension)) : full;   // security-ok: see above
            if (parts && made.Select(m => Place(m.Name)).FirstOrDefault(File.Exists) is { } there)
            {
                throw new AmpleException("AMP5810", $"{Path.GetFileName(there)} is there already. Choose an empty folder (AMP7121).");
            }

            for (int i = 0; i < made.Count; i++)
            {
                token.ThrowIfCancellationRequested();
                string to = Place(made[i].Name);
                if (format == ExportFormat.Wav) File.Move(made[i].Temp, to, overwrite: !parts);
                else
                {
                    await using FileStream wav = File.OpenRead(made[i].Temp);
                    double from = share + ((1 - share) * i / made.Count), part = (1 - share) / made.Count;
                    await SongExport.RunAsync(to, format, encoder, wav, p => progress?.Invoke(from + (p * part)), token).ConfigureAwait(false);
                }

                written.Add(to);
            }

            progress?.Invoke(1);
            return (written, result.Warnings);
        }
        catch when (parts)
        {
            foreach (string file in written) AtomicFile.TryDelete(file);   // all of the parts or none
            throw;
        }
        finally
        {
            foreach ((_, string temp) in made) AtomicFile.TryDelete(temp);
        }
    }

    // a sample of a text: a path the exporter made, checked again where it is written
    private static string Inside(string folder, string relative)
    {
        string full = Path.GetFullPath(Path.Combine(folder, relative));   // security-ok: checked on the next line
        return full.StartsWith(Path.TrimEndingDirectorySeparator(folder) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            ? full
            : throw new AmpleException("AMP5203", "A sample would be written outside the chosen folder.");
    }
}
