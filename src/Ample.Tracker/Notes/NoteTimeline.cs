using Ample.Tracker.Foundations;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Notes;

/// <summary>Plays a plan without sound and writes down every note: when it starts and ends, how high and how loud. A note whose pitch moves
/// comes in pieces, one from every tick where it is another cent.</summary>
internal sealed class NoteTimeline
{
    /// <summary>After so many events a moving pitch makes no new pieces, and after twice as many the list ends.</summary>
    private const int Most = 1_000_000;

    private readonly Engine engine;
    private readonly VoiceReader reader;
    private readonly long end;
    private readonly CancellationToken token;
    private readonly List<TrackerNoteEvent> events = [];
    private readonly List<int> lengths = [];

    // the notes that sound: their number, their last event, and its pitch in cents
    private readonly List<int> openStrike = [];
    private readonly List<int> openEvent = [];
    private readonly List<int> openCents = [];
    private readonly List<int> openSeen = [];
    private int looks;

    private NoteTimeline(TrackerPlan plan, Score score, CancellationToken token)
    {
        this.token = token;
        end = plan.SongFrames;
        engine = new Engine(score, null, null, false);
        engine.EndFrame = plan.SongFrames;
        engine.Passes = plan.Passes;
        reader = new VoiceReader(engine);
    }

    /// <summary>The notes of a plan, by frame and channel.</summary>
    internal static List<TrackerNoteEvent> Of(TrackerPlan plan, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Score score = plan.Score ?? new Score(plan.Module, plan.Options, TrackerLimits.Default);
        NoteTimeline timeline = new(plan, score, token);
        return timeline.Run();
    }

    private List<TrackerNoteEvent> Run()
    {
        int ticks = 0;
        while (engine.Frame < end && events.Count < Most * 2)
        {
            engine.BeginTick();
            if (engine.Gi[G.Ended] != 0) break;
            Look();
            while (engine.Gi[G.Left] > 0)
            {
                if (engine.NextOutside <= engine.Frame)
                {
                    engine.StrikeInside();
                    Look();
                }

                SilentMove.Go(engine, reader);
            }

            ticks++;
            if (ticks % 1024 == 0) token.ThrowIfCancellationRequested();
        }

        int last = (int)Math.Min(end, engine.Frame);
        for (int i = 0; i < openStrike.Count; i++) End(i, last);
        for (int i = 0; i < events.Count; i++) events[i] = events[i] with { Frames = Math.Max(1, lengths[i]) };
        return events;
    }

    private void End(int open, long frame) => lengths[openEvent[open]] = (int)(frame - events[openEvent[open]].Frame);

    /// <summary>Compares the voices with the notes that are open.</summary>
    private void Look()
    {
        looks++;
        for (int c = 0; c < engine.Score.Voices; c++)
        {
            int v = c * V.Size, strike = engine.Vi[v + V.Struck];
            if (strike == 0 || !IsHeld(v)) continue;
            int open = openStrike.IndexOf(strike);
            if (open < 0)
            {
                // only a channel strikes notes; a background voice goes on with one that is known
                if (c >= engine.Score.Spare) continue;
                Start(c, v, strike);
                continue;
            }

            openSeen[open] = looks;
            if (c < engine.Score.Spare) Bend(c, v, open);
        }

        int kept = 0;
        for (int i = 0; i < openStrike.Count; i++)
        {
            if (openSeen[i] != looks)
            {
                End(i, engine.Frame);
                continue;
            }

            openStrike[kept] = openStrike[i];
            openEvent[kept] = openEvent[i];
            openCents[kept] = openCents[i];
            openSeen[kept] = openSeen[i];
            kept++;
        }

        while (openStrike.Count > kept)
        {
            int at = openStrike.Count - 1;
            openStrike.RemoveAt(at);
            openEvent.RemoveAt(at);
            openCents.RemoveAt(at);
            openSeen.RemoveAt(at);
        }
    }

    /// <summary>Whether the key of a voice is down and something sounds, here or in a plugin.</summary>
    private bool IsHeld(int v)
    {
        if (engine.Vi[v + V.KeyOff] != 0 || engine.Vi[v + V.Fading] != 0) return false;
        return engine.Vi[v + V.Length] != 0 || (engine.Vi[v + V.Sample] == 0 && engine.Score.Instruments[engine.Vi[v + V.Instr]].Midi);
    }

    private void Start(int c, int v, int strike)
    {
        int cents = CentsOf(c, v), pitch = PitchOf(cents);
        int loud = engine.Vi[v + V.Volume] * engine.Vi[v + V.ChanVolume], velocity = Math.Clamp((loud * 127 + 8192) / 16384, 1, 127);
        int side = engine.Vi[v + V.Surround] != 0 ? 0 : engine.Vi[v + V.RealPan] - 128;
        int pan = Math.Clamp((int)Math.Floor(side * 100 / 128.0 + 0.5), -100, 100);
        openStrike.Add(strike);
        openEvent.Add(events.Count);
        openCents.Add(cents);
        openSeen.Add(looks);
        lengths.Add(0);
        int channel = c < engine.Score.Channels ? c + 1 : c - engine.Score.Channels + 1;
        events.Add(new TrackerNoteEvent(engine.Frame, 0, channel, engine.SoundNumber(v), pitch, cents - pitch * 100, velocity, pan, false));
    }

    private void Bend(int c, int v, int open)
    {
        int cents = CentsOf(c, v);
        if (cents == openCents[open] || events.Count >= Most) return;
        End(open, engine.Frame);
        TrackerNoteEvent before = events[openEvent[open]];
        int pitch = PitchOf(cents);
        openEvent[open] = events.Count;
        openCents[open] = cents;
        lengths.Add(0);
        events.Add(before with { Frame = engine.Frame, Pitch = pitch, Cents = cents - pitch * 100, Tied = true });
    }

    // half a semitone above note 127, the last pitch that has a note
    private const int HighestCents = 12749;

    /// <summary>The nearest MIDI note.</summary>
    private static int PitchOf(int cents) => Math.Clamp((int)Math.Floor((cents + 50) / 100.0), 0, 127);

    /// <summary>How high a voice sounds, in cents above MIDI note 0, as if its sample were in tune.</summary>
    private int CentsOf(int c, int v)
    {
        // a fade without instruments takes the note of a voice away while it goes on sounding: the last written note is kept beside it
        int kept = engine.Vi[v + V.Note], note = kept == 0 ? engine.Vi[v + V.PanNote] : kept;
        int c5 = engine.Vi[v + V.C5], written = (note - engine.Vi[v + V.Shift] - 1) * 100;
        double now = engine.Vd[c * W.Size + W.Frequency];
        if (engine.Vi[v + V.Length] == 0 || engine.Vi[v + V.Period] == 0 || now <= 0) return Math.Clamp(written, 0, HighestCents);
        double home = engine.Score.TuningOf(engine.Vi[v + V.Instr]) is null
            ? engine.FrequencyOf(engine.PeriodOf(note, engine.Vi[v + V.Fine], c5), 0, c5) / 16
            : c5 * Engine.CentsToRatio((note - 61) * 100);
        double ratio = now / home;
        if (!(ratio > 0) || !double.IsFinite(ratio)) return Math.Clamp(written, 0, HighestCents);
        return Math.Clamp(written + (int)Math.Floor(1200 * Logs.Log2(ratio) + 0.5), 0, HighestCents);
    }
}
