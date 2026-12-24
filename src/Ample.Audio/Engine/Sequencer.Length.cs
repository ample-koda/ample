using Ample.Language;

namespace Ample.Audio.Engine;

internal sealed partial class SequencerRenderer : IFileDurationPlanner
{
    /// <inheritdoc/>
    /// <remarks>
    /// The end of the last clip of the playlist, so that a long performance is not cut at the default of 8 bars. The playlist counts in bars of the song, so the
    /// frames are whole bars.
    /// </remarks>
    public long? PlannedFrames(BlockNode block, TemplateSpec spec, BuildFiles files, BlockClock clock, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(clock);
        token.ThrowIfCancellationRequested();
        string? embedded = block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value;
        string file = block.Parameters.FirstOrDefault(p => p.Name == "file")?.Value.Trim().Trim('"') ?? string.Empty;
        string? text = !string.IsNullOrWhiteSpace(embedded) ? embedded : file.Length > 0 ? files.ReadText(file) : null;
        if (text is null) return null;
        SequenceFile sequence = SequenceFile.Parse(text);
        if (sequence.Clips.Count == 0) return null;
        long bars = sequence.Clips.Max(c => (long)c.At + c.Bars - 1);
        return clock.Song is { } song ? song.BarStart((int)Math.Min(bars, SongTimeline.LastBar) + 1) : bars * clock.SamplesPerBar;
    }
}
