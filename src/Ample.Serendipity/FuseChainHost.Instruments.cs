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
    private InstrumentDraft? instrumentMaking;   // the one whose twin is made now
    private readonly Dictionary<string, BlockNode> instrumentDragged = new(StringComparer.Ordinal);   // what a drag made heard and no text has yet
    private readonly Dictionary<string, BlockNode> pluginHeard = new(StringComparer.Ordinal);   // per plugin-instrument that plays live, the block its running plugin has the values of

    private sealed record InstrumentDraft(IFuseProject Current, FuseChainVoice Voice, AmpleDocument Song, BlockNode Node, long Version, bool Written);

    // a new tree: which instruments play live, and the values they play
    private void KnowInstruments(FuseChainVoice made, AmpleDocument parsed)
    {
        liveInstruments = made.LiveInstruments();
        instrumentPrints.Clear();
        instrumentDragged.Clear();
        pluginHeard.Clear();
        TrackerPlays = false;
        nearInstruments = [];
        Know(liveInstruments, made, parsed);
    }

    private volatile bool cameInLate;   // a branch came in after its tree was made (Pulse): it may hold an instrument that the tree did not have then

    // UI thread: an instrument whose notes were not there when the tree was made, or that was not made in time, plays live since it came in. Without this its knobs were
    // not heard and every edit of it made the tree again. The tree that plays is asked, so nothing is learnt of one that was let go. Its text is the one the tree was
    // made from: an edit of it before now made the tree again (UpstreamPrint has all its values, those in sections too)
    private void KnowLate(IFuseProject current, FuseChainVoice v)
    {
        if (!cameInLate || plan is not { } plays) return;
        HashSet<string> late = v.LiveInstruments();
        late.ExceptWith(liveInstruments);
        if (late.Count == 0) return;
        AmpleDocument heard = Heard(current);
        liveInstruments = new HashSet<string>(liveInstruments.Concat(late), StringComparer.Ordinal);
        Know(late, v, heard);
        upstream = UpstreamPrint(heard, plays, liveInstruments);
        if (late.Overlaps(nearInstruments)) PublishStates(plays, heard);
    }

    private void Know(HashSet<string> names, FuseChainVoice made, AmpleDocument parsed)
    {
        string[] near = [.. made.NearInstruments().Where(names.Contains)];
        nearInstruments = [.. nearInstruments, .. near];
        foreach (string name in near) Log("warning", $"{name}: {Ample.Audio.Tracker.TrackerLive.ApproximateNote}", name);
        foreach (string name in names)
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
        cameInLate = false;
        liveInstruments = new HashSet<string>(StringComparer.Ordinal);
        instrumentPrints.Clear();
        instrumentDragged.Clear();
        instrumentWanted.Clear();
        TrackerPlays = false;
        nearInstruments = [];
        EndTrackerEdits();
    }

    /// <summary>
    /// The block with some of its values replaced, as the text would have them once written (plan/pulse-live P2): a value that is written is replaced, one that is not
    /// is added, <c>default</c> takes the line away (the template's value plays). An option inside a section (a dotted path) is placed in a copy of the sections
    /// (<see cref="SectionDrafts.With"/>). Null when a flat value is not a parameter the block's template has, or a dotted one names a section the song does not
    /// write: such a knob is heard once it is written. The song was carried to the current version already, so the older words and names the new values need are
    /// added (<see cref="SoundWords.With"/>): the block sounds as it does once the value is written.
    /// </summary>
    /// <param name="song">The song as it is heard.</param>
    /// <param name="node">The block as the song has it.</param>
    /// <param name="template">Its template.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <returns>The copy, or null.</returns>
    internal static BlockNode? Drafted(
        AmpleDocument song, BlockNode node, TemplateSpec template, IReadOnlyList<(string Name, string Value)> values, bool plugin = false)
    {
        ArgumentNullException.ThrowIfNull(song);
        ArgumentNullException.ThrowIfNull(node);
        ArgumentNullException.ThrowIfNull(template);
        ArgumentNullException.ThrowIfNull(values);
        // the version of the text: Of(song) is the current one once it was carried
        return SoundWords.With(node, AmpleVersions.Of(song.Project), b => Replaced(b, template, values, plugin));
    }

    private static BlockNode? Replaced(BlockNode node, TemplateSpec template, IReadOnlyList<(string Name, string Value)> values, bool plugin)
    {
        // a value that cannot be placed is left out, never the others with it; nothing left is nothing to draft
        (string Name, string Value)[] placed = [.. values.Where(v => SectionDrafts.IsSection(v.Name) ? Placeable(node, template, v.Name, v.Value)
            : plugin || template.Parameters.ContainsKey(v.Name) || node.Parameters.Any(p => p.Name == v.Name))];
        if (placed.Length == 0 && values.Count > 0) return null;
        values = placed;
        List<SectionNode> sections = node.Sections;
        if (values.Any(v => SectionDrafts.IsSection(v.Name)))
        {
            if (SectionDrafts.With(WithAdded(node, template, values), values) is not { } drafted) return null;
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

    /// <summary>The values of a live effect while some are tried, with the older words they need (<see cref="Drafted"/>).</summary>
    /// <param name="song">The song as it is heard.</param>
    /// <param name="node">The block as the song has it.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="values">The parameters and their values.</param>
    /// <returns>The reader.</returns>
    internal static Func<string, string> TriedValues(AmpleDocument song, BlockNode node, SpecData spec, IReadOnlyList<(string Name, string Value)> values)
    {
        ArgumentNullException.ThrowIfNull(spec);
        BlockNode? tried = spec.Templates.TryGetValue(node.Type, out TemplateSpec? template) ? Drafted(song, node, template, values) : null;
        IEnumerable<(string, string)> words = tried?.Parameters
            .Where(p => SoundWords.IsLine(node.Type, p.Name) && !node.Parameters.Contains(p))
            .Select(p => (p.Name, p.Value)) ?? [];
        return FuseParameters.Of(node, spec, [.. values, .. words], AmpleVersions.Of(song));
    }

    // a section the song writes, or one a write of the value would add (Edits.SetParameter)
    private static bool Placeable(BlockNode node, TemplateSpec template, string name, string value)
    {
        int dot = name.LastIndexOf('.');
        if (dot <= 0 || dot == name.Length - 1) return false;
        if (Sections.Find(node.Sections, name[..dot]) is not null) return true;
        return node.Sections.Count > 0 && !IsDefault(value) && Sections.VersionTakes(node.Version, template.SectionsSince) && Edits.SectionFor(template, name[..dot]) is var (section, _, _)
            && (section.Options is not { Count: > 0 } options || options.Any(o => o.Name == name[(dot + 1)..]));
    }

    // the sections of the block, with an empty one for each that a value asks for and the song does not write yet
    private static List<SectionNode> WithAdded(BlockNode node, TemplateSpec template, IReadOnlyList<(string Name, string Value)> values)
    {
        List<SectionNode> sections = [.. node.Sections];
        foreach (string path in values.Where(v => SectionDrafts.IsSection(v.Name)).Select(v => v.Name[..v.Name.LastIndexOf('.')]))
        {
            if (node.Sections.Count > 0 && Sections.Find(sections, path) is null && Edits.SectionFor(template, path) is var (_, kind, label))
            {
                sections.Add(new SectionNode { Kind = kind, Label = label.Length > 0 ? label : null, Path = path, Line = node.Line });
            }
        }

        return sections;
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
        InstrumentDraft? coming = Coming(block);
        if (node.Type == "plugin-instrument" && (coming?.Node ?? pluginHeard.GetValueOrDefault(block)) is { } playing)
        {
            // the values are plugin lines, which the template does not list: they are laid over the block the running plugin has the values of, or the one
            // that is made now and takes its place
            BlockNode? turned = Drafted(song, playing, template, values, plugin: true);
            if (turned is not null && coming is not null)
            {
                Want(new InstrumentDraft(current, v, song, turned, version, Written: false));
                return true;
            }

            if (turned is not null && TurnPlugin(v, block, turned, AmpleVersions.Of(song), current.ProjectRoot))
            {
                instrumentPrints[block] = Fingerprint(turned);
                instrumentDragged[block] = turned;
                return true;
            }
        }

        if (Drafted(song, node, template, values) is not { } drafted) return false;
        Want(new InstrumentDraft(current, v, song, drafted, version, Written: false));
        return true;
    }

    // the values an instrument will play soon: wanted, or being made now
    private InstrumentDraft? Coming(string block) => instrumentWanted.GetValueOrDefault(block)
        ?? (instrumentMaking is { } making && making.Node.Name == block && making.Version == version ? making : null);

    /// <summary>How an instrument gets the values of the text.</summary>
    internal enum InstrumentTurn
    {
        /// <summary>It plays them, or will soon.</summary>
        Nothing,

        /// <summary>The one that plays may take them itself (a plugin); else as <see cref="Again"/>.</summary>
        Running,

        /// <summary>It is made again: what plays now is about to be replaced, so a value given to it would be lost.</summary>
        Again,
    }

    /// <summary>How an instrument gets the values of the text, by what it plays and what is on its way.</summary>
    /// <param name="text">The print of the values in the text.</param>
    /// <param name="plays">The print of the values it plays, or null.</param>
    /// <param name="coming">The print of the values that are on their way, with whether they were written; null when none are.</param>
    /// <returns>How.</returns>
    internal static InstrumentTurn HowToTurn(string text, string? plays, (string Print, bool Written)? coming)
    {
        if (coming is not { } next) return plays == text ? InstrumentTurn.Nothing : InstrumentTurn.Running;
        return next.Written && next.Print == text ? InstrumentTurn.Nothing : InstrumentTurn.Again;
    }

    // UI thread: an edit was read; a live instrument whose values changed takes them while it plays (one that heard them while dragged has nothing to do)
    private void TurnInstruments(IFuseProject current, FuseChainVoice v, AmpleDocument parsed)
    {
        foreach (string name in liveInstruments)
        {
            if (parsed.Blocks.FirstOrDefault(b => b.Name == name) is not { } node) continue;
            string print = Fingerprint(node);
            // what it plays, or will play soon: an edit that is taken back while its twin is made is an edit too, or that twin would stay
            InstrumentDraft? coming = Coming(name);
            InstrumentTurn how = HowToTurn(print, instrumentPrints.GetValueOrDefault(name), coming is null ? null : (Fingerprint(coming.Node), coming.Written));
            bool plugin = how == InstrumentTurn.Running && node.Type == "plugin-instrument"
                && TurnPlugin(v, name, node, AmpleVersions.Of(parsed), current.ProjectRoot);
            if (plugin) instrumentPrints[name] = print;   // only plugin parameters changed: the running plugin has them
            if (plugin || how == InstrumentTurn.Nothing)
            {
                instrumentDragged.Remove(name);   // the text has it now
                continue;
            }

            Want(current, v, parsed, node);
        }
    }

    private void Want(IFuseProject current, FuseChainVoice v, AmpleDocument parsed, BlockNode node)
    {
        if (node.Type == "tracker") EndTrackerEdit(node.Name);   // an older one that still walks has no use any more
        Want(new InstrumentDraft(current, v, parsed, node, version, Written: true));
    }

    private void Want(InstrumentDraft draft)
    {
        instrumentWanted[draft.Node.Name] = draft;
        if (!instrumentBusy) MakeInstrument();
    }

    // new notes were taken by twins with the values of the text they were edited in: these are what plays now, so an instrument whose values are others by now
    // (written, dragged, or on their way) gets those again
    private void TurnAfterNotes(IFuseProject current, FuseChainVoice v, FusePlan plays, AmpleDocument edited, IReadOnlyCollection<string> clips)
    {
        AmpleDocument now = lastRead?.Doc ?? edited;
        foreach (string name in ReadersOf(plays).Where(r => clips.Contains(r.Notes.Block)).Select(r => r.Instrument).Distinct())
        {
            if (now.Blocks.FirstOrDefault(b => b.Name == name) is not { } node || edited.Blocks.FirstOrDefault(b => b.Name == name) is not { } had) continue;
            instrumentPrints[name] = Fingerprint(had);
            if (had.Type == "plugin-instrument") pluginHeard[name] = had;
            if (instrumentWanted.ContainsKey(name)) continue;
            // the one that is made now may have landed before the notes did
            if (Coming(name) is { } coming) Want(coming);
            else if (instrumentDragged.TryGetValue(name, out BlockNode? turned)) Want(new InstrumentDraft(current, v, now, turned, version, Written: false));
            else if (Fingerprint(node) != Fingerprint(had)) Want(current, v, now, node);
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

    /// <summary>Gets or sets what runs between making a twin and handing it over, on that thread, with whether it was made for new notes (a test holds it there).</summary>
    internal static Action<bool>? TwinGate { get; set; }

    // UI thread: makes the newest draft's twin off the UI thread and hands it to the places the instrument plays; then the next draft
    private void MakeInstrument()
    {
        if (instrumentWanted.Count == 0) return;
        InstrumentDraft want = instrumentWanted.Values.First();
        instrumentWanted.Remove(want.Node.Name);
        (instrumentBusy, instrumentMaking) = (true, want);
        System.Windows.Threading.Dispatcher ui = System.Windows.Threading.Dispatcher.CurrentDispatcher;
        string block = want.Node.Name;
        TrackerRetune? stop = want.Node.Type == "tracker" ? NewestTrackerEdit(block) : null;
        Ample.Audio.Tracker.TrackerLiveRacks? racks = liveRacks?.Racks;
        // fire-and-forget-ok: the ContinueWith below reads every outcome (a failure too) and hands it to the UI thread, which makes the tree again
        _ = Task.Run(() =>
            {
                return want.Node.Type == "tracker" ? RetuneTracker(want, stop, racks)
                    : !MovesCuts(want.Current.Spec, want.Current.ProjectRoot, want.Song, want.Node, want.Voice) && want.Voice.RetuneInstrument(
                        block,
                        (place, playing) =>
                        {
                            IStreamingInstrument? twin = Retuned(
                                want.Current.Spec, want.Current.ProjectRoot, want.Song, want.Node, place, playing, want.Current.Measures);
                            TwinGate?.Invoke(false);
                            return twin;
                        });
            })
            .ContinueWith(
                t =>
                {
                    bool done = t.Status == TaskStatus.RanToCompletion && t.Result;
                    string why = t.Exception?.InnerException?.Message ?? "its twin cannot take these values while it plays";
                    ui.BeginInvoke(() =>
                    {
                        (instrumentBusy, instrumentMaking) = (false, null);
                        bool same = want.Version == version && ReferenceEquals(voice, want.Voice);
                        if (same && done)
                        {
                            instrumentPrints[block] = Fingerprint(want.Node);
                            if (want.Node.Type == "plugin-instrument") pluginHeard[block] = want.Node;
                            if (want.Written) instrumentDragged.Remove(block);
                            else instrumentDragged[block] = want.Node;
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
