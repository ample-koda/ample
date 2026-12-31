using System.IO;
using Ample.Audio.Streaming;
using Ample.Audio.Tracker;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The music of a tracker block that plays is edited (plan/tracker/PRODUCT-ENGINE.md section 7): the players of the block walk to the place with the new music on another thread
/// and every lane goes over to it at one frame. The tree stays. An order that is put in or taken out before the place moves the song along, so the same row goes on. What cannot
/// be read changes nothing: the music before it plays on, and the status says so.
/// </summary>
public sealed partial class FuseChainHost
{
    /// <summary>Gets or sets how long the text rests before an edit is read while a tracker plays: keys that are held down are read together.</summary>
    internal static TimeSpan TrackerEditDelay { get; set; } = TimeSpan.FromMilliseconds(40);

    private readonly Dictionary<string, TrackerRetune> trackerEdits = new(StringComparer.Ordinal);   // per block the newest edit; only this one may change anything
    private (string Song, TrackerTileTable Table)? trackerTable;   // the players of the newest tree: the next tree of the song uses their states again

    private (string Song, TrackerLiveRacks Racks)? liveRacks;   // the running plugins of the trackers, from the first tree of a song to its stop
    private IReadOnlyCollection<string> nearInstruments = [];   // the instruments of the tree that are close to their take

    /// <summary>One edit of a tracker block: its end, and what came of it. Written on the thread that makes it, read on the UI thread afterwards.</summary>
    private sealed class TrackerRetune
    {
        private readonly CancellationTokenSource stop = new();

        /// <summary>Gets what ends it.</summary>
        public CancellationToken Token => stop.Token;

        /// <summary>Gets or sets why the block cannot be played, or null.</summary>
        public string? Refusal { get; set; }

        /// <summary>Gets or sets whether a newer edit came first.</summary>
        public bool Overtaken { get; set; }

        /// <summary>Gets or sets whether the notes were changed, not only a value.</summary>
        public bool Music { get; set; }

        /// <summary>Gets or sets the frames that the place that sounds moved by.</summary>
        public long Shift { get; set; }

        public void End() => stop.Cancel();
    }

    /// <summary>Gets whether a tracker plays live in the tree.</summary>
    internal bool TrackerPlays { get; private set; }

    // the players of a new tree; a jump or an edit in the same song goes on with the states that were saved
    private TrackerTileTable TrackersOf(string song)
    {
        TrackerTileTable fresh = new(keepStates: FuseWorkers.ForStudio is not null, before: trackerTable is { } was && was.Song == song ? was.Table : null)
        {
            Racks = LiveRacksOf(song),
        };
        trackerTable = (song, fresh);
        return fresh;
    }

    // UI thread: the running plugins of the trackers of the song that plays; those of another song stop
    private TrackerLiveRacks LiveRacksOf(string song)
    {
        if (liveRacks is { } there && there.Song == song) return there.Racks;
        TakeLiveRacks()?.Dispose();
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        TrackerLiveRacks made = new() { Allows = static block => FuseSettings.Current.Policy.Allows(block) };
        made.Stopped += (block, why) => ui.BeginInvoke(() => TrackerPluginStopped(made, block, why));
        liveRacks = (song, made);
        return made;
    }

    private TrackerLiveRacks? TakeLiveRacks()
    {
        TrackerLiveRacks? was = liveRacks?.Racks;
        liveRacks = null;
        return was;
    }

    // UI thread: a plugin of a tracker did not start or stopped: the block goes on with its take, once, with the reason
    private void TrackerPluginStopped(TrackerLiveRacks of, string block, string why)
    {
        if (!ReferenceEquals(liveRacks?.Racks, of)) return;   // the song that it belonged to does not play any more
        Log("warning", $"{block}: {why} It plays from its take now.", block, "tracker-plugin", why);
        StatusChanged?.Invoke($"{block}: {why} It plays from its take now.");
        if (segmentSession is not null) SegmentTextChanged();   // the session is opened again and does not ask for this plugin
        else Relisten($"{block}: a plugin stopped");
    }

    /// <summary>Why a tracker block plays its take in the live tree, or null when no plugin is the reason.</summary>
    /// <param name="block">The block.</param>
    /// <param name="projectRoot">The folder of the project.</param>
    /// <param name="racks">The running plugins of the tree, or null when it has none (a pad).</param>
    /// <returns>The reason.</returns>
    internal static string? WhyTrackerTake(BlockNode block, string projectRoot, TrackerLiveRacks? racks)
    {
        ArgumentNullException.ThrowIfNull(block);
        if (TrackerLive.TakeReason(block, projectRoot) is not { } held) return null;
        if (racks is null) return held;
        if (racks.Allows?.Invoke(block.Name) == false) return held + "; approximations are off for it";
        return (racks.WhyTake(block.Name) ?? TrackerLive.WhyNotLive(block, projectRoot))?.TrimEnd('.') ?? held;
    }

    /// <summary>The states with the live instruments that are close to their take: a tracker whose plugins play live.</summary>
    /// <param name="states">The states of the plan.</param>
    /// <param name="near">The instruments.</param>
    /// <returns>The same states.</returns>
    internal static Dictionary<string, FuseKind> NearInstruments(Dictionary<string, FuseKind> states, IReadOnlyCollection<string> near)
    {
        ArgumentNullException.ThrowIfNull(states);
        ArgumentNullException.ThrowIfNull(near);
        foreach (string name in near)
        {
            if (states.TryGetValue(name, out FuseKind kind) && kind == FuseKind.Realtime) states[name] = FuseKind.Approximation;
        }

        return states;
    }

    private TrackerRetune NewestTrackerEdit(string block)
    {
        EndTrackerEdit(block);
        return trackerEdits[block] = new TrackerRetune();
    }

    private void EndTrackerEdit(string block)
    {
        if (trackerEdits.Remove(block, out TrackerRetune? old)) old.End();
    }

    private void EndTrackerEdits()
    {
        foreach (TrackerRetune edit in trackerEdits.Values) edit.End();
        trackerEdits.Clear();
    }

    // any thread but the audio thread and the UI thread: the block after an edit goes to the players that play it
    private static bool RetuneTracker(InstrumentDraft want, TrackerRetune? edit, TrackerLiveRacks? racks)
    {
        ArgumentNullException.ThrowIfNull(edit);
        string block = want.Node.Name;
        IReadOnlyList<InstrumentInput> places = want.Voice.PlacesOf(block);
        if (places.Count == 0) return false;
        TrackerTileTable drafts = new() { Racks = racks, Drafts = true };   // compared with what plays: it starts no plugin
        IStreamingInstrument? Twin(InstrumentInput place) => FuseInstruments.Create(
            want.Current.Spec, want.Current.ProjectRoot, want.Song, want.Node, place.Notes, want.Voice.Input.SampleRate, output: place.Output, trackers: drafts,
            steered: place.Steered);
        try
        {
            List<IStreamingInstrument> done = [];
            foreach (InstrumentInput place in places)
            {
                IStreamingInstrument playing = place.Instrument;
                if (done.Any(d => TrackerLiveEdit.Shared(d, playing))) continue;   // the lanes of a block go over together
                if (Twin(place) is not { } fresh)
                {
                    edit.Refusal = TrackerLiveEdit.Refusal(want.Node, want.Current.ProjectRoot, edit.Token);
                    return false;
                }

                edit.Token.ThrowIfCancellationRequested();
                if (fresh is IRetunableInstrument values && values.CanTakeOver(playing)) return want.Voice.RetuneInstrument(block, (p, _) => Twin(p));
                TrackerLiveEditResult result = TrackerLiveEdit.Take(playing, fresh, edit.Token);
                edit.Overtaken |= result.Outcome == TrackerEditOutcome.Overtaken;
                if (result.Outcome is TrackerEditOutcome.Overtaken or TrackerEditOutcome.Other) return false;
                edit.Music = true;
                edit.Shift = result.Shift;
                done.Add(playing);
            }

            want.Voice.HearSoon(block);
            return true;
        }
        catch (OperationCanceledException)
        {
            edit.Overtaken = true;
            return false;
        }
        catch (Exception e) when (e is AmpleException or IOException or UnauthorizedAccessException)
        {
            edit.Refusal = e.Message;
            return false;
        }
    }

    // UI thread: the new music plays, or waits at the place it moved to
    private void TrackerRetuned(InstrumentDraft want, TrackerRetune? edit)
    {
        if (edit is not { Music: true }) return;
        Log("info", $"{want.Node.Name}: the edited music plays.", want.Node.Name, "tracker-edit", null);
        if (edit.Shift == 0) return;
        // the song goes along with the order that was put in or taken out before this place: everything after it stands that much later or earlier in the build too
        SeekSeconds(Math.Max(0, PositionSeconds + ((double)edit.Shift / want.Voice.Input.SampleRate)));
    }

    // UI thread: an edit that changed nothing; false when the tree has to be made again for it
    private bool TrackerKeeps(InstrumentDraft want, TrackerRetune edit)
    {
        if (edit.Overtaken) return true;
        if (edit.Refusal is not { } why) return false;
        Log("warning", $"{want.Node.Name} cannot play as it is written now: {why} The music before it plays on.", want.Node.Name, "tracker-edit", why);
        StatusChanged?.Invoke($"{want.Node.Name}: {why} The music before it plays on.");
        return true;
    }

    // UI thread: the text cannot be read at all; the person who edits a pattern while it plays is told, as the sound does not follow
    private void SayUnreadable(Diagnostic wrong)
    {
        if (!TrackerPlays) return;
        StatusChanged?.Invoke($"Line {wrong.Line}: {wrong.Message} The music before the edit plays on.");
    }

    // UI thread: a module, a tracker text or a sample changed on the disk (the editor of a file saves it too): the blocks that play it take it as an edit
    private void TrackerFilesChanged(IReadOnlyCollection<string>? paths)
    {
        if (voice is not { } v || lastRead is not { } read || session() is not { } current) return;
        KnowLate(current, v);
        if (!TrackerPlays) return;
        foreach (string name in liveInstruments)
        {
            if (read.Doc.Blocks.FirstOrDefault(b => b.Name == name) is not { Type: "tracker" } node) continue;
            if (paths is not null && !v.PlacesOf(name).Any(p => paths.Any(f => TrackerLiveEdit.Reads(p.Instrument, f)))) continue;
            instrumentWanted[name] = new InstrumentDraft(current, v, read.Doc, node, version, Written: true);
            EndTrackerEdit(name);
        }

        if (!instrumentBusy) MakeInstrument();
    }
}
