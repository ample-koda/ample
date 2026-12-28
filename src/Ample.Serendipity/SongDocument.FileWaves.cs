using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The waveforms of the sound files of the song for the clips of the Playlist, read off the thread of the window.</summary>
public partial class SongDocument
{
    private const int FileWavesKept = 64;

    private readonly ConcurrentDictionary<(string Path, DateTime Written), FilePeaks> filePeaks = new();
    private int fileWaveRead;

    // what each shown waveform was made from (WaveStamp): a decision that changes the song asks this, never the waveform alone
    private IReadOnlyDictionary<string, string> fileWaveStamps = new Dictionary<string, string>(StringComparer.Ordinal);

    // the waveform of a file, and whether it is a WAV of 24 bits or more at the rate of the song: ample 3 counted the offset of such a file the other way (FileStart)
    private sealed record FilePeaks(WavePeaks Peaks, bool Deep, string Full, DateTime Written);

    // the newest text wins: a read that ends later than the next one began is left out
    private async Task ShowFileWavesAsync(AmpleDocument doc)
    {
        int mine = ++fileWaveRead;
        int version = AmpleVersions.Of(doc);
        List<(BlockNode Block, string File)> wanted = [.. doc.Blocks.Where(b => b.Type == "import-audio")
            .Select(b => (b, PlaylistEditors.FileOf(b))).Where(b => !string.IsNullOrEmpty(b.Item2)).Select(b => (b.b, b.Item2!))];
        if (wanted.Count == 0)
        {
            fileWaveStamps = new Dictionary<string, string>(StringComparer.Ordinal);
            playlist.SetFileWaves(new Dictionary<string, FileWave>());
            return;
        }

        string root = session.ProjectRoot;
        (Dictionary<string, FileWave> waves, Dictionary<string, string> stamps) = await Task.Run(() =>
        {
            Dictionary<string, FileWave> made = new(StringComparer.Ordinal);
            Dictionary<string, string> madeFrom = new(StringComparer.Ordinal);
            foreach ((BlockNode block, string file) in wanted)
            {
                if (mine != fileWaveRead) break;
                if (PeaksOfFile(root, file) is not { } read) continue;
                bool old = CountsOld(block, doc, version, read.Deep);
                double tempo = SongPlaces.TempoOf(doc.Project, block);
                if (FileWaveOf(block, read.Peaks, tempo, old) is not { } wave) continue;
                made[block.Name] = wave;
                madeFrom[block.Name] = WaveStamp(block, read.Full, read.Written, old, tempo);
            }

            return (made, madeFrom);
        }).ConfigureAwait(true);
        if (mine != fileWaveRead) return;
        fileWaveStamps = stamps;
        playlist.SetFileWaves(waves);
    }

    private FilePeaks? PeaksOfFile(string root, string file)
    {
        try
        {
            if (PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), root, file).Full is not { } full) return null;
            (string, DateTime) key = (full, File.GetLastWriteTimeUtc(full));
            DateTime written = key.Item2;
            if (filePeaks.TryGetValue(key, out FilePeaks? known)) return known;
            using NAudio.Wave.WaveStream sound = Playback.SoundFiles.Open(full);
            WavePeaks read = Playback.SoundFiles.Peaks(sound, (int)Math.Clamp(sound.TotalTime.TotalSeconds * 200, 512, 65_536), CancellationToken.None);
            if (filePeaks.Count >= FileWavesKept) filePeaks.Clear();
            return filePeaks[key] = new FilePeaks(read, sound is NAudio.Wave.WaveFileReader { WaveFormat: { SampleRate: 44_100, BitsPerSample: >= 24 } }, full, written);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or AmpleException or System.Runtime.InteropServices.COMException
            or FormatException or NotSupportedException or ArgumentException)
        {
            return null;   // the clip has no waveform until the song is built
        }
    }

    /// <summary>The waveform of a block that plays a sound file, or null when it is not the plain file: a loop with an intro or an outro, or an empty stretch.</summary>
    /// <param name="block">The block.</param>
    /// <param name="peaks">The waveform of the whole file.</param>
    /// <param name="tempo">The tempo where the block starts.</param>
    /// <param name="old">Whether the build counts the offset the other way (<see cref="FileStart"/>).</param>
    /// <returns>The waveform.</returns>
    internal static FileWave? FileWaveOf(BlockNode block, WavePeaks peaks, double tempo, bool old = false)
    {
        string Text(string name) => block.Parameters.LastOrDefault(p => p.Name == name)?.Value.Trim().Trim('"').Trim() ?? string.Empty;
        double? Number(string name)
        {
            string text = Text(name);
            string digits = new([.. text.TakeWhile(c => char.IsDigit(c) || c is '.' or '-' or '+')]);
            return double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out double value) ? value : null;
        }

        bool loops = Text("loop") == "on";
        if (peaks.Columns < 2 || peaks.Seconds <= 0 || (loops && (Number("loop_start") is > 0 || Number("loop_end") is > 0))) return null;
        double each = peaks.Seconds / peaks.Columns, start = Math.Max(0, Number("start") ?? 0), end = Number("end") is > 0 and { } e ? Math.Min(e, peaks.Seconds) : peaks.Seconds;
        int from = (int)Math.Clamp(Math.Round(start / each), 0, peaks.Columns), to = (int)Math.Clamp(Math.Round(end / each), 0, peaks.Columns);
        if (to - from < 2) return null;
        WavePeaks part = from == 0 && to == peaks.Columns ? peaks : new WavePeaks(peaks.Min[from..to], peaks.Max[from..to], (to - from) * each);
        double shift = Number("offset") ?? 0;
        if (Text("offset").EndsWith("beat", StringComparison.OrdinalIgnoreCase) || Text("offset").EndsWith("beats", StringComparison.OrdinalIgnoreCase)) shift *= 60 / tempo;
        if (old && !loops) shift = -shift;
        return new FileWave(new WavePyramid(part), shift, loops, ClipPlaces.Restarts(block));
    }

    /// <summary>
    /// Whether the build counts the offset of the file of this block the other way (FileStart): a deep WAV on the float path of the block, whose own
    /// <c>takes</c> word decides it as much as the song's (TakePrecision.MakesFloat), read the ample 3 way (no exact file-start).
    /// </summary>
    /// <param name="block">The block.</param>
    /// <param name="doc">The song.</param>
    /// <param name="version">The AMPLE version of the song.</param>
    /// <param name="deep">Whether the file is a WAV of 24 bits or more at the rate of the song.</param>
    /// <returns>True when the offset counts the other way.</returns>
    internal static bool CountsOld(BlockNode block, AmpleDocument doc, int version, bool deep) =>
        deep && TakePrecision.MakesFloat(block, TakePrecision.ModeOf(doc.Project?.FloatTakes == true, doc.Project?.FloatAll == true)) && !FileStart.IsExact(block, version);

    /// <summary>What a waveform of a block was made from: the file, the time it was written, every parameter of the block, the direction of the offset and the tempo.</summary>
    /// <param name="block">The block.</param>
    /// <param name="full">The full path of the file.</param>
    /// <param name="written">When the file was last written.</param>
    /// <param name="old">Whether the offset counts the other way.</param>
    /// <param name="tempo">The tempo where the block starts.</param>
    /// <returns>The stamp.</returns>
    internal static string WaveStamp(BlockNode block, string full, DateTime written, bool old, double tempo) =>
        string.Join('\u001f', [full, written.Ticks.ToString(CultureInfo.InvariantCulture), old ? "old" : "new", tempo.ToString("R", CultureInfo.InvariantCulture),
            .. block.Parameters.Select(p => p.Name + "=" + p.Value)]);

    // whether the waveform shown for a block was made from the block and the file as they are now: a decision that rewrites clips (OnlyFirstClipSounds) trusts it only then.
    // A read that has not ended, a file replaced on the disk or a changed parameter: not fresh, so nothing is rewritten on a picture of before.
    private bool FileWaveFresh(string name)
    {
        if (Parsed is not { } doc || doc.Blocks.FirstOrDefault(b => b.Name == name && b.Type == "import-audio") is not { } block) return false;
        if (PlaylistEditors.FileOf(block) is not { Length: > 0 } file || !fileWaveStamps.TryGetValue(name, out string? stamp)) return false;
        try
        {
            if (PlaylistEditors.ResolveFile(new Ample.Audio.IO.PhysicalFileSystem(), session.ProjectRoot, file).Full is not { } full) return false;
            DateTime written = File.GetLastWriteTimeUtc(full);
            bool deep = filePeaks.TryGetValue((full, written), out FilePeaks? known) && known.Deep;
            return stamp == WaveStamp(block, full, written, CountsOld(block, doc, AmpleVersions.Of(doc), deep), SongPlaces.TempoOf(doc.Project, block));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or AmpleException)
        {
            return false;
        }
    }

    private bool PlaysFile(string block) => Parsed?.Blocks.FirstOrDefault(b => b.Name == block)?.Type == "import-audio";
}
