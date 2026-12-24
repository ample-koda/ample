using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The files a length is worked out from: what a block names, read by the rules of the place that asks (a build and a live twin read the project,
/// Lite reads the files it was sent). A name that leads out of the project is refused with an <see cref="AmpleException"/>, a file that is not there is null.
/// </summary>
/// <param name="ProjectRoot">The project folder, or an empty text when there is none.</param>
/// <param name="AmpleRoot">The folder of the shipped files, or null.</param>
/// <param name="ReadText">Reads a file by the path a block names, as text.</param>
/// <param name="ReadBytes">Reads a file by the path a block names, as bytes.</param>
public sealed record BuildFiles(string ProjectRoot, string? AmpleRoot, Func<string, string?> ReadText, Func<string, byte[]?> ReadBytes)
{
    /// <summary>
    /// Gets a folder with newer copies of some files of the project, or null: the proposal of an assistant. A tracker looks for its files there first
    /// (<see cref="Layered"/>), and a path is checked against that folder as it is against the project.
    /// </summary>
    public string? Above { get; init; }

    /// <summary>
    /// Gets what gives the full path of a file in <see cref="Above"/> after the checks of the host (the working folder of an assistant follows no link), or null for
    /// the check of a project (<see cref="EngineFiles.Resolve"/>). It throws an <see cref="AmpleException"/> for a path it refuses.
    /// </summary>
    public Func<string, string>? AboveAt { get; init; }

    /// <summary>
    /// Gets what opens a path that <see cref="AboveAt"/> gave, or null to open it by name. The host holds the folder of the file while it opens it, so a folder that is
    /// swapped for a link after the check leads nowhere (security finding 163).
    /// </summary>
    public Func<string, FileStream>? AboveOpen { get; init; }

    /// <summary>Gets the reader of a place without files: every length comes from the song alone.</summary>
    public static BuildFiles None { get; } = new(string.Empty, null, _ => null, _ => null);

    /// <summary>The files of a project, resolved as the build resolves them (<see cref="EngineFiles.Resolve"/>).</summary>
    /// <param name="projectRoot">The project folder; an empty text gives <see cref="None"/>, since a planner may have no folder.</param>
    /// <param name="ampleRoot">The folder of the shipped files, or null.</param>
    /// <returns>The reader.</returns>
    public static BuildFiles Of(string projectRoot, string? ampleRoot)
    {
        ArgumentNullException.ThrowIfNull(projectRoot);
        if (projectRoot.Length == 0) return None;
        string? Existing(string file) => EngineFiles.Resolve(projectRoot, file) is { } full && File.Exists(full) ? full : null;
        return new BuildFiles(
            projectRoot,
            ampleRoot,
            file => Existing(file) is { } full ? File.ReadAllText(full) : null,
            file => Existing(file) is { } full ? File.ReadAllBytes(full) : null);
    }

    /// <summary>The files of a project with a proposal over them: a file of the proposal hides the one of the project.</summary>
    /// <param name="above">The folder of the proposal.</param>
    /// <param name="projectRoot">The project folder.</param>
    /// <param name="ampleRoot">The folder of the shipped files, or null.</param>
    /// <returns>The reader.</returns>
    public static BuildFiles Layered(string above, string projectRoot, string? ampleRoot)
    {
        BuildFiles first = Of(above, ampleRoot), second = Of(projectRoot, ampleRoot);
        return new BuildFiles(projectRoot, ampleRoot, f => first.ReadText(f) ?? second.ReadText(f), f => first.ReadBytes(f) ?? second.ReadBytes(f)) { Above = above };
    }
}

/// <summary>The clock a length is counted with: the rate and the song's tempo and meter.</summary>
/// <param name="Rate">Frames per second.</param>
/// <param name="SamplesPerBar">The frames of one bar of the song at that rate.</param>
/// <param name="BeatsPerBar">The length of a bar in quarter notes.</param>
/// <param name="TempoMilli">The tempo of the song in thousandths of a bpm.</param>
/// <param name="Version">The version of the song (<c>ample N</c>).</param>
public sealed record BlockClock(int Rate, int SamplesPerBar, double BeatsPerBar, long TempoMilli, int Version)
{
    /// <summary>
    /// Gets the clock of a song with later tempos or meters, from the bar where the block starts, or null. What counts bars, beats or rows of the song asks this one;
    /// the other values are then those of the first bar, or in a render those of all its bars as one (<see cref="RenderClock"/>).
    /// </summary>
    public Ample.Language.SongClock? Song { get; init; }

    /// <summary>The first frame of a bar of the block, by the bars of the song.</summary>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The frame, from the start of the block.</returns>
    public long StartOf(int bar) => Song is { } song ? song.BarStart(bar) : (bar - 1L) * SamplesPerBar;

    /// <summary>
    /// How many bars of the song a number of frames from the start of the block needs. A bar is rounded down to whole frames, so music of exactly two bars can be two frames
    /// longer than two of them (128.7 bpm): what is over by no more than that rounding needs no bar of its own.
    /// </summary>
    /// <param name="frames">The frames.</param>
    /// <returns>At least 1.</returns>
    public long BarsFor(long frames) =>
        frames <= 0 ? 1 : Song is { } song ? song.BarAt(frames - 1) : Math.Max(1, WholeBars(frames));

    private long WholeBars(long frames)
    {
        long bars = Math.DivRem(frames, SamplesPerBar, out long over);
        return over == 0 || (bars > 0 && over <= bars && over <= SamplesPerBar / 1000) ? bars : bars + 1;
    }

    /// <summary>How many bars of the song a frame is from the start of the block: 1.5 halfway the second bar.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The bars.</returns>
    public double BarsAt(long frame) => Song is { } song ? song.BarsAt(frame) - 1 : frame / (double)SamplesPerBar;

    /// <summary>The quarter notes from the start of the block to a frame.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The quarter notes.</returns>
    public double QuartersAt(long frame) => Song is { } song ? song.QuartersAt(frame) : frame * BeatsPerBar / SamplesPerBar;

    /// <summary>The clock of a render. The tempo is worked out from the exact length of a bar, so a caller that gives only whole frames is at most a thousandth of a bpm off per bar.</summary>
    /// <param name="request">The request.</param>
    /// <returns>The clock.</returns>
    public static BlockClock Of(RenderRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        double perBar = request.ExactSamplesPerBar > 0 ? request.ExactSamplesPerBar : request.SamplesPerBar;
        long tempo = request.Span is { } span
            ? (long)Math.Round(span.Clock.TempoAt(0) * 1000)
            : (long)Math.Round(request.BeatsPerBar * 60_000.0 * request.SampleRate / Math.Max(1, perBar));
        return new BlockClock(request.SampleRate, request.SamplesPerBar, request.BeatsPerBar, tempo, request.AmpleVersion) { Song = request.Span?.Clock };
    }
}

/// <summary>
/// A renderer whose block lasts as long as something it reads from a file or from its own text (the playlist of a sequencer, the order list of a module):
/// the length rule of an unplaced block asks it instead of using the default of 8 bars. The build, the live twins, Pulse and the host policies ask the same way
/// (<c>BuildEngine.EffectiveBars</c>). Beside <see cref="IBlockDurationPlanner"/>, which gets no files.
/// </summary>
public interface IFileDurationPlanner : IBlockRenderer
{
    /// <summary>
    /// Gets how long the block's own content lasts, in frames, or null when it cannot be known. It never renders audio. It may throw <see cref="AmpleException"/>
    /// for a file it cannot read; the length rule then goes on as if it said null, and the render reports the problem.
    /// </summary>
    /// <param name="block">The unplaced block, without a <c>bars</c> parameter.</param>
    /// <param name="spec">The template of the block type.</param>
    /// <param name="files">The files the block may read.</param>
    /// <param name="clock">The clock the frames are counted with.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The frames, or null.</returns>
    long? PlannedFrames(BlockNode block, TemplateSpec spec, BuildFiles files, BlockClock clock, CancellationToken token);
}
