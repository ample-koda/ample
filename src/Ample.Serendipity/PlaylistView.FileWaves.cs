using System.Windows;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The sound of an audio file as the clips of its block play it, read from the file itself: it is there before the song is built.</summary>
/// <param name="Wave">The stretch of the file that the block plays (from its start to its end).</param>
/// <param name="Shift">The seconds from the start of a clip to the sound (the offset of the block).</param>
/// <param name="Loops">Whether the stretch repeats.</param>
/// <param name="Again">Whether it begins again at every clip (<c>placements restart</c>).</param>
public sealed record FileWave(WavePyramid Wave, double Shift, bool Loops, bool Again);

/// <summary>The waveform of a sound file in its clips, and the clips that begin after the file is over.</summary>
public sealed partial class PlaylistView
{
    private const int MostPasses = 256;   // the repeats of a short loop that are drawn in one clip

    private IReadOnlyDictionary<string, FileWave> fileWaves = new Dictionary<string, FileWave>();
    private readonly Dictionary<(string, double, double, Rect, int), StreamGeometry> fileShapes = [];

    /// <summary>Gives the clips of the sound files their waveforms.</summary>
    /// <param name="waves">The waveform by block name.</param>
    public void SetFileWaves(IReadOnlyDictionary<string, FileWave> waves)
    {
        ArgumentNullException.ThrowIfNull(waves);
        fileWaves = waves;
        fileShapes.Clear();
        InvalidateVisual();
    }

    // a copy of a clip of a sound file plays the file again whatever the behaviour clip.place is: to go on in a file that is over is silence
    private bool RepeatsOf(string block) => Repeats || IsSoundFile(block);

    private bool IsSoundFile(string block) => types.GetValueOrDefault(block) == "import-audio";

    // the seconds of the file (after its shift) under a clip, or null when the view cannot say it: a clip with a place inside a bar, or one of the whole song
    private (double From, double To)? FileSpan(FileWave file, PlaylistLine line, PlaylistClip clip, double at, double length)
    {
        if (clip.Fine || clip.Implicit) return null;
        int begin = file.Again ? (int)Math.Round(at) : TakeStart(line, clip);
        (double from, double to) = axis.Changes ? axis.TakeSpan(at, length, begin) : TimelineView.ClipWaveSpan(at, length, begin, axis.BeatsIn(0) * 60 / tempo);
        return (from - file.Shift, to - file.Shift);
    }

    // why nothing is heard in a clip of a sound file, or null
    private string? FileSilence(PlaylistClip clip)
    {
        if (!fileWaves.TryGetValue(clip.Block, out FileWave? file) || file.Loops) return null;
        if (layout.Lines.FirstOrDefault(l => l.Clips.Contains(clip)) is not { } line || FileSpan(file, line, clip, clip.At, clip.Length) is not { } span) return null;
        return span.From >= file.Wave.Seconds ? "The sound file is over before this clip." : span.To <= 0 ? "The sound file begins after this clip." : null;
    }

    /// <summary>Gets the bars of a clip that a double click makes: four, and for a sound file as many as its first clip, or a short sound would play several times.</summary>
    /// <param name="line">The line.</param>
    /// <param name="block">The block that gets the clip.</param>
    /// <returns>The bars.</returns>
    internal int ClickedLength(PlaylistLine line, string block) =>
        IsSoundFile(block) && line.Clips.Where(c => c.Block == block && !c.Implicit).MinBy(c => c.At) is { Length: > 0 } first ? first.Length : 4;

    /// <summary>Gets whether a sound file has more than one clip and every clip after its first is silent: then it can begin again in all of them, and nothing that is heard changes.</summary>
    /// <param name="block">The block that plays the file.</param>
    /// <returns>False too for a file that was cut in pieces (a later clip goes on in it), and while the file is not read yet.</returns>
    internal bool OnlyFirstClipSounds(string block)
    {
        PlaylistClip[] clips = [.. layout.Lines.SelectMany(l => l.Clips).Where(c => c.Block == block).DistinctBy(c => c.Index).OrderBy(c => c.At)];
        return clips.Length > 1 && clips.Skip(1).All(c => FileSilence(c) is not null);
    }

    private bool DrawFileWave(DrawingContext dc, PlaylistLine line, PlaylistClip clip, double at, double length, Rect box, double width)
    {
        if (!fileWaves.TryGetValue(clip.Block, out FileWave? file) || FileSpan(file, line, clip, at, length) is not { } span) return false;
        if (axis.Changes && (file.Loops || file.Shift != 0)) return false;   // the take of the build is drawn there
        double head = StudioMaterials.On ? StudioSizes.ClipHead + 1 : 14, seconds = file.Wave.Seconds;
        Rect inner = new(box.Left + 1, box.Top + head, Math.Max(1, box.Width - 2), Math.Max(4, box.Height - head - 2));
        double left = Math.Max(inner.Left, HeaderWidth), right = Math.Min(inner.Right, width);
        if (right - left < 2 || span.To <= span.From || seconds <= 0) return false;
        int level = file.Wave.LevelFor(span.To - span.From, inner.Width);
        int first = file.Loops ? Math.Max(0, (int)Math.Floor(span.From / seconds)) : 0, last = file.Loops ? Math.Min(first + MostPasses, (int)Math.Ceiling(span.To / seconds)) : 1;
        (Brush fill, Pen outline) = WaveColors.For(clip.Block);
        bool drawn = false;
        for (int pass = first; pass < last; pass++)
        {
            double from = span.From - (pass * seconds), to = span.To - (pass * seconds);
            if (to <= 0 || from >= seconds) continue;
            (string, double, double, Rect, int) key = (clip.Block, from, to, inner, level);
            if (!fileShapes.TryGetValue(key, out StreamGeometry? shape))
            {
                if (fileShapes.Count > 512) fileShapes.Clear();
                shape = TimelineView.ClipShape(file.Wave, level, from, to, inner, left, right, axis.MapOf(this, file.Again ? (int)Math.Round(at) : TakeStart(line, clip), 0));
                fileShapes[key] = shape;
            }

            dc.DrawGeometry(fill, outline, shape);
            drawn = true;
        }

        return drawn;
    }
}
