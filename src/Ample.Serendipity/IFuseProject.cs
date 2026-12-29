using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>
/// The project behind a Fuse chain (W41): what <see cref="FuseChainHost"/> and the live instruments need from the project, and nothing else. The open
/// local project (<see cref="StudioSession"/>) is one; a project on a remote AMPLE server (<see cref="RemoteFuseProject"/>) is the other: it builds on
/// the server and plays the takes from a local cache. The twins and the instruments run here in both cases.
/// </summary>
public interface IFuseProject
{
    /// <summary>Gets the folder the instruments read project files from (a sample set, an imported recording); for a remote project a local folder that
    /// holds none of the server's files, so such an instrument plays from its take.</summary>
    string ProjectRoot { get; }

    /// <summary>Gets the templates.</summary>
    SpecData Spec { get; }

    /// <summary>Gets the blocks whose last take could not be made again because the project could not be reached (a remote server that went away): they
    /// play the take that was made before, which may be older than the text. Empty for a local project.</summary>
    IReadOnlySet<string> StaleBlocks { get; }

    /// <summary>Gets what the dry passes of the SoundFont twins of this project learned (a gm take is measured once per session), or null to measure each
    /// twin (plan/pulse/architecture.md 13.6).</summary>
    Ample.Audio.Streaming.TwinMeasures? Measures => null;

    /// <summary>Gets a number that goes up when a file that songs read (not a song itself) has other content: what was kept for the text of a song is then
    /// let go.</summary>
    long FilesRevision => 0;

    /// <summary>Parses a song as written.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The document.</returns>
    AmpleDocument Parse(string text);

    /// <summary>
    /// The song as it plays: component instances expanded into their parts (<c>inst__node</c>), as the build makes it, so a live tree runs the parts of an
    /// instance like any other block (plan/pulse/component-graph-live.md). A project that cannot expand gives the song as written.
    /// </summary>
    /// <param name="text">The song text.</param>
    /// <returns>The expanded document.</returns>
    AmpleDocument ParseForPlay(string text) => AmpleVersions.ForBuild(Parse(text));

    /// <summary>The song as it plays, read after an edit while it plays: a project may share the parse with the check of the same text.</summary>
    /// <param name="text">The song text.</param>
    /// <returns>The expanded document.</returns>
    AmpleDocument ParseForEdit(string text) => ParseForPlay(text);

    /// <summary>Builds one block and what feeds it, and gives its sound (one output port when <paramref name="port"/> is given).</summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">One output port to give instead of the block's main sound, or null.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    /// <param name="run">The run in the Build Log that shows this build, or null.</param>
    /// <returns>The sound of the block, or null and why not.</returns>
    Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
        string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null);

    /// <summary>
    /// Pulse: the sound of a block only when its take is already in the cache (a dry run of the build: nothing is rendered or stored), else null. A project
    /// that cannot look without building (the remote project) builds it, so Pulse waits there as Fuse does.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="port">One output port to give instead of the block's main sound, or null.</param>
    /// <param name="cancellationToken">Stops the look.</param>
    /// <returns>The sound of the block, or null when it has no take yet.</returns>
    async Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
        (await BuildBlockAsync(songPath, text, block, port, cancellationToken).ConfigureAwait(false)).Sound;

    /// <summary>
    /// Pulse, one pass before the first sound (W15, "compile, do not render"): the notes of the given note blocks in one build (what feeds them too,
    /// never an instrument or an effect), then one dry run of the whole song that finds every take in the cache. Null when the project cannot (the
    /// remote project): Pulse then asks per block.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="notes">The note blocks and their outputs the live instruments play.</param>
    /// <param name="cancellationToken">Stops the pass.</param>
    /// <returns>The pass, or null.</returns>
    Task<PulsePass?> PulsePassAsync(
        string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default) =>
        Task.FromResult<PulsePass?>(null);

    /// <summary>
    /// The one pass of Pulse (<see cref="PulsePassAsync(string, string, IReadOnlyCollection{ValueTuple{string, string}}, CancellationToken)"/>) that also
    /// hands the notes of each note block on as soon as that block is built (PULSE2: a cold pass of 46 outputs took 5 to 9 s, and every instrument waited
    /// for all of them). A project that cannot gives them only with the pass.
    /// </summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="notes">The note blocks and their outputs.</param>
    /// <param name="ready">Called with "block.output" and the data as each comes (on a pool thread), or null.</param>
    /// <param name="cancellationToken">Stops the pass.</param>
    /// <returns>The pass, or null.</returns>
    Task<PulsePass?> PulsePassAsync(
        string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready,
        CancellationToken cancellationToken = default) =>
        PulsePassAsync(songPath, text, notes, cancellationToken);

    /// <summary>Builds one block and gives the data of one of its outputs (the notes an instrument plays).</summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">The text as it is now.</param>
    /// <param name="block">The block.</param>
    /// <param name="output">The output.</param>
    /// <param name="cancellationToken">Stops the build.</param>
    /// <returns>The data and the bars, or null and why not.</returns>
    Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
        string songPath, string text, string block, string output, CancellationToken cancellationToken = default);

    /// <summary>Whether the data of a sound a build gave is still there (a clean-up or a move can remove it).</summary>
    /// <param name="source">The block and its take data.</param>
    /// <returns>False when opening it would fail because the data is gone.</returns>
    bool HasSound(WaveSource source) => true;

    /// <summary>Opens the sound a build gave as a seekable WAV stream; the caller disposes it.</summary>
    /// <param name="source">The block and its take data.</param>
    /// <param name="cancellationToken">Stops the read.</param>
    /// <returns>The stream.</returns>
    Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken);
}

/// <summary>What one Pulse pass found (<see cref="IFuseProject.PulsePassAsync"/>): the notes by block and output, the song's bars, and the takes in the cache.</summary>
/// <param name="Notes">The data of each note block's output, by "block.output".</param>
/// <param name="Bars">The song's length in bars as the build counts it.</param>
/// <param name="Sound">The sound of a block's take in the cache (one port, or null for the main sound), or null when it has none yet.</param>
public sealed record PulsePass(IReadOnlyDictionary<string, byte[]> Notes, int Bars, Func<string, string?, WaveSource?> Sound);
