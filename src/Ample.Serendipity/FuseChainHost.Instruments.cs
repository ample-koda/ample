using Ample.Audio.Streaming;
using Ample.Language;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity;

/// <summary>
/// The knobs of the instruments that play live (plan/pulse-live P2): a value is heard while the song plays, without a build and without a new tree. A twin of the new
/// values is made off the UI thread from the notes the instrument plays, and takes over from the one that plays (the sounding notes go on) or fades in.
/// </summary>
public sealed partial class FuseChainHost
{
    private HashSet<string> liveInstruments = new(StringComparer.Ordinal);   // the instruments that play live in the tree, not from their take
    private readonly Dictionary<string, string> instrumentPrints = new(StringComparer.Ordinal);   // the values each live instrument plays now
    private readonly Dictionary<string, InstrumentDraft> instrumentWanted = new(StringComparer.Ordinal);   // per instrument, the newest values not made yet
    private bool instrumentBusy;
    private readonly Dictionary<string, BlockNode> pluginHeard = new(StringComparer.Ordinal);   // per plugin-instrument that plays live, the block its running plugin has the values of

    private sealed record InstrumentDraft(IFuseProject Current, FuseChainVoice Voice, AmpleDocument Song, BlockNode Node, long Version, bool Written);

    // a new tree: which instruments play live, and the values they play
    private void KnowInstruments(FuseChainVoice made, AmpleDocument parsed)
    {
        liveInstruments = made.LiveInstruments();
        instrumentPrints.Clear();
        pluginHeard.Clear();
        TrackerPlays = false;
        nearInstruments = made.NearInstruments();
        foreach (string name in nearInstruments) Log("warning", $"{name}: {Ample.Audio.Tracker.TrackerLive.ApproximateNote}", name);
        foreach (string name in liveInstruments)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            instrumentPrints[name] = Fingerprint(node);
            if (node.Type == "plugin-instrument") pluginHeard[name] = node;
            TrackerPlays |= node.Type == "tracker";
        }
    }

    // B2: a change that is only plugin parameters goes to the plugin that runs (a parameter event in its next block); the twin is not made again
    private bool TurnPlugin(FuseChainVoice v, string block, BlockNode after, int songVersion, string projectRoot)
    {
        if (!pluginHeard.TryGetValue(block, out BlockNode? before)) return false;
        if (Ample.Plugins.Standard.PluginCatalog.Find(after, songVersion, projectRoot) is not { } plugin) return false;
        if (!FusePluginKnobs.Turn(v, plugin, before, after)) return false;
        pluginHeard[block] = after;
        return true;
    }

    private void ForgetInstruments()
    {
        pluginHeard.Clear();
        liveInstruments = new HashSet<string>(StringComparer.Ordinal);
        instrumentPrints.Clear();
        instrumentWanted.Clear();
        TrackerPlays = false;
        nearInstruments = [];
        EndTrackerEdits();
    }

    /// <summary>
    /// The block with some of its values replaced, as the text would have them once written (plan/pulse-live P2): a value that is written is replaced, one that is not
    /// is added, <c>default</c> takes the line away (the template's value plays). An option inside a section (a dotted path) is placed in a copy of the sections
    /// (<see cref="SectionDrafts.With"/>). Null when a flat value is not a parameter the block's template has, or a dotted one names a section the song does not
    /// write: such a knob is heard once it is written.
    /// </summary>
    /// <param name="node">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <returns>The copy, or null.</returns>
    internal static BlockNode? Drafted(BlockNode node, TemplateSpec template, IReadOnlyList<(string Name, string Value)> values, bool plugin = false)
    {
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        if (!plugin && values.Any(v => !SectionDrafts.IsSection(v.Name) && !template.Parameters.ContainsKey(v.Name) && node.Parameters.All(p => p.Name != v.Name))) return null;
        List<SectionNode> sections = node.Sections;
        if (values.Any(v => SectionDrafts.IsSection(v.Name)))
        {
            if (SectionDrafts.With(node.Sections, values) is not { } drafted) return null;
            sections = drafted;
        }

        BlockNode copy = node.CopyHeader(sections);
        copy.Parts.AddRange(node.Parts);
        copy.Flags.AddRange(node.Flags);
        copy.Froms.AddRange(node.Froms);
        copy.ControlRefs.AddRange(node.ControlRefs);
        copy.Directives.AddRange(node.Directives);
        foreach (Parameter p in node.Parameters)
        {
            int at = Last(values, p.Name);
            if (at < 0) copy.Parameters.Add(p);
            else if (!IsDefault(values[at].Value)) copy.Parameters.Add(p with { Value = values[at].Value, Written = null });
        }

        foreach ((string name, string value) in values.Where((v, i) => Last(values, v.Name) == i && !SectionDrafts.IsSection(v.Name)))
        {
            if (node.Parameters.All(p => p.Name != name) && !IsDefault(value)) copy.Parameters.Add(new Parameter(name, value, node.Line));
        }

        return copy;
    }

    private static int Last(IReadOnlyList<(string Name, string Value)> values, string name)
    {
        for (int i = values.Count - 1; i >= 0; i--)
        {
            if (values[i].Name == name) return i;
        }

        return -1;
    }

    private static bool IsDefault(string value) => value.Trim().Trim('"') == "default";

    // UI thread: a knob of an instrument that plays live is dragged; the twin of the newest values is made off the UI thread, one at a time
    private bool PreviewInstrument(IFuseProject current, FuseChainVoice v, string block, IReadOnlyList<(string Name, string Value)> values)
    {
        AmpleDocument song = Heard(current);
        if (song.Blocks.FirstOrDefault(b => b.Name == block) is not { } node || !current.Spec.Templates.TryGetValue(node.Type, out TemplateSpec? template)) return false;
        if (node.Type == "plugin-instrument" && pluginHeard.TryGetValue(block, out BlockNode? playing))
        {
            // the values are plugin lines, which the template does not list: they are laid over the block the running plugin has the values of
            if (Drafted(playing, template, values, plugin: true) is { } turned && TurnPlugin(v, block, turned, AmpleVersions.Of(song), current.ProjectRoot))
            {
                instrumentPrints[block] = Fingerprint(turned);
                return true;
            }
        }

        if (Drafted(node, template, values) is not { } drafted) return false;
        instrumentWanted[block] = new InstrumentDraft(current, v, song, drafted, version, Written: false);
        if (!instrumentBusy) MakeInstrument();
        return true;
    }

    // UI thread: an edit was read; a live instrument whose values changed takes them while it plays (one that heard them while dragged has nothing to do)
    private void TurnInstruments(IFuseProject current, FuseChainVoice v, AmpleDocument parsed)
    {
        foreach (string name in liveInstruments)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            string print = Fingerprint(node);
            if (instrumentPrints.GetValueOrDefault(name) == print) continue;
            if (node.Type == "plugin-instrument" && TurnPlugin(v, name, node, AmpleVersions.Of(parsed), current.ProjectRoot))
            {
                instrumentPrints[name] = print;   // only plugin parameters changed: the running plugin has them
                continue;
            }

            instrumentWanted[name] = new InstrumentDraft(current, v, parsed, node, version, Written: true);
            if (node.Type == "tracker") EndTrackerEdit(name);   // an older one that still walks has no use any more
            if (!instrumentBusy) MakeInstrument();
        }
    }

    /// <summary>The twin of an instrument with new values for a place where it plays: it gets everything the twin that plays there was made with.</summary>
    /// <param name="spec">The templates.</param>
    /// <param name="projectRoot">The project.</param>
    /// <param name="song">The song with the new values.</param>
    /// <param name="node">The instrument with the new values.</param>
    /// <param name="place">The place.</param>
    /// <param name="playing">The twin that plays there.</param>
    /// <param name="measures">The measures of the project.</param>
    /// <returns>The twin, or null when it has none.</returns>
    internal static IStreamingInstrument? Retuned(
        SpecData spec, string projectRoot, AmpleDocument song, BlockNode node, InstrumentInput place, IStreamingInstrument playing, TwinMeasures? measures) =>
        FuseInstruments.Create(
            spec, projectRoot, song, node, place.Notes, place.SampleRate,
            playing is IMeasuredInstrument { Measured.Count: > 0 } had ? TwinMeasures.Holding(had.Measured) : measures, place.Key, place.Cuts, place.Output,
            steered: place.Steered);

    // UI thread: makes the newest draft's twin off the UI thread and hands it to the places the instrument plays; then the next draft
    private void MakeInstrument()
    {
        if (instrumentWanted.Count == 0) return;
        InstrumentDraft want = instrumentWanted.Values.First();
        instrumentWanted.Remove(want.Node.Name);
        instrumentBusy = true;
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        string block = want.Node.Name;
        TrackerRetune? stop = want.Node.Type == "tracker" ? NewestTrackerEdit(block) : null;
        Ample.Audio.Tracker.TrackerLiveRacks? racks = liveRacks?.Racks;
        // fire-and-forget-ok: the ContinueWith below reads every outcome (a failure too) and hands it to the UI thread, which makes the tree again
        _ = Task.Run(() => want.Node.Type == "tracker" ? RetuneTracker(want, stop, racks)
                : !MovesCuts(want.Current.Spec, want.Current.ProjectRoot, want.Song, want.Node, want.Voice) && want.Voice.RetuneInstrument(
                    block, (place, playing) => Retuned(want.Current.Spec, want.Current.ProjectRoot, want.Song, want.Node, place, playing, want.Current.Measures)))
            .ContinueWith(
                t =>
                {
                    bool done = t.Status == TaskStatus.RanToCompletion && t.Result;
                    string why = t.Exception?.InnerException?.Message ?? "its twin cannot take these values while it plays";
                    ui.BeginInvoke(() =>
                    {
                        instrumentBusy = false;
                        bool same = want.Version == version && ReferenceEquals(voice, want.Voice);
                        if (same && done)
                        {
                            instrumentPrints[block] = Fingerprint(want.Node);
                            TrackerRetuned(want, stop);
                            if (want.Node.Type is "gm" or "midi" or "midi-render")
                            {
                                Log("info", $"{block}: new values play; level auto keeps the level measured before until Listen again", block);
                            }
                        }
                        else if (same && stop is not null && TrackerKeeps(want, stop))
                        {
                            // the music cannot be read, or a newer edit is on its way: what plays goes on
                        }
                        else if (same && want.Written)
                        {
                            Relisten($"{block} changed: {why}");   // a written value must be heard: the tree is made again
                        }

                        MakeInstrument();
                    });
                },
                TaskScheduler.Default);
    }
}
