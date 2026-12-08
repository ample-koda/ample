using System.IO;
using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Stairway.Playback;

namespace Ample.Stairway.Performance;

/// <summary>The sound of a clip as a set plays it: two branches of its block (one lap each, they take turns), the frames of a lap, why it is not live.</summary>
/// <param name="First">The branch of the odd laps.</param>
/// <param name="Second">The branch of the even laps.</param>
/// <param name="Length">The frames of one lap.</param>
/// <param name="Streams">The streams the branches opened (closed when the set lets go of the clip).</param>
/// <param name="Waits">Whether a part of it plays silent until its take lands (Pulse, RENDER).</param>
/// <param name="Why">Why it plays from a take, or an empty text.</param>
public sealed record ClipSound(FuseChainVoice First, FuseChainVoice Second, long Length, IReadOnlyList<Stream> Streams, bool Waits, string Why)
{
    /// <summary>Lets go of both branches and their streams.</summary>
    public void Retire()
    {
        First.RetireAll();
        Second.RetireAll();
        foreach (Stream s in Streams) s.Dispose();
    }
}

/// <summary>
/// The one place of the Performance workspace that knows the play mode (plan/native-studio-performance.md 7): it makes the branch of a clip's block. Build
/// and Fuse: the block's take (built first when it is missing); Pulse: the block's live branch, as the song's tree in Pulse would play it, with what is not
/// there yet silent until it lands. Everything else (the launch, the lanes, laps, scenes, capture) is one path for every mode.
/// </summary>
public sealed class ClipBranches
{
    /// <summary>A frame that never comes: the line a branch inside a clip is given, so only the set hands a clip over (hook H1).</summary>
    public const long Never = long.MaxValue / 4;

    private readonly IFuseProject session;
    private readonly PlayMode mode;
    private PulseProject? pulse;

    /// <summary>Initializes a new instance of the <see cref="ClipBranches"/> class.</summary>
    /// <param name="session">The open project.</param>
    /// <param name="mode">The mode of the toolbar.</param>
    public ClipBranches(IFuseProject session, PlayMode mode)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.mode = mode;
    }

    /// <summary>Gets the mode.</summary>
    public PlayMode Mode => mode;

    /// <summary>Raised on a pool thread when a take a Pulse clip waited for came in (the block): the set makes the clips that wait again.</summary>
    public event Action<string>? Landed;

    /// <summary>Gets the project the branches are made from (the session, or the Pulse project of the set).</summary>
    public IFuseProject Project => mode == PlayMode.Pulse ? PulseOf() : session;

    /// <summary>Gets how the take of every block a Pulse clip asked for stands (empty outside Pulse).</summary>
    /// <returns>The states.</returns>
    public IReadOnlyDictionary<string, PulseTake> States() => pulse?.States() ?? new Dictionary<string, PulseTake>();

    /// <summary>The Pulse pass for a song text (the notes of every note block and the takes in the cache, in one go); nothing outside Pulse.</summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">Its text.</param>
    /// <returns>The pass.</returns>
    public Task PrepareAsync(string songPath, string text)
    {
        if (mode != PlayMode.Pulse) return Task.CompletedTask;
        PulseProject p = PulseOf();
        return Task.Run(() => PrepareCore(p, songPath, text));   // the parse and the plan of a big song take 100 ms or more: never on the UI thread
    }

    private Task PrepareCore(PulseProject p, string songPath, string text)
    {
        AmpleDocument parsed = ParsedFor(p, text);
        StreamTiming timing = FusePlan.TimingOf(parsed, 1);
        p.SilentRate = timing.SongRate;
        p.SilentFrames = (long)FuseChainHost.SongBars(parsed) * timing.SamplesPerBar;
        long perBar = Math.Max(1, (long)timing.SamplesPerBar), lead = timing.SongRate / 2;
        p.BranchLine = frame => ((Math.Max(0, frame) + lead) / perBar + 1) * perBar;   // H1: a part of a clip that lands comes in on the clip's next bar, half a second ahead
        p.BeginTree();
        return p.Prepare(songPath, text, FuseChainHost.NotesOf(parsed));
    }

    /// <summary>Makes the sound of a clip's block; null and why when the block is not in the song or its branch cannot be made.</summary>
    /// <param name="songPath">The song.</param>
    /// <param name="text">Its text.</param>
    /// <param name="block">The block.</param>
    /// <returns>The sound, or the reason.</returns>
    public Task<(ClipSound? Sound, string Message)> MakeAsync(string songPath, string text, string block)
    {
        IFuseProject project = Project;
        return Task.Run(() => MakeCoreAsync(project, songPath, text, block));   // parse, plan and the two voices of a clip run on the pool, the UI thread only gets the result
    }

    // the song is parsed once per text and project and shared by every clip (a clip used to parse the whole song again: 150 ms each, on the UI thread)
    private readonly object parseLock = new();
    private (IFuseProject Project, string Text, AmpleDocument Doc)? parsedLast;

    /// <summary>The song as it plays, parsed once per text and shared (the set's timing reads it too: one parse less per deck, PF22).</summary>
    /// <param name="text">The song's text.</param>
    /// <returns>The parsed song.</returns>
    public AmpleDocument Parsed(string text) => ParsedFor(Project, text);

    private AmpleDocument ParsedFor(IFuseProject project, string text)
    {
        lock (parseLock)
        {
            if (parsedLast is { } known && ReferenceEquals(known.Project, project) && string.Equals(known.Text, text, StringComparison.Ordinal)) return known.Doc;
        }

        AmpleDocument doc = project.ParseForPlay(text);
        lock (parseLock) parsedLast = (project, text, doc);
        return doc;
    }

    /// <summary>The bar the first note of a clip's block sounds on (through the note blocks that feed it), or null while the notes are not there.</summary>
    /// <param name="text">The song's text.</param>
    /// <param name="block">The block of the clip.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <returns>The bar counted from 1.</returns>
    public int? FirstNoteBar(string text, string block, double beatsPerBar)
    {
        if (pulse is null) return null;
        AmpleDocument doc = ParsedFor(Project, text);
        HashSet<string> seen = new(StringComparer.Ordinal) { block };
        Queue<string> todo = new([block]);
        int? best = null;
        while (todo.Count > 0)
        {
            string name = todo.Dequeue();
            if (NoteStarts.FirstBar(pulse.NoteBytes(name + ".notes"), beatsPerBar) is { } bar && (best is null || bar < best)) best = bar;
            BlockNode? node = doc.Blocks.FirstOrDefault(b => b.Name == name && !b.Skipped);
            if (node is null) continue;
            foreach (FromLine from in node.Froms.Where(f => !f.Disabled && f.Output == "notes"))
            {
                if (seen.Add(from.Block)) todo.Enqueue(from.Block);
            }
        }

        if (best is null) RenderTrace.Line($"firstnote {block}: none; {pulse.NoteDebug()}");
        return best;
    }

    private async Task<(ClipSound? Sound, string Message)> MakeCoreAsync(IFuseProject project, string songPath, string text, string block)
    {
        AmpleDocument parsed = ParsedFor(project, text);
        int rate = FuseChainHost.ChainRate(parsed);
        // Build and Fuse: nothing live (an empty hot set), the block's take; Pulse: the whole policy, live where it can
        FuseChainHost.Played how = new(
            rate,
            StudioAudioOutput.Shared.OutputLatency.TotalMilliseconds,
            Hot: mode == PlayMode.Pulse ? null : Array.Empty<string>(),
            Pulse: mode == PlayMode.Pulse);
        if (FuseChainHost.PlayedPlan(parsed, project.Spec, block, how, FuseSettings.Current) is not { } fit) return (null, $"{block} is not in the song.");
        List<Stream> streams = [];
        FuseChainVoice? first = await FuseChainHost.SubVoiceAsync(project, songPath, text, parsed, fit.Plan, rate, 2, streams).ConfigureAwait(false);
        FuseChainVoice? second = first is null ? null
            : await FuseChainHost.SubVoiceAsync(project, songPath, text, parsed, fit.Plan, rate, 2, streams).ConfigureAwait(false);
        if (first is null || second is null)
        {
            first?.RetireAll();
            foreach (Stream s in streams) s.Dispose();
            return (null, $"The sound of {block} could not be made.");
        }

        bool waits = first.Input is SwapInput;   // Pulse: its source is not there yet and comes in later (PulseProject.Later)
        long length = LengthOf(parsed, block, first, FusePlan.TimingOf(parsed, rate).SamplesPerBar);
        return (new ClipSound(first, second, length, streams, waits, fit.Plan.Why), string.Empty);
    }

    /// <summary>
    /// The frames of one lap of a clip: one part of the block is its bars; else its take's length, a live instrument's length, a sum's first input's; at
    /// least one bar when nothing says.
    /// </summary>
    /// <param name="parsed">The song.</param>
    /// <param name="block">The block.</param>
    /// <param name="branch">Its branch.</param>
    /// <param name="framesPerBar">The frames of a bar.</param>
    /// <returns>The frames.</returns>
    public static long LengthOf(AmpleDocument parsed, string block, FuseChainVoice branch, long framesPerBar)
    {
        ArgumentNullException.ThrowIfNull(parsed);
        ArgumentNullException.ThrowIfNull(branch);
        if (parsed.Blocks.FirstOrDefault(b => b.Name == block && !b.Skipped) is { Parts: [var part] }) return part.Length * framesPerBar;
        FuseChainVoice inner = branch.Input is SwapInput later ? later.Current : branch;   // Pulse: the branch as it plays now
        IFuseInput bottom = inner.Input is PlacedInput placed ? placed.Inner : inner.Input;
        long own = bottom switch
        {
            TakeInput t => t.FirstTake?.LengthFrames ?? 0,
            InstrumentInput i => i.Instrument.LengthFrames,
            _ => inner.LoopFrames,
        };
        return own > 0 ? own : framesPerBar;
    }

    /// <summary>Stops the background builds of Pulse (Leave, another song).</summary>
    public void Cancel() => pulse?.Cancel();

    private PulseProject PulseOf()
    {
        if (pulse is not null) return pulse;
        pulse = new PulseProject(session) { NextLine = () => Never };   // H1: a part inside a clip never comes in on its own; the set hands the clip over
        pulse.CameIn += block => Landed?.Invoke(block);
        pulse.OpenRun = b => FuseChainHost.OpenLog?.Invoke(b, "Performance");
        return pulse;
    }
}
