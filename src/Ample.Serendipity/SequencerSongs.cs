using System.IO;
using Ample.Audio.IO;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The song block that plays a sequence file: the song, its text, the sequencer block, and the tempo and meter that turn seconds of its take into bars.</summary>
/// <param name="SongPath">The full path of the song.</param>
/// <param name="SongText">The text of the song.</param>
/// <param name="Block">The sequencer block.</param>
/// <param name="Tempo">The tempo of the song (beats a minute).</param>
/// <param name="BeatsPerBar">Quarter beats per bar.</param>
public sealed record SequencerUser(string SongPath, string SongText, string Block, double Tempo, double BeatsPerBar)
{
    /// <summary>Gets the composition line from the bar where the block starts, when the tempo or the meter changes after it; null for one tempo.</summary>
    public ProjectInfo? Map { get; init; }

    /// <summary>Gets the seconds of one bar.</summary>
    public double SecondsPerBar => BeatsPerBar * 60 / Math.Max(1, Tempo);

    /// <summary>Where a bar of the block lies in its take.</summary>
    /// <param name="bar">From 1, with a fraction.</param>
    /// <returns>The seconds.</returns>
    public double SecondsAt(double bar) => Map is { } map ? SongPlaces.SecondsAt(map, bar) : (bar - 1) * SecondsPerBar;

    /// <summary>The bar of the block at a place in its take.</summary>
    /// <param name="seconds">The seconds.</param>
    /// <returns>From 1, with a fraction.</returns>
    public double BarAt(double seconds) => Map is { } map ? SongPlaces.BarsAt(map, seconds) : 1 + (seconds / SecondsPerBar);
}

/// <summary>
/// Finds the sequencer block that reads a sequence file (plan/native-studio-gaps.md I1): the loop player of the sequencer workspace plays the take of that block. The
/// path of the block is resolved in the project with <see cref="ProjectPath.Resolve(IFileSystem, string, string, IReadOnlyCollection{string}?)"/>, never joined as text.
/// </summary>
public static class SequencerSongs
{
    /// <summary>The most songs that are read to look for the block.</summary>
    public const int MaxSongs = 200;

    /// <summary>The first sequencer block of the songs whose <c>file</c> is the sequence; null when no song plays it.</summary>
    /// <param name="songs">The songs (full path and text), the open ones first.</param>
    /// <param name="parse">Reads a song.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="sequencePath">The full path of the sequence file.</param>
    /// <param name="fs">The file system (for the link check of the path).</param>
    /// <returns>The block, or null.</returns>
    public static SequencerUser? Find(IEnumerable<(string Path, string Text)> songs, Func<string, AmpleDocument> parse, string projectRoot, string sequencePath, IFileSystem fs)
    {
        ArgumentNullException.ThrowIfNull(songs);
        ArgumentNullException.ThrowIfNull(parse);
        string wanted = Path.GetFullPath(sequencePath);
        foreach ((string path, string text) in songs.Take(MaxSongs))
        {
            AmpleDocument doc = parse(text);
            foreach (BlockNode block in doc.Blocks.Where(b => b.Type == "sequencer"))
            {
                string? file = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"');
                if (string.IsNullOrWhiteSpace(file) || ProjectPath.IsPrivate(file)) continue;
                string full;
                try
                {
                    full = ProjectPath.Resolve(fs, projectRoot, file);
                }
                catch (Exception ex) when (ex is AmpleException or ArgumentException or IOException or NotSupportedException)
                {
                    continue;   // a path that leaves the project is never the sequence
                }

                if (!string.Equals(full, wanted, StringComparison.OrdinalIgnoreCase)) continue;
                ProjectInfo? here = SongTime.Here(doc, block.Name);
                double tempo = here?.Tempo is { } t && t > 0 ? t : 120;
                return new SequencerUser(path, text, block.Name, tempo, here?.BeatsPerBar ?? 4) { Map = SongPlaces.Changes(here) ? here : null };
            }
        }

        return null;
    }

    /// <summary>The songs of a project on disk (outside the private folder), read off the UI thread, at most <see cref="MaxSongs"/>.</summary>
    /// <param name="projectRoot">The project folder.</param>
    /// <returns>The songs.</returns>
    public static IEnumerable<(string Path, string Text)> OnDisk(string projectRoot)
    {
        IEnumerable<string> files;
        try
        {
            files = Directory.EnumerateFiles(projectRoot, "*.amplet", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 6, IgnoreInaccessible = true });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            yield break;
        }

        int count = 0;
        foreach (string file in files)
        {
            if (ProjectPath.IsPrivate(Path.GetRelativePath(projectRoot, file).Replace('\\', '/'))) continue;
            if (++count > MaxSongs) yield break;
            string text;
            try
            {
                if (new FileInfo(file).Length > 4 * 1024 * 1024) continue;
                text = File.ReadAllText(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                continue;
            }

            yield return (file, text);
        }
    }
}
