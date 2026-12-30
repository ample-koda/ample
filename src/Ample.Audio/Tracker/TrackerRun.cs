using Ample.Audio.Engine;
using Ample.Core.Abstractions;
using Ample.Language;
using Ample.Tracker;

namespace Ample.Audio.Tracker;

/// <summary>A tracker block that is ready to play: its music, its settings, the plan of the core and where it sounds.</summary>
/// <param name="Loaded">The music.</param>
/// <param name="Settings">How it is played.</param>
/// <param name="Plan">The walk of the core through it, with the notes of the notes input.</param>
/// <param name="Places">Where it sounds.</param>
/// <param name="Warnings">What a person should know about this render.</param>
public sealed record TrackerPrepared(TrackerLoaded Loaded, TrackerSettingsResult Settings, TrackerPlan Plan, TrackerPlaces Places, IReadOnlyList<string> Warnings)
{
    /// <summary>Gets the key of the sound: the music and every option of the core.</summary>
    public string Key => TrackerPlanCache.Key(Loaded, Plan.Options) + LaterKey(static o => o);

    /// <summary>
    /// Gets the plan of every placement when the module begins again at each and the song has another tempo there; empty when <see cref="Plan"/> holds for all of them.
    /// Placements that play the same share one plan, and the first is always <see cref="Plan"/>.
    /// </summary>
    public IReadOnlyList<TrackerPlan> Plans { get; init; } = [];

    /// <summary>The plan of a placement.</summary>
    /// <param name="part">Its place in <see cref="TrackerPlaces.Parts"/>.</param>
    /// <returns>The plan.</returns>
    public TrackerPlan PlanOf(int part) => part > 0 && part < Plans.Count ? Plans[part] : Plan;

    /// <summary>The plan that plays at a frame of the block; between two placements that of the one before.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>The plan.</returns>
    public TrackerPlan PlanAt(long frame) => Plans.Count == 0 ? Plan : PlanOf(Places.LastPart(frame));

    /// <summary>What the later placements add to a key: nothing when they play the plan of the first.</summary>
    /// <param name="read">What of the options counts.</param>
    /// <returns>The text.</returns>
    internal string LaterKey(Func<TrackerPlayOptions, TrackerPlayOptions> read) =>
        string.Concat(Plans.Skip(1).Select((p, i) => FormattableString.Invariant($"\n+{i + 2}:{read(p.Options).Identity}")));

    /// <summary>Makes a block ready: the one way for Build, the live twins and Pulse.</summary>
    /// <param name="files">The files of the project.</param>
    /// <param name="block">The block, its controls worked out.</param>
    /// <param name="clock">The clock.</param>
    /// <param name="bars">The bars of a block without a placement.</param>
    /// <param name="notes">The take of the notes input, or null.</param>
    /// <param name="limits">What it may cost.</param>
    /// <param name="token">Ends the work.</param>
    /// <returns>The block, ready.</returns>
    /// <exception cref="AmpleException">What cannot be played: AMP5810 to AMP5813, AMP5816.</exception>
    public static TrackerPrepared Of(BuildFiles files, BlockNode block, BlockClock clock, int bars, byte[]? notes, TrackerLimits limits, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(block);
        ArgumentNullException.ThrowIfNull(clock);
        TrackerPlaces places = TrackerPlaces.Of(block, clock, bars);
        TrackerLoaded loaded = TrackerFiles.Load(files, block, limits, token);
        TrackerSettingsResult settings = TrackerSettings.Read(block, loaded, clock, places.Longest, limits, token);
        settings.ThrowIfWrong();
        List<string> warnings = [.. settings.Warnings.Select(w => $"{w.Message} ({w.Code})")];
        foreach (TrackerMissingSample gone in loaded.Missing)
        {
            if (!settings.SilentWhenMissing)
            {
                throw new AmpleException(AmpleException.RuntimeCodeOr(gone.Code, "AMP5811"),
                    gone.Sentence + " Put the file there, name another folder in samples, or write missing silent.");
            }

            warnings.Add($"{gone.Sentence} It is silent. ({gone.Code})");
        }

        TrackerPlayOptions options = settings.Options;
        if (notes is not null)
        {
            bool played = TrackerFiles.Value(block, "play") != "patterns";
            if (played) options = options with { Notes = TrackerNoteTake.Decode(notes, settings, places, clock, loaded.Module.Profile.Format, warnings) };
        }

        TrackerPlan plan = TrackerPlanCache.Get(loaded, options, limits, token);
        TrackerPlan[] plans = Later(loaded, settings, options, plan, places, clock, limits, token);
        warnings.AddRange(plan.Issues.Where(i => i.Severity != TrackerSeverity.Info).Select(i => $"{i.Message} ({i.Code})"));
        return new TrackerPrepared(loaded, settings with { Options = options }, plan, places, warnings) { Plans = plans };
    }

    // a placement that begins the module again follows the tempos at its own place: a first tempo, a map and notes of its own, so a plan of its own
    private static TrackerPlan[] Later(
        TrackerLoaded loaded, TrackerSettingsResult settings, TrackerPlayOptions first, TrackerPlan plan, TrackerPlaces places, BlockClock clock, TrackerLimits limits, CancellationToken token)
    {
        if (settings.Each.Count == 0 || clock.Song is not { } song) return [];
        Dictionary<string, TrackerPlan> made = new(StringComparer.Ordinal) { [first.Identity] = plan };
        TrackerPlan[] plans = new TrackerPlan[places.Parts.Count];
        plans[0] = plan;
        for (int i = 1; i < plans.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            TrackerPlayOptions own = settings.Each[i] with { Notes = TrackerTempoMap.Moved(first.Notes, song, song.From(song.BarAt(places.Parts[i].Start))) };
            if (!made.TryGetValue(own.Identity, out TrackerPlan? known)) made[own.Identity] = known = TrackerPlanCache.Get(loaded, own, limits, token);
            plans[i] = known;
        }

        return made.Count == 1 ? [] : plans;
    }
}

/// <summary>
/// The values of a block that may change while it plays, read off the audio path: a run takes them at its next frame without work. Two blocks that differ only in them have the
/// same <see cref="Rest"/>. It belongs to one run: a curve remembers where it was read last.
/// </summary>
internal sealed class TrackerValues
{
    private TrackerValues(TrackerPrepared prepared)
    {
        TrackerSettingsResult s = prepared.Settings;
        Prepared = prepared;
        Controls = TrackerControlSet.Of(s.Controls, prepared.Loaded.Module.Channels.Length, s.Clock);
        Gain = s.GainText is { } text ? TrackerCurve.Of(text, s.Clock, TrackerSettings.LeastGain, TrackerSettings.MostGain, s.GainPoints) : TrackerCurve.Fixed(s.Gain);
        Factor = Gain.Moves ? 1 : TrackerControls.Factor(Gain.At(0));
        static TrackerPlayOptions Unmuted(TrackerPlayOptions o) => o with { MutedChannels = [], SoloChannels = [] };
        TrackerPlayOptions same = Unmuted(s.Options);
        string places = string.Join(' ', prepared.Places.Parts.Select(p => FormattableString.Invariant($"{p.Start}-{p.End}"))) + (prepared.Places.Restart ? "r" : string.Empty);
        string plugins = TrackerLiveRack.KeyOf(prepared);
        Rest = TrackerPlanCache.Key(prepared.Loaded, same) + prepared.LaterKey(Unmuted) + "\n" + places + plugins;
        string steered = string.Join('|', s.Controls.Select(c => FormattableString.Invariant($"{c.Channel} {c.What} {c.Value} {c.Text}{c.Points}")));
        Key = FormattableString.Invariant($"{prepared.Key}\n{places}\n{s.Gain} {s.GainText}{s.GainPoints}\n{steered}\n{s.Clock}{plugins}");
    }

    /// <summary>Gets the block.</summary>
    public TrackerPrepared Prepared { get; }

    /// <summary>Gets the values of <c>pitch</c> and the <c>channel</c> sections.</summary>
    public TrackerControlSet Controls { get; }

    /// <summary>Gets the gain of the block.</summary>
    public TrackerCurve Gain { get; }

    /// <summary>Gets the gain as a factor when it does not move, else 1.</summary>
    public double Factor { get; }

    /// <summary>Gets everything that decides a sample of the block: two blocks with the same key are the same sound.</summary>
    public string Key { get; }

    /// <summary>Gets everything that these values are not: the music, the options but mute and solo, and the places.</summary>
    public string Rest { get; }

    /// <summary>Reads the values of a block.</summary>
    /// <param name="prepared">The block.</param>
    /// <returns>The values.</returns>
    public static TrackerValues Of(TrackerPrepared prepared)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        return new TrackerValues(prepared);
    }

    /// <summary>Whether a channel is heard: not muted, and among the solo channels when there are any.</summary>
    /// <param name="channel">The channel from 1.</param>
    /// <returns>True when it is silent.</returns>
    public bool Silent(int channel)
    {
        TrackerPlayOptions o = Prepared.Settings.Options;
        return Bit(o.MutedChannels, channel) || (Any(o.SoloChannels) && !Bit(o.SoloChannels, channel));
    }

    private static bool Bit(ulong[] set, int channel) => (channel - 1) / 64 < set.Length && (set[(channel - 1) / 64] >> ((channel - 1) % 64) & 1) != 0;

    private static bool Any(ulong[] set)
    {
        foreach (ulong word in set)
        {
            if (word != 0) return true;
        }

        return false;
    }
}

/// <summary>
/// One tracker block that plays: Build, the live twins, Pulse and the commands all go through it, so all of them give the same samples. It places the module on the block's
/// own time (<see cref="TrackerPlaces"/>), applies the gain of the block per frame to the mix and to every lane, and takes a cut short over <see cref="CutFrames"/> frames.
/// It belongs to one thread at a time; <see cref="Render"/> allocates nothing. The browser twin is <c>web/lib/tracker-host/run.mjs</c>.
/// </summary>
public sealed class TrackerRun
{
    /// <summary>Goes up when this class changes a sample; part of a take's identity.</summary>
    public const int Revision = 1;

    /// <summary>The frames over which a sound that is cut goes to nothing.</summary>
    public const int CutFrames = 64;

    /// <summary>The outputs: the mix and eight lanes.</summary>
    public const int Outputs = 1 + TrackerRouting.Lanes;

    private const int Chunk = 1024;
    private const int StateHead = 2;

    private readonly TrackerPlayer[] players;   // one for all placements, or one for each that has a plan of its own (TrackerPrepared.Plans)
    private readonly IReadOnlyList<(long Start, long End)> parts;
    private readonly bool restart;
    private readonly float[] mix = new float[2 * Chunk];
    private readonly float[]?[] lanes = new float[]?[TrackerRouting.Lanes];
    private readonly bool[] whole = new bool[Outputs];
    private readonly TrackerControls controls;
    private readonly int glide;
    private TrackerPlayer player;   // the one that plays now, and its plan
    private TrackerPlan plan;
    private TrackerCurve gain;
    private double fixedGain;
    private TrackerCurve? oldGain;   // a gain that was replaced while it played glides to the new one over glide frames from glideAt
    private double oldFactor = 1;
    private long glideAt = -1;
    private int lastDb = int.MinValue;
    private double lastFactor = 1;

    /// <summary>Makes a run that stands at frame 0.</summary>
    /// <param name="prepared">What it plays.</param>
    /// <param name="plugins">The plugins of the module, or null.</param>
    /// <param name="events">Is told about every row, or null.</param>
    public TrackerRun(TrackerPrepared prepared, ITrackerPlugins? plugins = null, ITrackerEvents? events = null)
    {
        ArgumentNullException.ThrowIfNull(prepared);
        Prepared = prepared;
        TrackerSettingsResult s = prepared.Settings;
        controls = new TrackerControls(s.Controls, prepared.Loaded.Module.Channels.Length, s.Clock);
        gain = GainOf(s);
        fixedGain = gain.Moves ? 1 : TrackerControls.Factor(gain.At(0));
        glide = Math.Max(1, s.Clock.Rate / 100);
        Dictionary<TrackerPlan, TrackerPlayer> made = new(ReferenceEqualityComparer.Instance);
        players = new TrackerPlayer[Math.Max(1, prepared.Plans.Count)];
        for (int i = 0; i < players.Length; i++)
        {
            if (!made.TryGetValue(prepared.PlanOf(i), out TrackerPlayer? known)) made[prepared.PlanOf(i)] = known = new TrackerPlayer(prepared.PlanOf(i), plugins, events, controls);
            players[i] = known;
        }

        player = players[0];
        plan = prepared.Plan;
        parts = prepared.Places.Parts;
        restart = prepared.Places.Restart;
        foreach (int lane in prepared.Settings.Routing.LaneItems.Keys)
        {
            whole[lane] = prepared.Settings.Routing.IsWhole(lane);
            if (!whole[lane]) lanes[lane - 1] = new float[2 * Chunk];
        }
    }

    /// <summary>Gets what it plays.</summary>
    public TrackerPrepared Prepared { get; }

    /// <summary>Gets what is told which plan plays from a placement on, when the placements have several: plugins are told its tempos.</summary>
    internal Action<TrackerPlan>? Turns { get; init; }

    /// <summary>Gets the player of the placement that plays, for the meters and the keys of a live twin.</summary>
    public TrackerPlayer Player => player;

    /// <summary>Gets the frames from the first to the last that sounds.</summary>
    public long LengthFrames => Prepared.Places.Frames;

    /// <summary>Gets the next frame that <see cref="Render"/> gives.</summary>
    public long Position { get; private set; }

    /// <summary>Gets the length of <see cref="SaveState"/>.</summary>
    public int StateWords => StateHead + PlayerAt(Position).StateWords;

    /// <summary>Writes the next frames.</summary>
    /// <param name="outputs">The mix, then lane 1 to 8, interleaved stereo; null for one that is not wanted. A lane the block does not have is silent.</param>
    /// <param name="frames">How many.</param>
    public void Render(ReadOnlySpan<float[]?> outputs, int frames)
    {
        int done = 0;
        while (done < frames)
        {
            int count = Stretch(Math.Min(Chunk, frames - done), out int part);
            if (part >= 0) Play(outputs, done, count, part);
            else Silence(outputs, done, count);
            Position += count;
            done += count;
        }
    }

    /// <summary>Goes to a frame when that needs no walk: the frame it stands on, frame 0, and with <c>placements restart</c> every place where the module begins or is silent.</summary>
    /// <param name="frame">The frame.</param>
    /// <returns>False when a state or <see cref="Advance"/> is needed.</returns>
    public bool SkipTo(long frame)
    {
        if (frame == Position) return true;
        if (frame == 0)
        {
            Begin(restart ? PartAt(0) : -1);
            Position = 0;
            return true;
        }

        if (!restart || frame < 0) return false;
        int part = PartAt(frame);
        if (part >= 0 && parts[part].Start != frame) return false;
        Position = frame;   // Render begins the module at the first frame of a placement
        return true;
    }

    /// <summary>The whole state at <see cref="Position"/>. It allocates: never on the audio thread.</summary>
    /// <returns>The words.</returns>
    public long[] SaveState()
    {
        long[] inner = PlayerAt(Position).SaveState();
        long[] state = new long[StateHead + inner.Length];
        state[0] = Revision;
        state[1] = Position;
        inner.CopyTo(state, StateHead);
        return state;
    }

    /// <summary>Goes to the place of a state of the same music, settings and placements.</summary>
    /// <param name="state">The state.</param>
    /// <exception cref="AmpleException">AMP5801: it is not a state of this block; the run is unchanged.</exception>
    public void RestoreState(long[] state)
    {
        ArgumentNullException.ThrowIfNull(state);
        Check(state);
        PlayerAt(state[1]).RestoreState(state[StateHead..]);
        Stand(state[1]);
    }

    /// <summary>Takes a state of the block as it was before an edit.</summary>
    /// <param name="state">The state.</param>
    /// <param name="from">What the state was made with.</param>
    /// <exception cref="AmpleException">AMP5802: the state lies behind the first difference. AMP5801: it is no state.</exception>
    public void AdoptState(long[] state, TrackerPrepared from)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(from);
        Check(state);
        if (from.Places.Restart != restart || !from.Places.Parts.SequenceEqual(parts)) throw new AmpleException("AMP5802", "The block sounds in other bars than the state it is given.");
        PlayerAt(state[1]).AdoptState(state[StateHead..], from.PlanAt(state[1]));
        Stand(state[1]);
    }

    /// <summary>Plays on without output, exactly.</summary>
    /// <param name="frames">How many frames.</param>
    /// <param name="token">Ends the work; the run then stands somewhere in between.</param>
    public void Advance(long frames, CancellationToken token)
    {
        if (frames <= 0) return;
        long target = Position + frames;
        if (!restart)
        {
            player.Advance(frames, token);
            Position = target;
            return;
        }

        int part = PartAt(target);
        if (part >= 0)
        {
            (long start, _) = parts[part];
            if (Position <= start || PartAt(Position) != part)
            {
                Begin(part);
                Position = start;
            }

            player.Advance(target - Position, token);
        }

        Position = target;
    }

    /// <summary>
    /// Goes to a frame, exactly: from where it stands when that lies before the frame, else from the start of the module. It may take a while; a caller that has a saved state
    /// near the frame restores that first.
    /// </summary>
    /// <param name="frame">The frame.</param>
    /// <param name="token">Ends the work; the run then stands somewhere in between.</param>
    public void WalkTo(long frame, CancellationToken token)
    {
        if (SkipTo(frame)) return;
        if (frame < Position) SkipTo(0);
        Advance(frame - Position, token);
    }

    /// <summary>
    /// Goes on with other values of what may change while it sounds: the gain of the block, its mutes and solos, and values of <c>pitch</c> and the <c>channel</c> sections.
    /// Every value glides over 10 ms. The plan stays the one it has.
    /// </summary>
    /// <param name="next">The block after the change.</param>
    /// <returns>False when the change needs a new player: other music, other options, or another value than the core was told about at the start.</returns>
    public bool TakeValues(TrackerPrepared next) => TakeValues(TrackerValues.Of(next));

    /// <summary>The same with values that were read before; it allocates nothing.</summary>
    /// <param name="next">The values.</param>
    /// <returns>Whether they are taken.</returns>
    internal bool TakeValues(TrackerValues next)
    {
        ArgumentNullException.ThrowIfNull(next);
        if (!controls.TryReplace(next.Controls)) return false;
        oldGain = gain;
        oldFactor = fixedGain;
        glideAt = Position;
        gain = next.Gain;
        fixedGain = next.Factor;
        foreach (TrackerPlayer each in players)
        {
            for (int channel = 1; channel <= next.Controls.Channels; channel++) each.SetMute(channel, next.Silent(channel));
        }

        return true;
    }

    private static TrackerCurve GainOf(TrackerSettingsResult s) =>
        s.GainText is { } text ? TrackerCurve.Of(text, s.Clock, TrackerSettings.LeastGain, TrackerSettings.MostGain, s.GainPoints) : TrackerCurve.Fixed(s.Gain);

    private static void Check(long[] state)
    {
        if (state.Length < StateHead || state[0] != Revision || state[1] < 0) throw new AmpleException("AMP5801", "This is not a state of a tracker block.");
    }

    private void Stand(long position)
    {
        Position = position;
        player = PlayerAt(position);
        plan = Prepared.PlanAt(position);
        int part = restart ? PartAt(position) : -1;
        controls.Offset = part >= 0 ? parts[part].Start : 0;
    }

    // the module at its first frame, at the start of a placement
    private void Begin(int part)
    {
        player = players[part > 0 && part < players.Length ? part : 0];
        plan = Prepared.PlanOf(part);
        if (players.Length > 1) Turns?.Invoke(plan);
        player.Restart();
        controls.Offset = part >= 0 && restart ? parts[part].Start : 0;
    }

    private TrackerPlayer PlayerAt(long frame) => players.Length == 1 ? player : players[Prepared.Places.LastPart(frame)];

    private int PartAt(long frame)
    {
        for (int i = 0; i < parts.Count; i++)
        {
            if (frame >= parts[i].Start && frame < parts[i].End) return i;
        }

        return -1;
    }

    // the frames until something changes: a placement begins or ends
    private int Stretch(int most, out int part)
    {
        part = PartAt(Position);
        if (part >= 0) return (int)Math.Min(most, parts[part].End - Position);
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].Start > Position) return (int)Math.Min(most, parts[i].Start - Position);
        }

        return most;
    }

    private void Play(ReadOnlySpan<float[]?> outputs, int at, int count, int part)
    {
        (long start, long end) = parts[part];
        if (restart && Position == start) Begin(part);
        player.Render(mix.AsSpan(0, 2 * count), lanes, count);
        // a module that was still going when its frames were up: the last placement cuts it, however long it is
        bool cut = plan.End == TrackerEnd.LimitReached || end - (restart ? start : 0) < player.LengthFrames;
        bool from = !restart && start > 0;   // the module is in the middle of something where a later placement begins
        if (glideAt >= 0 && (Position < glideAt || Position >= glideAt + glide)) glideAt = -1;
        bool even = !gain.Moves && fixedGain == 1 && glideAt < 0;
        if (outputs.Length > 0 && outputs[0] is { } main) Write(mix, main, at, count);
        for (int o = 1; o < outputs.Length; o++)
        {
            if (outputs[o] is not { } output) continue;
            if (o < whole.Length && whole[o]) Write(mix, output, at, count);
            else if (o <= lanes.Length && lanes[o - 1] is { } lane) Write(lane, output, at, count);
            else Array.Clear(output, 2 * at, 2 * count);
        }

        void Write(float[] source, float[] output, int offset, int length)
        {
            if (even && (!cut || Position + length <= end - CutFrames) && (!from || Position >= start + CutFrames))
            {
                source.AsSpan(0, 2 * length).CopyTo(output.AsSpan(2 * offset));
                return;
            }

            for (int i = 0; i < length; i++)
            {
                long frame = Position + i;
                double factor = gain.Moves ? Moving(gain.At(frame)) : fixedGain;
                if (glideAt >= 0 && frame - glideAt < glide)
                {
                    double was = oldGain!.Moves ? TrackerControls.Factor(oldGain.At(frame)) : oldFactor;
                    factor = was + ((factor - was) * (frame - glideAt) / glide);
                }

                if (cut && end - frame < CutFrames) factor *= (end - frame) / (double)CutFrames;
                if (from && frame - start < CutFrames) factor *= (frame - start) / (double)CutFrames;
                output[2 * (offset + i)] = (float)(source[2 * i] * factor);
                output[(2 * (offset + i)) + 1] = (float)(source[(2 * i) + 1] * factor);
            }
        }
    }

    private void Silence(ReadOnlySpan<float[]?> outputs, int at, int count)
    {
        // the time of the module goes on behind a gap; with restart nothing plays there
        if (!restart) player.Render(mix.AsSpan(0, 2 * count), count);
        foreach (float[]? output in outputs)
        {
            if (output is not null) Array.Clear(output, 2 * at, 2 * count);
        }
    }

    private double Moving(int hundredths)
    {
        if (hundredths != lastDb)
        {
            lastDb = hundredths;
            lastFactor = TrackerControls.Factor(hundredths);
        }

        return lastFactor;
    }
}
