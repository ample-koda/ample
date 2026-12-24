namespace Ample.Serendipity.MidiLive;

/// <summary>The pressure on a note at a place in it.</summary>
/// <param name="Beat">Beats from the start of the note.</param>
/// <param name="Value">The pressure, 0 to 127.</param>
internal readonly record struct TakePress(double Beat, int Value);

/// <summary>A played note, with the timing it was played with.</summary>
/// <param name="Start">The start in beats.</param>
/// <param name="Length">The length in beats.</param>
/// <param name="Pitch">The pitch.</param>
/// <param name="Velocity">The velocity.</param>
/// <param name="Lap">The lap of the loop it was played in, from 0.</param>
/// <param name="Press">The pressure on it, in order; empty when there was none.</param>
internal sealed record TakeNote(double Start, double Length, int Pitch, int Velocity, int Lap, IReadOnlyList<TakePress> Press);

/// <summary>A moment of a controller.</summary>
/// <param name="Beat">The beat.</param>
/// <param name="Value">The value as MIDI has it (the wheel 0 to 16383, the rest 0 to 127).</param>
/// <param name="Lap">The lap of the loop.</param>
internal readonly record struct TakePoint(double Beat, int Value, int Lap);

/// <summary>One controller of a take.</summary>
/// <param name="Number">The controller, or <see cref="Bend"/>.</param>
/// <param name="Initial">The value when the take began.</param>
/// <param name="Points">Its moves, in the order they were made.</param>
internal sealed record TakeLane(int Number, int Initial, IReadOnlyList<TakePoint> Points)
{
    /// <summary>The number of the pitch wheel.</summary>
    public const int Bend = -1;

    /// <summary>The value a controller has when nobody touched it.</summary>
    /// <param name="number">The controller.</param>
    /// <returns>The value, or null for a controller without one.</returns>
    public static int? Rest(int number) => number switch { Bend => 8192, 1 or 64 or 91 or 93 => 0, 7 or 11 => 127, 10 => 64, _ => null };
}

/// <summary>What was played on one target.</summary>
/// <param name="Target">Melody or drums.</param>
/// <param name="Block">The block it was played on, or null for the own sound.</param>
/// <param name="Notes">The notes, by start.</param>
/// <param name="Lanes">The controllers.</param>
internal sealed record TakePart(LiveTarget Target, string? Block, IReadOnlyList<TakeNote> Notes, IReadOnlyList<TakeLane> Lanes)
{
    /// <summary>Gets what sounded from its first note on, or null when nobody said it.</summary>
    public TakenSound? Sound { get; init; }
}

/// <summary>A recording as it was played. Quantize and the choice of bars and layers never change it.</summary>
/// <param name="Parts">What was played, a part per target.</param>
/// <param name="From">The first beat.</param>
/// <param name="To">The beat it ended.</param>
/// <param name="BeatsPerBar">The beats of a bar.</param>
/// <param name="LoopFrom">The start of the loop.</param>
/// <param name="LoopTo">The end of the loop; no loop when it is not after the start.</param>
/// <param name="Laps">The laps that were recorded, at least 1.</param>
/// <param name="InSong">Whether the beats are places in the song; otherwise they count from the first note or the count-in.</param>
internal sealed record Take(
    IReadOnlyList<TakePart> Parts, double From, double To, double BeatsPerBar, double LoopFrom, double LoopTo, int Laps, bool InSong)
{
    /// <summary>Gets when it was recorded, or null for one of before this was kept.</summary>
    public DateTimeOffset? Made { get; init; }

    /// <summary>Gets the knobs that were turned, each with its places (beats of the song, the lap of the loop).</summary>
    public IReadOnlyList<KnobLane> Knobs { get; init; } = [];

    /// <summary>Gets the song it was played in, as it was at the first note, or null for a take of an earlier run.</summary>
    public TakeOrigin? Origin { get; init; }

    /// <summary>Gets a value indicating whether the take went round a loop.</summary>
    public bool Loops => LoopTo > LoopFrom;

    /// <summary>Gets the first bar of the take, from 0.</summary>
    public int FirstBar => (int)Math.Floor((From / BeatsPerBar) + 1e-9);

    /// <summary>Gets how many bars it touches.</summary>
    public int Bars => Math.Max(1, (int)Math.Ceiling((To / BeatsPerBar) - 1e-9) - FirstBar);

    /// <summary>Gets how many notes were played.</summary>
    public int NoteCount => Parts.Sum(p => p.Notes.Count);

    /// <summary>Gets a value indicating whether there is something to keep: notes, or a knob that was turned.</summary>
    public bool HasContent => NoteCount > 0 || Knobs.Count > 0;
}

/// <summary>How the messages of a recording become a take.</summary>
/// <param name="BeatsPerBar">The beats of a bar.</param>
/// <param name="From">The beat it starts at.</param>
/// <param name="InSong">Whether the beats are places in the song.</param>
internal sealed record TakeFrame(double BeatsPerBar, double From, bool InSong)
{
    /// <summary>Gets the start of the loop in beats.</summary>
    public double LoopFrom { get; init; }

    /// <summary>Gets the end of the loop in beats; no loop when it is not after the start.</summary>
    public double LoopTo { get; init; }

    /// <summary>Gets the beat recording begins at, or null.</summary>
    public double? PunchIn { get; init; }

    /// <summary>Gets the beat recording ends at, or null.</summary>
    public double? PunchOut { get; init; }

    /// <summary>Gets the beats the clock had already counted in earlier laps of the loop.</summary>
    public double Earlier { get; init; }

    /// <summary>Gets the ticks between a sound leaving the Studio and being heard: what is played came that much earlier.</summary>
    public long LatencyTicks { get; init; }
}

/// <summary>Turns routed messages into notes and controllers. Pure: the clock and the messages go in, a take comes out.</summary>
internal static class TakeBuilder
{
    /// <summary>A note this many beats before the start (played just ahead of the first beat) still counts, at the start.</summary>
    public const double EarlyBeats = 0.25;

    /// <summary>Makes the take.</summary>
    /// <param name="messages">The messages, also the ones from before the start (they say where the controllers stood).</param>
    /// <param name="clock">Where each moment is.</param>
    /// <param name="frame">The start, the loop, the punch and the latency.</param>
    /// <param name="endTicks">When it stopped.</param>
    /// <returns>The take.</returns>
    public static Take Build(IEnumerable<RoutedMidi> messages, TakeClock clock, TakeFrame frame, long endTicks)
    {
        double end = Math.Max(frame.From, clock.BeatAt(endTicks - frame.LatencyTicks) - frame.Earlier);
        double first = Math.Max(frame.From, frame.PunchIn ?? frame.From);
        double early = frame.PunchIn is { } punch && punch > frame.From ? 0 : EarlyBeats;   // a punch is exact: before it the player plays along
        bool loops = frame.LoopTo > frame.LoopFrom && end > frame.LoopTo;
        List<Part> all = [];
        Dictionary<LiveTarget, Part> now = [];
        foreach (RoutedMidi routed in messages.OrderBy(m => m.Message.Ticks))
        {
            if (routed.Target == LiveTarget.None || routed.Message.Ticks > endTicks) continue;
            double beat = clock.BeatAt(routed.Message.Ticks - frame.LatencyTicks) - frame.Earlier;
            if (!now.TryGetValue(routed.Target, out Part? part)) all.Add(now[routed.Target] = part = new Part(routed.Target));
            if (part.IsAnother(routed))
            {
                all.Add(now[routed.Target] = part = new Part(routed.Target, part));   // another sound: from this note on it is a part of its own
            }

            foreach (Part older in all) if (older.Target == routed.Target && older != part) older.HearLater(routed, beat, first, early);
            part.Hear(routed, beat, first, early);
        }

        List<TakePart> made = [.. all.OrderBy(p => p.Target).Select(p => p.Finish(end, frame, loops)).Where(p => p.Notes.Count > 0 || p.Lanes.Count > 0)];
        int laps = loops ? 1 + (int)Math.Floor(((end - frame.LoopFrom) / (frame.LoopTo - frame.LoopFrom)) - 1e-9) : 1;
        double from = loops ? Math.Min(frame.From, frame.LoopFrom) : frame.From;
        return new Take(made, from, loops ? frame.LoopTo : end, frame.BeatsPerBar, loops ? frame.LoopFrom : 0, loops ? frame.LoopTo : 0, laps, frame.InSong);
    }

    /// <summary>The knobs that were turned during a recording, on the beats of its notes.</summary>
    /// <param name="turned">What the tape heard.</param>
    /// <param name="clock">Where each moment is.</param>
    /// <param name="frame">The start, the loop, the punch and the latency.</param>
    /// <param name="endTicks">When it stopped.</param>
    /// <returns>A lane per knob.</returns>
    public static IReadOnlyList<KnobLane> Knobs(IReadOnlyList<KnobTurn> turned, TakeClock clock, TakeFrame frame, long endTicks)
    {
        // a knob is heard at once: the person hears the song late by the output, as with the notes
        double Beat(long ticks) => clock.BeatAt(ticks - frame.LatencyTicks) - frame.Earlier;
        double end = Math.Max(frame.From, Beat(endTicks)), first = Math.Max(frame.From, frame.PunchIn ?? frame.From);
        bool loops = frame.LoopTo > frame.LoopFrom && end > frame.LoopTo;
        return KnobTakeWriter.Lanes(turned, Beat, first, Math.Min(end, frame.PunchOut ?? end), frame.LoopFrom, loops ? frame.LoopTo : 0);
    }

    // the place in the loop of a beat that grows over the laps
    private static (double Beat, int Lap) Fold(double beat, TakeFrame frame, bool loops)
    {
        if (!loops || beat < frame.LoopTo - 1e-9) return (beat, 0);
        double length = frame.LoopTo - frame.LoopFrom;
        int lap = (int)Math.Floor(((beat - frame.LoopFrom) / length) + 1e-9);
        return (Math.Max(frame.LoopFrom, beat - (lap * length)), lap);
    }

    private sealed class Part(LiveTarget target)
    {
        private readonly List<Open> notes = [];
        private readonly Dictionary<(string Port, int Channel, int Pitch), Open> open = [];
        private readonly Dictionary<(string Port, int Channel), int> channelPressure = [];
        private readonly SortedDictionary<int, Lane> lanes = [];
        private string? block;
        private TakenSound? sound;

        /// <summary>Initializes a new instance of the <see cref="Part"/> class that goes on where another one of its target stands: its wheels and its pressure.</summary>
        /// <param name="target">The target.</param>
        /// <param name="before">The part before it.</param>
        public Part(LiveTarget target, Part before)
            : this(target)
        {
            foreach ((int number, Lane lane) in before.lanes) lanes[number] = new Lane(lane.Points.Count > 0 ? lane.Points[^1].Value : lane.Initial);
            foreach (((string Port, int Channel) key, int value) in before.channelPressure) channelPressure[key] = value;
        }

        public LiveTarget Target => target;

        // a note that is struck with another sound than the notes before it
        public bool IsAnother(RoutedMidi routed) =>
            routed.Message is { Kind: LiveMidiKind.NoteOn, Value: > 0 } && notes.Count > 0 && sound is not null && TakenSound.Of(routed.Sound) is { } next && next.Key != sound.Key;

        // what still belongs to the notes of a part that has ended: their end, their pressure and the pedal that holds them
        public void HearLater(RoutedMidi routed, double beat, double first, double early)
        {
            LiveMidiMessage m = routed.Message;
            if (m is { Kind: LiveMidiKind.NoteOn, Value: > 0 }) Close((m.Port, m.Channel, m.Number), beat);
            else if (m.Kind is LiveMidiKind.NoteOn or LiveMidiKind.NoteOff || open.Count > 0 || (m.Kind == LiveMidiKind.Control && m.Number == MidiDecoder.Sustain)) Hear(routed, beat, first, early);
        }

        private sealed class Open(double start, int pitch, int velocity)
        {
            public double Start { get; } = start;

            public double End { get; set; } = double.PositiveInfinity;

            public int Pitch { get; } = pitch;

            public int Velocity { get; } = velocity;

            public List<TakePress> Key { get; } = [];

            public List<TakePress> Channel { get; } = [];
        }

        private sealed class Lane(int initial)
        {
            public int Initial { get; set; } = initial;

            public List<(double Beat, int Value)> Points { get; } = [];
        }

        public void Hear(RoutedMidi routed, double beat, double first, double early)
        {
            LiveMidiMessage m = routed.Message;
            (string, int, int) key = (m.Port, m.Channel, m.Number);
            switch (m.Kind)
            {
                case LiveMidiKind.NoteOn when m.Value > 0:
                    Close(key, beat);
                    if (beat < first - early) return;
                    beat = Math.Max(beat, first);
                    if (notes.Count == 0) (block, sound) = (routed.Block, TakenSound.Of(routed.Sound));
                    Open note = new(beat, m.Number, Math.Clamp(m.Value, 1, 127));
                    if (channelPressure.TryGetValue((m.Port, m.Channel), out int pressed) && pressed > 0) note.Channel.Add(new TakePress(beat, pressed));
                    notes.Add(note);
                    open[key] = note;
                    break;
                case LiveMidiKind.NoteOn or LiveMidiKind.NoteOff:
                    Close(key, beat);
                    break;
                case LiveMidiKind.PolyPressure:
                    if (open.TryGetValue(key, out Open? held)) held.Key.Add(new TakePress(Math.Max(beat, held.Start), m.Value));
                    break;
                case LiveMidiKind.ChannelPressure:
                    channelPressure[(m.Port, m.Channel)] = m.Value;
                    foreach (KeyValuePair<(string Port, int Channel, int Pitch), Open> n in open)
                    {
                        if (n.Key.Port == m.Port && n.Key.Channel == m.Channel) n.Value.Channel.Add(new TakePress(Math.Max(beat, n.Value.Start), m.Value));
                    }

                    break;
                case LiveMidiKind.Control when Stored(m.Number):
                    Move(m.Number, beat, m.Value, first);
                    break;
                case LiveMidiKind.Bend:
                    Move(TakeLane.Bend, beat, m.Value, first);
                    break;
            }
        }

        public TakePart Finish(double end, TakeFrame frame, bool loops)
        {
            double last = Math.Min(end, frame.PunchOut ?? end);
            List<TakeNote> made = [];
            foreach (Open note in notes.Where(n => n.Start < last))
            {
                // the pressure of the whole channel counts first, as in the import of a MIDI file; the pressure of the key when the channel has none
                List<TakePress> press = note.Channel.Any(p => p.Value > 0) ? note.Channel : note.Key.Any(p => p.Value > 0) ? note.Key : [];
                Split(made, note, Math.Min(note.End, last), press, frame, loops);
            }

            List<TakeLane> kept = [];
            foreach ((int number, Lane lane) in lanes)
            {
                List<TakePoint> points = [];
                foreach ((double beat, int value) in lane.Points.Where(p => p.Beat < last))
                {
                    (double at, int lap) = Fold(beat, frame, loops);
                    points.Add(new TakePoint(at, value, lap));
                }

                // a controller that only stood somewhere counts when it is heard: the wheel, the modulation and the pedal
                bool stood = number is TakeLane.Bend or 1 or 64 && lane.Initial != TakeLane.Rest(number);
                if (points.Count > 0 || stood) kept.Add(new TakeLane(number, lane.Initial, points));
            }

            return new TakePart(target, block, [.. made.OrderBy(n => n.Lap).ThenBy(n => n.Start).ThenBy(n => n.Pitch)], kept) { Sound = sound };
        }

        private void Close((string Port, int Channel, int Pitch) key, double beat)
        {
            if (open.Remove(key, out Open? note)) note.End = Math.Max(beat, note.Start);
        }

        private void Move(int number, double beat, int value, double first)
        {
            if (!lanes.TryGetValue(number, out Lane? lane)) lanes[number] = lane = new Lane(TakeLane.Rest(number) ?? value);
            if (beat <= first) lane.Initial = value;
            else lane.Points.Add((beat, value));
        }

        // a note held over the end of the loop is a note in every lap it sounds in
        private static void Split(List<TakeNote> into, Open note, double end, List<TakePress> press, TakeFrame frame, bool loops)
        {
            double from = note.Start;
            do
            {
                (double start, int lap) = Fold(from, frame, loops);
                double to = loops ? Math.Min(end, from + (frame.LoopTo - start)) : end;
                List<TakePress> own = [];
                foreach (TakePress p in press)
                {
                    if (p.Beat >= to && own.Count > 0) break;
                    if (p.Beat <= from) own.Clear();   // where the pressure stood when this piece began
                    if (p.Beat < to) own.Add(new TakePress(Math.Max(0, p.Beat - from), p.Value));
                }

                into.Add(new TakeNote(start, Math.Max(0.001, to - from), note.Pitch, note.Velocity, lap, own));
                from = to;
            }
            while (from < end - 1e-6);
        }

        // the bank, the parameter numbers and the channel mode messages are settings of a device and no movement
        private static bool Stored(int controller) => controller is not (0 or 32 or 6 or 38 or (>= 96 and <= 101) or >= 120);
    }
}
