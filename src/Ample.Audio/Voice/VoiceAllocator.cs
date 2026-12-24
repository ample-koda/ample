using Ample.Tracker.Foundations;

namespace Ample.Audio.Voice;

/// <summary>What happens at a frame: a note starts or ends, or the sustain pedal goes down or up.</summary>
public enum VoiceEventKind
{
    /// <summary>A note starts.</summary>
    On,

    /// <summary>A note ends.</summary>
    Off,

    /// <summary>The sustain pedal goes down.</summary>
    PedalDown,

    /// <summary>The sustain pedal goes up.</summary>
    PedalUp,
}

/// <summary>One event for the voices (frame, kind, MIDI note, velocity 1..127).</summary>
/// <param name="Frame">The frame.</param>
/// <param name="Kind">What happens.</param>
/// <param name="Note">The note (0..127), unused for the pedal.</param>
/// <param name="Velocity">The velocity (1..127), unused for an off or the pedal.</param>
/// <param name="Channel">The MIDI channel, read by the rules of <see cref="VoiceSettings.Rules"/> only.</param>
/// <param name="Id">The number of the note, the same for its start and its end, read with those rules only: a note that is struck again ends by itself.</param>
public readonly record struct VoiceEvent(long Frame, VoiceEventKind Kind, int Note = 0, int Velocity = 0, int Channel = 0, int Id = -1);

/// <summary>Voice handling (plan instrument-depth M9).</summary>
/// <param name="Polyphony">Voices that may sound at once, 1..64 (each unison voice of a later stage counts).</param>
/// <param name="Mode">poly, mono or legato.</param>
/// <param name="Priority">mono and legato: which held note sounds: last, highest or lowest.</param>
/// <param name="Steal">poly with every voice busy: oldest, quietest (the lowest velocity, then the oldest) or same (the same note first, then the oldest).</param>
/// <param name="Glide">off, always or legato (only between notes that overlap).</param>
/// <param name="GlideFrames">How long a glide takes, in frames.</param>
/// <param name="GlideCurve">linear (in semitones) or exponential (fast first, then slower).</param>
/// <param name="ReleaseFrames">How long a voice is still busy after its note ended (its release), in frames.</param>
/// <param name="AccentThreshold">The velocity from which a note is accented (TS404/303), 128 for never.</param>
/// <param name="Rules">poly: what a new note does to the notes before it on its channel, or null for nothing.</param>
/// <param name="FadeFrames">How long a fade of those rules takes, in frames.</param>
public sealed record VoiceSettings(
    int Polyphony = 16,
    string Mode = "poly",
    string Priority = "last",
    string Steal = "oldest",
    string Glide = "off",
    long GlideFrames = 0,
    string GlideCurve = "linear",
    long ReleaseFrames = 0,
    int AccentThreshold = 128,
    VoiceRules? Rules = null,
    long FadeFrames = 0)
{
    /// <summary>The modes.</summary>
    public static readonly IReadOnlyList<string> Modes = ["poly", "mono", "legato"];

    /// <summary>The note priorities.</summary>
    public static readonly IReadOnlyList<string> Priorities = ["last", "highest", "lowest"];

    /// <summary>The ways a voice is stolen.</summary>
    public static readonly IReadOnlyList<string> Steals = ["oldest", "quietest", "same"];

    /// <summary>The glide modes.</summary>
    public static readonly IReadOnlyList<string> Glides = ["off", "always", "legato"];

    /// <summary>The glide curves.</summary>
    public static readonly IReadOnlyList<string> GlideCurves = ["linear", "exponential", "smooth"];
}

/// <summary>
/// One stretch of one voice: from <see cref="Start"/> the voice plays <see cref="Note"/>; it was retriggered (its envelopes start again) or not (legato), it may
/// glide from another note, and its gate closes at <see cref="GateOff"/> (long.MaxValue while it is held to the end). A stolen voice ends at <see cref="End"/>.
/// </summary>
/// <param name="Slot">The voice (0..polyphony-1).</param>
/// <param name="Start">The first frame.</param>
/// <param name="End">The frame after the last one this stretch sounds (the next stretch of the slot, or long.MaxValue).</param>
/// <param name="GateOff">The frame the gate closes (the release starts).</param>
/// <param name="Note">The note.</param>
/// <param name="Velocity">The velocity.</param>
/// <param name="Retrigger">Whether the envelopes start again.</param>
/// <param name="GlideFrom">The note it glides from, or -1.</param>
/// <param name="Accent">Whether the note is accented.</param>
/// <param name="GlideStart">The pitch the glide starts from: where the note before it had got to, which is not <paramref name="GlideFrom"/> while that note
/// was still gliding itself (owner 2026-12-01); NaN means <paramref name="GlideFrom"/>.</param>
/// <param name="Source">The number of the note (<see cref="VoiceEvent.Id"/>) with the rules of a new note, or -1.</param>
/// <param name="Cut">A new note cut it at <paramref name="End"/>: it falls silent there at once, whatever voice plays next.</param>
/// <param name="FadeAt">The frame a new note made it fade from, or <see cref="long.MaxValue"/>; it is silent <see cref="VoiceSettings.FadeFrames"/> later.</param>
public sealed record VoiceSegment(
    int Slot, long Start, long End, long GateOff, int Note, int Velocity, bool Retrigger, int GlideFrom, bool Accent, double GlideStart = double.NaN,
    int Source = -1, bool Cut = false, long FadeAt = long.MaxValue);

/// <summary>
/// The one voice allocator of the voice engine (plan instrument-depth M9): poly, mono and legato, note priority, voice stealing, glide, the sustain pedal and accent.
/// Pure and deterministic; JavaScript twin: <c>allocateVoices</c> in web/lib/voice-core.mjs, shared corpus spec-tests/voice-core/cases.json.
/// </summary>
public static class VoiceAllocator
{
    /// <summary>The most voices.</summary>
    public const int MaxPolyphony = 512;

    /// <summary>The voice stretches of a list of events.</summary>
    /// <param name="events">The events (in any order; at one frame an off comes before an on, the pedal before the notes).</param>
    /// <param name="settings">How voices are handled.</param>
    /// <returns>The stretches, in order of start (then slot).</returns>
    public static IReadOnlyList<VoiceSegment> Allocate(IEnumerable<VoiceEvent> events, VoiceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(events);
        ArgumentNullException.ThrowIfNull(settings);
        VoiceEvent[] ordered = [.. events.OrderBy(e => e.Frame).ThenBy(e => Order(e.Kind))];
        return settings.Mode == "poly" ? Poly(ordered, settings) : Mono(ordered, settings);
    }

    private static int Order(VoiceEventKind kind) => kind switch { VoiceEventKind.PedalUp => 0, VoiceEventKind.Off => 1, VoiceEventKind.PedalDown => 2, _ => 3 };

    private static bool Accent(VoiceSettings s, int velocity) => velocity >= s.AccentThreshold;

    private sealed class Open(int slot, long start, int note, int velocity, int index, int channel, int id)
    {
        public int Channel = channel;
        public int Id = id;
        public long Silent = long.MaxValue;   // where a cut or a fade has ended it
        public int Slot = slot;
        public long Start = start;
        public int Note = note;
        public int Velocity = velocity;
        public int Index = index;
        public long GateOff = long.MaxValue;
        public bool Held = true;
    }

    private static List<VoiceSegment> Poly(VoiceEvent[] events, VoiceSettings s)
    {
        int voices = Math.Clamp(s.Polyphony, 1, MaxPolyphony);
        List<VoiceSegment> result = [];
        Open?[] slots = new Open?[voices];
        bool pedal = false;
        int lastNote = -1, lastIndex = -1;
        long lastOff = long.MinValue;
        HashSet<int> sustained = [];

        void Close(Open o, long gateOff)
        {
            o.GateOff = Math.Min(o.GateOff, gateOff);
            o.Held = false;
            result[o.Index] = result[o.Index] with { GateOff = o.GateOff };
        }

        bool Sounds(Open o, long frame) => o.Silent > frame && (o.Held || o.GateOff + s.ReleaseFrames > frame);

        // the rules of a tracker: what a new note does to the notes that started before it on its channel
        void Meet(VoiceEvent e, VoiceRules rules)
        {
            foreach (Open? o in slots)
            {
                if (o is null || o.Channel != e.Channel || o.Start >= e.Frame || !Sounds(o, e.Frame)) continue;
                Suffer(o, e.Frame, rules.OnDuplicate(o.Note, 0, e.Note, 0));
                Suffer(o, e.Frame, rules.OnNewNote());
            }
        }

        void Suffer(Open o, long frame, VoiceFate fate)
        {
            if (o.Silent <= frame) return;   // cut already
            if (fate == VoiceFate.Release)
            {
                Close(o, frame);
            }
            else if (fate == VoiceFate.Cut)
            {
                o.Held = false;   // the gate stays as it is: the sound keeps its level while it falls silent in a moment, also with a release of 0
                o.Silent = frame;
                result[o.Index] = result[o.Index] with { End = frame, Cut = true };
            }
            else if (fate == VoiceFate.Fade && result[o.Index].FadeAt == long.MaxValue)
            {
                o.Silent = frame + s.FadeFrames;
                result[o.Index] = result[o.Index] with { FadeAt = frame };
            }
        }

        foreach (VoiceEvent e in events)
        {
            switch (e.Kind)
            {
                case VoiceEventKind.PedalDown:
                    pedal = true;
                    break;
                case VoiceEventKind.PedalUp:
                    pedal = false;
                    foreach (Open? o in slots)
                    {
                        if (o is not null && o.Held && sustained.Contains(o.Note)) Close(o, e.Frame);
                    }

                    sustained.Clear();
                    break;
                case VoiceEventKind.Off:
                    {
                        Open? o = s.Rules is not null && e.Id >= 0
                            ? slots.FirstOrDefault(x => x is not null && x.Held && x.Id == e.Id)
                            : slots.Where(x => x is not null && x.Held && x.Note == e.Note).OrderBy(x => x!.Start).FirstOrDefault();
                        if (o is null) break;
                        if (pedal) sustained.Add(e.Note);
                        else Close(o, e.Frame);
                        lastOff = e.Frame;
                        break;
                    }

                default:
                    {
                        int slot = -1;
                        bool overlapping = slots.Any(x => x is not null && x.Held && x.Silent > e.Frame) || lastOff == e.Frame;
                        if (s.Rules is { } rules) Meet(e, rules);
                        if (s.Steal == "same")
                        {
                            slot = Array.FindIndex(slots, x => x is not null && x.Note == e.Note && Sounds(x, e.Frame));
                        }

                        if (slot < 0) slot = Array.FindIndex(slots, x => x is null || !Sounds(x, e.Frame));
                        if (slot < 0)
                        {
                            IEnumerable<int> busy = Enumerable.Range(0, voices);
                            slot = s.Steal == "quietest"
                                ? busy.OrderBy(i => slots[i]!.Velocity).ThenBy(i => slots[i]!.Start).ThenBy(i => i).First()
                                : busy.OrderBy(i => slots[i]!.Start).ThenBy(i => i).First();
                        }

                        if (slots[slot] is { } old && old.Silent > e.Frame)
                        {
                            result[old.Index] = result[old.Index] with { End = e.Frame, GateOff = Math.Min(old.GateOff, e.Frame) };
                            sustained.Remove(old.Note);
                        }

                        int glideFrom = s.Glide == "always" && lastNote >= 0 || (s.Glide == "legato" && overlapping && lastNote >= 0) ? lastNote : -1;
                        Open open = new(slot, e.Frame, e.Note, e.Velocity, result.Count, e.Channel, e.Id);
                        slots[slot] = open;
                        // a glide starts from the pitch the last note had reached, which is not its note while its own glide still runs (owner 2026-12-01)
                        double glideStart = glideFrom >= 0 && lastIndex >= 0 ? PitchAt(result[lastIndex], e.Frame, s) : double.NaN;
                        result.Add(new VoiceSegment(
                            slot, e.Frame, long.MaxValue, long.MaxValue, e.Note, e.Velocity, true, glideFrom, Accent(s, e.Velocity), glideStart, s.Rules is null ? -1 : e.Id));
                        lastNote = e.Note;
                        lastIndex = result.Count - 1;
                        break;
                    }
            }
        }

        return [.. result.OrderBy(r => r.Start).ThenBy(r => r.Slot)];
    }

    private static List<VoiceSegment> Mono(VoiceEvent[] events, VoiceSettings s)
    {
        List<VoiceSegment> result = [];
        List<(int Note, int Velocity, long Order)> held = [];
        HashSet<int> sustained = [];
        bool pedal = false;
        long order = 0;
        int current = -1;
        bool legato = s.Mode == "legato";

        (int Note, int Velocity)? Pick()
        {
            if (held.Count == 0) return null;
            (int Note, int Velocity, long Order) p = s.Priority switch
            {
                "highest" => held.OrderByDescending(h => h.Note).ThenByDescending(h => h.Order).First(),
                "lowest" => held.OrderBy(h => h.Note).ThenByDescending(h => h.Order).First(),
                _ => held.OrderByDescending(h => h.Order).First(),
            };
            return (p.Note, p.Velocity);
        }

        void Switch(long frame, int note, int velocity, bool wasSounding)
        {
            if (current >= 0)
            {
                VoiceSegment last = result[current];
                result[current] = last with { End = frame, GateOff = Math.Min(last.GateOff, frame) };
            }

            bool retrigger = !(legato && wasSounding);
            int glideFrom = current >= 0 && (s.Glide == "always" || (s.Glide == "legato" && wasSounding)) ? result[current].Note : -1;
            double glideStart = glideFrom >= 0 ? PitchAt(result[current], frame, s) : double.NaN;   // where the glide before it had got to
            result.Add(new VoiceSegment(0, frame, long.MaxValue, long.MaxValue, note, velocity, retrigger, glideFrom, Accent(s, velocity), glideStart));
            current = result.Count - 1;
        }

        foreach (VoiceEvent e in events)
        {
            switch (e.Kind)
            {
                case VoiceEventKind.PedalDown:
                    pedal = true;
                    break;
                case VoiceEventKind.PedalUp:
                    pedal = false;
                    held.RemoveAll(h => sustained.Contains(h.Note));
                    sustained.Clear();
                    Release(e.Frame);
                    break;
                case VoiceEventKind.Off:
                    if (!held.Any(h => h.Note == e.Note)) break;
                    if (pedal)
                    {
                        sustained.Add(e.Note);
                        break;
                    }

                    held.RemoveAll(h => h.Note == e.Note);
                    Release(e.Frame);
                    break;
                default:
                    {
                        bool sounding = held.Count > 0;
                        held.RemoveAll(h => h.Note == e.Note);
                        sustained.Remove(e.Note);
                        held.Add((e.Note, e.Velocity, order++));
                        (int Note, int Velocity) pick = Pick()!.Value;
                        if (current < 0 || result[current].Note != pick.Note || !sounding) Switch(e.Frame, pick.Note, pick.Velocity, sounding);
                        break;
                    }
            }
        }

        return result;

        void Release(long frame)
        {
            if (current < 0) return;
            if (Pick() is { } next)
            {
                if (next.Note != result[current].Note) Switch(frame, next.Note, next.Velocity, true);
                return;
            }

            VoiceSegment last = result[current];
            if (last.GateOff == long.MaxValue) result[current] = last with { GateOff = frame };
        }
    }

    /// <summary>The pitch of a stretch at a frame, in semitones (a MIDI note number with a fraction): the note, or a glide from the note before towards it.</summary>
    /// <param name="segment">The stretch.</param>
    /// <param name="frame">The frame.</param>
    /// <param name="settings">The settings (glide time and curve).</param>
    /// <returns>The pitch.</returns>
    public static double PitchAt(VoiceSegment segment, long frame, VoiceSettings settings)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(settings);
        if (segment.GlideFrom < 0 || settings.GlideFrames <= 0 || frame >= segment.Start + settings.GlideFrames) return segment.Note;
        double t = Math.Max(0, frame - segment.Start) / (double)settings.GlideFrames;
        // exponential: fast first, then slower (analog); smooth: an S-curve, gentle at both ends; 0 at the start, 1 at the end
        double shape = settings.GlideCurve switch
        {
            "exponential" => (1 - Engine.EngineMath.Exp(-5 * t)) / (1 - Engine.EngineMath.Exp(-5)),
            "smooth" => t * t * (3 - (2 * t)),
            _ => t,
        };
        double from = double.IsNaN(segment.GlideStart) ? segment.GlideFrom : segment.GlideStart;
        return from + ((segment.Note - from) * shape);
    }
}
