using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Ample.Audio.Streaming;
using Ample.Language;

namespace Ample.Serendipity.MidiLive;

/// <summary>What the clips of a song play that are not written out as notes.</summary>
/// <param name="Notes">The notes by clip, as the text of a notes line.</param>
/// <param name="Errors">The clips whose notes have an error: the message and its line in the song (from 1).</param>
public sealed record MadeNotes(IReadOnlyDictionary<string, string> Notes, IReadOnlyDictionary<string, (string Message, int Line)> Errors)
{
    /// <summary>Gets what is known before anything was worked out.</summary>
    public static MadeNotes None { get; } = new(new Dictionary<string, string>(), new Dictionary<string, (string Message, int Line)>());
}

/// <summary>Why a clip that is sent has no notes.</summary>
/// <param name="Text">Which clip and what is wrong.</param>
/// <param name="Line">The line of the song to go to, or null.</param>
/// <param name="IsError">Whether something is wrong; false for a clip that is empty.</param>
public sealed record ClipProblem(string Text, int? Line, bool IsError);

/// <summary>The notes of a clip in the beats of the song, for a synth outside the Studio. Pure.</summary>
public static class ClipOutNotes
{
    /// <summary>The most notes of a clip that are sent.</summary>
    public const int Most = 20_000;

    /// <summary>
    /// Works out the clips whose text is not what they play: a pipeline, and notes with a loop. The same evaluation as the build, Fuse and the piano roll.
    /// </summary>
    /// <param name="text">The song.</param>
    /// <param name="spec">The templates.</param>
    /// <param name="options">The options of the project (its files and capabilities).</param>
    /// <returns>The notes by clip, and the first error of each clip that has one.</returns>
    public static MadeNotes Evaluate(string text, SpecData spec, ParseOptions options)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(options);
        AmpleDocument doc = Parser.Parse(text.Replace("\r\n", "\n", StringComparison.Ordinal), spec, options);
        // song-clock-ok: the first tempo is what NoteFlow asks for
        string tempo = (doc.Project?.Tempo ?? 120).ToString(CultureInfo.InvariantCulture);
        IReadOnlyDictionary<string, FlowEntry> flow = NoteFlow.Analyze(
            doc.Blocks, tempo, options.NoteLimit, options.ReadFile, null, null, options.MidiSource, doc.Project?.MasterSeed ?? 0, default,
            doc.HelperTable, LangLimits.From(doc.Settings), null, doc.CapabilityPolicy,
            beatsPerBar: doc.Project?.BeatsPerBar ?? 4.0,   // song-clock-ok: the first meter, as the parser gives it; the bars of each clip are below
            version: AmpleVersions.Of(doc), bars: b => ClipBars.Of(doc.Project, b));
        Dictionary<string, string> made = new(StringComparer.Ordinal);
        Dictionary<string, (string Message, int Line)> errors = new(StringComparer.Ordinal);
        foreach ((string clip, FlowEntry entry) in flow)
        {
            if (entry.Result.Errors.MinBy(i => i.Start) is { } first)
            {
                string value = entry.Parameter.Value;
                int down = value.AsSpan(0, Math.Clamp(first.Start, 0, value.Length)).Count('\n');
                errors[clip] = (first.Message.TrimEnd('.'), entry.Parameter.Line + down + 1);   // the model counts lines from 0
            }

            if ((entry.IsExpression || entry.Unlooped is not null) && entry.Result is { Value: not null, Notes: { } notes }) made[clip] = notes;
        }

        return new MadeNotes(made, errors);
    }

    /// <summary>Why a clip that is sent has no notes: which clip, what is wrong and where.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="clip">The name of the clip.</param>
    /// <param name="made">What <see cref="Evaluate"/> gave, or null when it was not asked yet.</param>
    /// <returns>The problem, or null when the clip has notes.</returns>
    public static ClipProblem? WhySilent(AmpleDocument? doc, string clip, MadeNotes? made)
    {
        BlockNode? block = doc?.Blocks.FirstOrDefault(b => b.Name == clip && b.Type == "midi-clip" && !b.Skipped);
        if (block is null) return new ClipProblem($"\"{clip}\" is not in this song.", null, true);
        if (made?.Errors.TryGetValue(clip, out (string Message, int Line) error) == true)
        {
            string text = string.Create(CultureInfo.InvariantCulture, $"\"{clip}\" is not sent: its notes have an error. {error.Message} (line {error.Line}).");
            return new ClipProblem(text, error.Line, true);
        }

        if (Of(doc, clip, made?.Notes).Notes.Count > 0) return null;
        Parameter? written = block.Parameters.LastOrDefault(p => p.Name == "notes");
        bool waits = written is not null && NotePipeline.IsExpression(written.Value) && made?.Notes.ContainsKey(clip) != true;
        return waits ? new ClipProblem($"The notes of \"{clip}\" are not worked out yet.", null, false) : new ClipProblem($"\"{clip}\" has no notes.", block.Line + 1, false);
    }

    /// <summary>The notes a midi-clip plays, where it is placed: written notes, a melody or chords as the build writes them out, and what a pipeline makes.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="clip">The name of the clip.</param>
    /// <param name="made">What the pipelines of the song make (<see cref="Evaluate"/>), or null.</param>
    /// <returns>The notes in order, or a line that says why there are none.</returns>
    public static (IReadOnlyList<SungNote> Notes, string? Why) Of(AmpleDocument? doc, string clip, IReadOnlyDictionary<string, string>? made = null)
    {
        if (doc?.Blocks.FirstOrDefault(b => b.Name == clip && b.Type == "midi-clip" && !b.Skipped) is not { } block) return ([], "The clip is not in the song.");
        ClipBars bars = ClipBars.Of(doc.Project, block);   // from the bar where the clip starts
        string? written = block.Parameters.LastOrDefault(p => p.Name == "notes")?.Value;
        int ppq = StructuredMidiNotes.MicrobeatsPerBeat;
        string text;
        bool worked = false;
        if (made?.GetValueOrDefault(clip) is { } evaluated)
        {
            text = evaluated;
            worked = true;
        }
        else if (written is not null && NotePipeline.IsExpression(written))
        {
            return ([], "The notes of the clip have an error.");
        }
        else
        {
            text = ClipWindow.Seen(doc.Project, block) ?? NoteFlow.ShorthandOf(block, AmpleVersions.Of(doc), bars)?.Text ?? string.Empty;
            string scale = block.Parameters.LastOrDefault(p => p.Name == "ppq")?.Value.Trim() ?? string.Empty;
            if (written is not null && int.TryParse(scale, NumberStyles.None, CultureInfo.InvariantCulture, out int ticks) && ticks > 0) ppq = ticks;
        }

        List<(double At, double Length, int Pitch, int Velocity)> own = Joined(text.Trim().Trim('"'), ppq, bars);
        // a list as it is written begins again at every clip with `placements restart`; what was worked out (made, a melody, chords) has that in it
        List<SungNote> notes = Placed(doc, block, own, written is not null && !worked && ClipPlaces.Restarts(block));
        return (notes, notes.Count == 0 ? "The clip has no notes." : null);
    }

    /// <summary>Puts the notes of a clip where its clips are in the song: they go on in the next clip, as in the build, or begin again there.</summary>
    /// <param name="doc">The song.</param>
    /// <param name="block">The midi-clip.</param>
    /// <param name="own">Its notes, in beats from its first clip.</param>
    /// <param name="again">Whether every clip begins with the first note.</param>
    /// <returns>The notes in beats of the song, in order; at most <see cref="Most"/>.</returns>
    internal static List<SungNote> Placed(AmpleDocument doc, BlockNode block, List<(double At, double Length, int Pitch, int Velocity)> own, bool again)
    {
        List<SungNote> notes = [];
        foreach ((double origin, double start, double end) in Windows(doc, block, again))
        {
            foreach ((double at, double length, int pitch, int velocity) in own)
            {
                double from = origin + at;
                if (from < start - 1e-9 || from >= end || notes.Count >= Most) continue;
                notes.Add(new SungNote(from, Math.Min(end, from + length), pitch, velocity));
            }
        }

        notes.Sort((a, b) => a.From.CompareTo(b.From));
        return notes;
    }

    // where the notes of a clip count from and the time in which they are sent, in beats of the song: every clip of its own, or the clips with the bars between them when they sound (GapNotes)
    private static List<(double Origin, double Start, double End)> Windows(AmpleDocument doc, BlockNode block, bool again)
    {
        double At(int bar) => SongPlaces.QuartersAt(doc.Project, bar);
        if (block.Parts.Count == 0) return [(At(1), At(1), At(10_000))];
        List<Part> parts = [.. block.Parts.OrderBy(p => p.At)];
        if (again) return [.. parts.Select(p => (At(p.At), At(p.At), At(p.At + p.Length)))];
        double origin = At(parts[0].At);
        if (!GapNotes.SilencesIn(block, AmpleVersions.Of(doc))) return [(origin, origin, At(parts.Max(p => p.At + p.Length)))];
        List<(double Origin, double Start, double End)> made = [];
        foreach (Part part in parts)
        {
            // a clip right behind another: a note goes on over the edge
            if (made.Count > 0 && At(part.At) <= made[^1].End) made[^1] = made[^1] with { End = Math.Max(made[^1].End, At(part.At + part.Length)) };
            else made.Add((origin, At(part.At), At(part.At + part.Length)));
        }

        return made;
    }

    // the notes of a text in beats; the pieces of a note that was cut at the bar lines are one note again, so a synth does not strike it at every bar
    private static List<(double At, double Length, int Pitch, int Velocity)> Joined(string text, int ppq, ClipBars bars)
    {
        double StartOf(int bar) => bars.Start(Math.Max(1, bar)) / (double)StructuredMidiNotes.MicrobeatsPerBeat;
        List<(double At, double Length, int Pitch, int Velocity)> notes = [];
        if (!StructuredMidiNotes.TryParse(text, ppq, out IReadOnlyList<StructuredMidiNote> read, bars))
        {
            // a text the build refuses (a note over a bar line, a note while it is typed): what can be read of it, as the llama reads it
            if (ppq != StructuredMidiNotes.MicrobeatsPerBeat) return [];
            foreach ((int bar, double beat, double length, int pitch, int velocity) in SequenceReads.NotesOf(text))
            {
                if (length > 0 && pitch is >= 0 and <= 127 && velocity > 0) notes.Add((StartOf(bar) + beat, length, pitch, Math.Min(velocity, 127)));
            }

            return notes;
        }

        Dictionary<(int Tie, int Channel, int Pitch), int> tied = [];
        foreach (StructuredMidiNote n in read.OrderBy(n => n.Bar).ThenBy(n => n.BeatTicks))
        {
            double at = StartOf(n.Bar) + (n.BeatTicks / (double)n.TicksPerQuarter), length = n.LengthTicks / (double)n.TicksPerQuarter;
            if (length <= 0) continue;
            (int, int, int) key = (n.TieId, n.Channel, n.Pitch);
            if (n.TieId >= 0 && tied.TryGetValue(key, out int first) && Math.Abs(notes[first].At + notes[first].Length - at) < 1e-6)
            {
                notes[first] = notes[first] with { Length = notes[first].Length + length };
                continue;
            }

            if (n.TieId >= 0) tied[key] = notes.Count;
            notes.Add((at, length, n.Pitch, n.Velocity));
        }

        return notes;
    }
}

/// <summary>The notes of one clip to one channel of a port. Pure: it is asked with the time and gives the bytes.</summary>
/// <param name="notes">The notes, in order.</param>
/// <param name="channel">The channel, 1 to 16.</param>
/// <param name="send">Gets the bytes of each message.</param>
public sealed class NotesOut(IReadOnlyList<SungNote> notes, int channel, ClockOut.Sender send)
{
    private readonly List<SungNote> sounding = [];
    private bool running;
    private int jump;
    private int next;

    /// <summary>Sends what is due.</summary>
    /// <param name="place">Where the song is.</param>
    /// <param name="now">Now, with the delay of the port taken off.</param>
    public void Run(SongPlace place, long now)
    {
        ArgumentNullException.ThrowIfNull(place);
        if (!place.Playing)
        {
            End();
            return;
        }

        double beats = place.At(now);
        if (!running || jump != place.Jump)
        {
            End();
            running = true;
            jump = place.Jump;
            next = 0;
            while (next < notes.Count && notes[next].From < beats - 0.25) next++;   // a note that began just before is still struck: the player is seen a moment after it starts
        }

        for (int i = sounding.Count - 1; i >= 0; i--)
        {
            if (sounding[i].To > beats) continue;
            Off(sounding[i].Pitch);
            sounding.RemoveAt(i);
        }

        for (; next < notes.Count && notes[next].From <= beats; next++)
        {
            SungNote note = notes[next];
            if (note.To <= beats) continue;   // it is over already
            int same = sounding.FindIndex(s => s.Pitch == note.Pitch);
            if (same >= 0)
            {
                Off(note.Pitch);
                sounding.RemoveAt(same);
            }

            sounding.Add(note);   // before it goes out: when the sending fails halfway the synth may hold it, and a note-off too many does nothing
            send([(byte)(0x90 | (channel - 1)), (byte)note.Pitch, (byte)note.Velocity]);
        }
    }

    /// <summary>Lets go of every note. When one cannot be let go of the others still are, that one is kept for the next time, and then the fault is thrown.</summary>
    public void End()
    {
        running = false;
        System.Runtime.ExceptionServices.ExceptionDispatchInfo? failed = null;
        for (int i = sounding.Count - 1; i >= 0; i--)
        {
            try
            {
                Off(sounding[i].Pitch);
                sounding.RemoveAt(i);
            }
#pragma warning disable CA1031 // thrown again below, after the other notes
            catch (Exception ex)
#pragma warning restore CA1031
            {
                failed ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(ex);
            }
        }

        failed?.Throw();
    }

    private void Off(int pitch) => send([(byte)(0x80 | (channel - 1)), (byte)pitch, 0]);
}

/// <summary>What is sent to one port.</summary>
/// <param name="Port">The name of the port.</param>
/// <param name="DelayMs">How much later it is sent (negative is earlier).</param>
/// <param name="Clock">Whether the clock is sent.</param>
/// <param name="Clips">The notes per clip, and their channel.</param>
public sealed record MidiOutLine(string Port, int DelayMs, bool Clock, IReadOnlyList<(IReadOnlyList<SungNote> Notes, int Channel)> Clips);

/// <summary>What is sent where, from the choices of the person and the song that plays. Pure.</summary>
public static class MidiOutPlan
{
    /// <summary>The lines, one per output. The device whose clock comes in gets no clock back: it would follow itself.</summary>
    /// <param name="settings">The choices.</param>
    /// <param name="clips">The clips of the project that are sent, or null.</param>
    /// <param name="doc">The song, or null.</param>
    /// <param name="outputOf">The output of a port by its name (<see cref="MidiPorts.OutputOf"/>).</param>
    /// <param name="made">What the pipelines of the song make (<see cref="ClipOutNotes.Evaluate"/>), or null.</param>
    /// <returns>The lines.</returns>
    public static IReadOnlyList<MidiOutLine> Lines(
        MidiSettings settings, IReadOnlyDictionary<string, MidiOutSetting>? clips, AmpleDocument? doc, Func<string, string?> outputOf,
        IReadOnlyDictionary<string, string>? made = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(outputOf);
        string? clockFrom = settings.ClockInPort.Length > 0 ? outputOf(settings.ClockInPort) ?? settings.ClockInPort : null;
        HashSet<string> clocked = [.. settings.Ports.Where(p => p.Value.ClockOut && (outputOf(p.Key) ?? p.Key) != clockFrom).Select(p => p.Key)];
        ILookup<string, KeyValuePair<string, MidiOutSetting>> sent = (clips ?? new Dictionary<string, MidiOutSetting>()).ToLookup(c => c.Value.Port);
        return
        [
            .. clocked.Union(sent.Select(s => s.Key)).Order(StringComparer.Ordinal).Select(port => new MidiOutLine(
                port,
                settings.Ports.GetValueOrDefault(port)?.DelayMs ?? 0,
                clocked.Contains(port),
                [.. sent[port].OrderBy(c => c.Key, StringComparer.Ordinal).Select(c => (ClipOutNotes.Of(doc, c.Key, made).Notes, c.Value.Channel)).Where(c => c.Notes.Count > 0)])),
        ];
    }
}

/// <summary>
/// Sends the clock and the notes of the song to the ports the person chose (LK9), on a thread of its own that looks every millisecond while something is sent.
/// It sends the song only: what comes in on a port never goes out here. A song names no port and no channel; the lines come from the Studio's settings.
/// </summary>
public sealed class MidiOutEngine : IDisposable
{
    private readonly IMidiPorts ports;
    private readonly Func<long> now;
    private readonly double frequency;
    private readonly bool threaded;
    private readonly object gate = new();
    private List<Line> lines = [];
    private Thread? thread;
    private volatile bool stopping;

    /// <summary>Initializes a new instance of the <see cref="MidiOutEngine"/> class.</summary>
    /// <param name="ports">The ports.</param>
    /// <param name="now">The clock; null for the <see cref="Stopwatch"/>.</param>
    /// <param name="frequency">The ticks in a second.</param>
    /// <param name="threaded">Whether it runs by itself (a test calls <see cref="Tick"/>).</param>
    public MidiOutEngine(IMidiPorts ports, Func<long>? now = null, double? frequency = null, bool threaded = true)
    {
        this.ports = ports ?? throw new ArgumentNullException(nameof(ports));
        this.now = now ?? Stopwatch.GetTimestamp;
        this.frequency = frequency ?? Stopwatch.Frequency;
        this.threaded = threaded;
        Song = new MidiSongClock(this.frequency);
    }

    /// <summary>Gets the clock of the song: the window tells it where the player is.</summary>
    public MidiSongClock Song { get; }

    /// <summary>Gets whether something is sent.</summary>
    public bool Active
    {
        get
        {
            lock (gate) return lines.Count > 0;
        }
    }

    /// <summary>Changes what is sent; what the old lines hold down is let go. The same lines again change nothing.</summary>
    /// <param name="wanted">The lines.</param>
    public void Use(IReadOnlyList<MidiOutLine> wanted)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        Thread? ended = null;
        lock (gate)
        {
            List<Line> next = [];
            foreach (MidiOutLine line in wanted.Where(l => l.Clock || l.Clips.Count > 0))
            {
                Line? same = lines.Find(l => Same(l.Wanted, line));
                if (same is not null) lines.Remove(same);
                next.Add(same ?? new Line(line, ports, frequency));
            }

            foreach (Line old in lines) old.End();
            lines = next;
            if (lines.Count > 0 && threaded && thread is null)
            {
                stopping = false;
                thread = new Thread(Loop) { IsBackground = true, Name = "MIDI out", Priority = ThreadPriority.Highest };
                thread.Start();
            }
            else if (lines.Count == 0)
            {
                stopping = true;
                (ended, thread) = (thread, null);
            }
        }

        ended?.Join();
    }

    /// <summary>Sends what is due now.</summary>
    public void Tick()
    {
        lock (gate)
        {
            SongPlace place = Song.Place;
            long at = now();
            foreach (Line line in lines) line.Run(place, at);
        }
    }

    /// <inheritdoc/>
    public void Dispose() => Use([]);

    private static bool Same(MidiOutLine a, MidiOutLine b) =>
        a.Port == b.Port && a.DelayMs == b.DelayMs && a.Clock == b.Clock && a.Clips.Count == b.Clips.Count
        && a.Clips.Zip(b.Clips).All(p => p.First.Channel == p.Second.Channel && p.First.Notes.SequenceEqual(p.Second.Notes));

    [DllImport("winmm.dll")]
    private static extern int timeBeginPeriod(int milliseconds);

    [DllImport("winmm.dll")]
    private static extern int timeEndPeriod(int milliseconds);

    private void Loop()
    {
        _ = timeBeginPeriod(1);   // a sleep of 1 ms is 1 to 2 ms then, and up to 16 without it
        try
        {
            while (!stopping)
            {
                Tick();
                Thread.Sleep(1);
            }
        }
        finally
        {
            _ = timeEndPeriod(1);
        }
    }

    private sealed class Line
    {
        private readonly ClockOut? clock;
        private readonly List<NotesOut> clips;
        private readonly long delay;
        private readonly long again;
        private (bool Playing, int Jump)? failed;   // where the song was when it failed: nothing is sent until it starts, stops or jumps
        private bool holds;   // whether something could not be let go of
        private long next;   // when that is tried again
        private bool told;

        public Line(MidiOutLine wanted, IMidiPorts ports, double frequency)
        {
            Wanted = wanted;
            delay = (long)(wanted.DelayMs * frequency / 1000);
            again = (long)frequency;
            void Send(ReadOnlySpan<byte> message) => ports.Send(wanted.Port, message);
            clock = wanted.Clock ? new ClockOut(Send) : null;
            clips = [.. wanted.Clips.Select(c => new NotesOut(c.Notes, c.Channel, Send))];
        }

        public MidiOutLine Wanted { get; }

        // one output that fails does not end the others, nor the thread; what it holds is let go of, or a synth outside goes on sounding
        public void Run(SongPlace place, long now)
        {
            if (holds && now >= next)
            {
                End();
                next = now + again;
            }

            if (failed == (place.Playing, place.Jump)) return;
            failed = null;
            if (Try(() => Send(place, now - delay)))
            {
                holds = false;   // the start or the jump let go of what was left: trying that again would cut the notes that play now
                return;
            }

            failed = (place.Playing, place.Jump);
            End();
            next = now + again;
        }

        public void End()
        {
            holds = clock is not null && !Try(clock.End);
            foreach (NotesOut clip in clips) holds |= !Try(clip.End);
        }

        private void Send(SongPlace place, long now)
        {
            clock?.Run(place, now);
            foreach (NotesOut clip in clips) clip.Run(place, now);
        }

        private bool Try(Action work)
        {
            try
            {
                work();
                return true;
            }
#pragma warning disable CA1031 // the thread that sends has nobody above it: an exception that leaves it ends the program
            catch (Exception ex)
#pragma warning restore CA1031
            {
                if (!told) LiveFault.Tell($"MIDI to {Wanted.Port} is silent until the song starts, stops or jumps", ex);
                told = true;
                return false;
            }
        }
    }
}
