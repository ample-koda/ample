using System.Globalization;

namespace Ample.Stairway.Performance;

/// <summary>What the sync of the deck that is cued says (PF10).</summary>
/// <param name="TempoA">The tempo of the song that plays.</param>
/// <param name="TempoB">The tempo of the song that is cued.</param>
/// <param name="Speed">How much faster the cued song plays to follow A's clock (1 means its own tempo).</param>
/// <param name="Locked">Whether it follows (the tempos are near enough); false plays B at its own tempo.</param>
/// <param name="Text">The sentence the sync card shows.</param>
/// <param name="StartBar">The bar of A the cued song comes in on (the next start of a phrase).</param>
public sealed record SyncState(double TempoA, double TempoB, double Speed, bool Locked, string Text, int StartBar);

/// <summary>The sync of two songs (PF10): B follows A's clock by playing a little faster or slower (no rebuild), and comes in on the next start of a phrase of A.</summary>
public static class DeckSync
{
    /// <summary>The most B is sped up or slowed down to follow A (8 percent); past it the songs are too far apart to lock.</summary>
    public const double MaxStretch = 0.08;

    /// <summary>The bars of a phrase the transition lines up on.</summary>
    public const int PhraseBars = 16;

    /// <summary>The bar of A the next phrase starts on, counting from 1 (the bar that is heard now does not count).</summary>
    /// <param name="heardBar">The bar that is heard now (1 is the first bar).</param>
    /// <param name="phrase">The bars of a phrase.</param>
    /// <returns>The bar.</returns>
    public static int PhraseBar(int heardBar, int phrase = PhraseBars)
    {
        int p = Math.Max(1, phrase);
        int next = Math.Max(1, heardBar) + 1;
        return ((next - 1 + p - 1) / p * p) + 1;
    }

    /// <summary>The sync of a cued song to the song that plays.</summary>
    /// <param name="tempoA">The tempo that plays.</param>
    /// <param name="tempoB">The tempo of the cued song.</param>
    /// <param name="heardBar">The bar of A that is heard now.</param>
    /// <returns>The state.</returns>
    /// <param name="phrase">The bars of a phrase.</param>
    public static SyncState Of(double tempoA, double tempoB, int heardBar, int phrase = PhraseBars)
    {
        int start = PhraseBar(heardBar, phrase);
        if (!(tempoA > 0) || !(tempoB > 0)) return new SyncState(tempoA, tempoB, 1, false, "The tempo of a song is not known: B plays at its own.", start);
        double speed = tempoA / tempoB;
        string a = Number(tempoA), b = Number(tempoB);
        if (Math.Abs(speed - 1) > MaxStretch) return new SyncState(tempoA, tempoB, 1, false, $"B is {b} BPM and A is {a}: too far apart to lock, B plays at its own tempo from bar {start}.", start);
        string how = Math.Abs(speed - 1) < 0.0005 ? $"B has the tempo of A already ({a})" : $"B follows A's clock: tempo {b} → {a} (live, no rebuild)";
        double cents = Math.Abs(Semitones(speed)) * 100;
        string pitch = cents >= 20
            ? $" It plays {Number(cents)} cents {(speed > 1 ? "higher" : "lower")}: the sync is a change of playback speed, so the pitch follows."
            : string.Empty;
        return new SyncState(tempoA, tempoB, speed, true, $"{how}, bars line up on the next phrase (bar {start.ToString(CultureInfo.InvariantCulture)}).{pitch}", start);
    }

    /// <summary>How far the pitch moves, in semitones, when a song plays at a speed (the tempo sync is a change of playback speed, so the pitch follows it).</summary>
    /// <param name="speed">The speed.</param>
    /// <returns>The semitones.</returns>
    public static double Semitones(double speed) => speed > 0 ? 12 * Math.Log2(speed) : 0;

    /// <summary>Puts the songs in the order a DJ would pick the next one: the ones whose key fits first, then the ones nearest in tempo (a song that cannot lock comes last).</summary>
    /// <param name="tempoA">The tempo that plays.</param>
    /// <param name="keyA">Its key, or null.</param>
    /// <param name="candidates">The songs: name, tempo, key.</param>
    /// <returns>The names, best first, each with whether it is a good pick.</returns>
    public static IReadOnlyList<(string Name, bool Good)> Rank(double tempoA, MusicalKey? keyA, IEnumerable<(string Name, double Tempo, MusicalKey? Key)> candidates)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        return [.. candidates
            .Select(c =>
            {
                bool locks = tempoA > 0 && c.Tempo > 0 && Math.Abs((tempoA / c.Tempo) - 1) <= MaxStretch;
                KeyFit fit = KeyGuess.Fit(keyA, c.Key);
                int keyRank = fit is KeyFit.Same ? 0 : fit is KeyFit.Fifth ? 1 : fit is KeyFit.Unknown ? 2 : 3;
                return (c.Name, Good: locks && keyRank <= 1, Rank: (locks ? 0 : 10) + keyRank, Gap: Math.Abs(tempoA - c.Tempo));
            })
            .OrderBy(x => x.Rank).ThenBy(x => x.Gap).ThenBy(x => x.Name, StringComparer.Ordinal)
            .Select(x => (x.Name, x.Good))];
    }

    private static string Number(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}

/// <summary>How a deck hands over to the other.</summary>
public enum TransitionKind
{
    /// <summary>B takes over on the bar.</summary>
    Cut,

    /// <summary>An equal-power crossfade over some bars.</summary>
    Fade,

    /// <summary>B takes over lane by lane: lead first, the bass swapped at one bar so two basses never play, the drums last.</summary>
    Merge,

    /// <summary>A is left to ring out in steps that halve each bar while B takes over on the bar.</summary>
    Echo,
}

/// <summary>A transition that is planned or running: its kind, its length and the bar of A it starts on.</summary>
/// <param name="Kind">The kind.</param>
/// <param name="Bars">The bars it lasts (a cut has none).</param>
/// <param name="StartBar">The bar of A it starts on.</param>
public sealed record TransitionPlan(TransitionKind Kind, int Bars, int StartBar)
{
    /// <summary>Gets the bars a transition of a kind lasts when the person does not say.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The bars.</returns>
    public static int DefaultBars(TransitionKind kind) => kind switch { TransitionKind.Cut => 0, TransitionKind.Fade => 8, TransitionKind.Merge => 16, _ => 4 };

    /// <summary>The name on the button.</summary>
    /// <param name="kind">The kind.</param>
    /// <returns>The name.</returns>
    public static string NameOf(TransitionKind kind) => kind switch
    {
        TransitionKind.Cut => "Cut on the bar",
        TransitionKind.Fade => "Fade (" + DefaultBars(kind).ToString(CultureInfo.InvariantCulture) + " bars)",
        TransitionKind.Merge => "Merge by lanes",
        _ => "Echo out",
    };
}

/// <summary>The gains of a transition at a moment (PF11): per lane, so a merge can take the lanes over one after the other. Pure; the Perform screen sets them on the lanes of both sets.</summary>
public static class DeckTransitions
{
    // the window of each role in a merge, as the part of the whole transition: lead first, pads and fx next, the bass swapped at once in the middle, the drums last
    private static readonly Dictionary<PerformanceRole, (double From, double To)> Windows = new()
    {
        [PerformanceRole.Lead] = (0, 0.375),
        [PerformanceRole.Pads] = (0.125, 0.5),
        [PerformanceRole.Fx] = (0.25, 0.5),
        [PerformanceRole.Bass] = (0.5, 0.5),
        [PerformanceRole.Drums] = (0.5, 1),
    };

    /// <summary>The merge plan as rows: per role the part of the transition it takes over in (a bass has no length: it is swapped at one bar).</summary>
    /// <returns>The roles in the order of the rows and their windows.</returns>
    public static IReadOnlyList<(PerformanceRole Role, double From, double To)> MergePlan() =>
        [.. PerformanceRoles.All.Select(r => (r, Windows[r].From, Windows[r].To))];

    /// <summary>The gain of the song that plays (A) and of the song that comes in (B) for one lane at a moment of the transition.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="bars">The bars it lasts.</param>
    /// <param name="progress">The bars since it started (negative: it has not started).</param>
    /// <param name="role">The role of the lane (a lane without one fades like the others).</param>
    /// <returns>The two gains, 0 to 1.</returns>
    public static (double A, double B) GainsAt(TransitionKind kind, int bars, double progress, PerformanceRole? role)
    {
        if (progress < 0 || !double.IsFinite(progress)) return (1, 0);
        switch (kind)
        {
            case TransitionKind.Cut:
                return (0, 1);
            case TransitionKind.Echo:
                {
                    int steps = Math.Max(1, bars);
                    if (progress >= steps) return (0, 1);
                    return (Math.Pow(0.5, Math.Floor(progress) + 1), 1);   // each bar of the tail is half as loud as the one before
                }

            case TransitionKind.Merge when role is { } r:
                {
                    int total = Math.Max(1, bars);
                    (double from, double to) = Windows[r];
                    if (from == to) return progress >= from * total ? (0, 1) : (1, 0);   // the bass: swapped at once, never two together
                    double p = (progress - (from * total)) / ((to - from) * total);
                    return Equal(p);
                }

            default:
                return Equal(progress / Math.Max(1, bars));
        }
    }

    /// <summary>The bars before the end of a transition in which the outgoing deck is swept through a high-pass filter.</summary>
    public const int SweepBars = 8;

    /// <summary>
    /// What the channel strips do during a transition (the DJ-vibe part): the bass is swapped with the EQ low kill (A's low goes out on the bar B's low comes in, so two basses never play), and the
    /// outgoing deck is swept through a high-pass filter over the last <see cref="SweepBars"/> bars. A cut does nothing to the strips.
    /// </summary>
    /// <param name="kind">The kind.</param>
    /// <param name="bars">The bars it lasts.</param>
    /// <param name="progress">The bars since it started.</param>
    /// <returns>The low band of A and of B (0 is the kill), the filter knob of A (0 off, 1 the thinnest high-pass) and the echo send of A (1 on the last bar).</returns>
    public static (double ALow, double BLow, double AFilter, double AEcho) MixerAt(TransitionKind kind, int bars, double progress)
    {
        if (kind == TransitionKind.Cut) return (1, 1, 0, 0);
        if (!double.IsFinite(progress)) return (1, 0, 0, 0);
        if (progress < 0) return (1, kind == TransitionKind.Echo ? 1 : 0, 0, 0);
        int total = Math.Max(1, bars);
        bool swapped = kind == TransitionKind.Echo || progress >= total / 2.0;
        double sweepFrom = Math.Max(0, total - SweepBars);
        double sweep = Math.Clamp((progress - sweepFrom) / Math.Max(1, total - sweepFrom), 0, 1);
        double echo = progress >= total - 1 && progress < total ? 1 : 0;   // the last bar: what A plays goes into an echo that rings on after A is gone
        return (swapped ? 0 : 1, swapped ? 1 : 0, sweep, echo);
    }

    /// <summary>Whether a transition has ended (B has taken over everywhere and A is silent).</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="bars">The bars.</param>
    /// <param name="progress">The bars since it started.</param>
    /// <returns>True when it is done.</returns>
    public static bool Done(TransitionKind kind, int bars, double progress) => kind == TransitionKind.Cut ? progress >= 0 : progress >= Math.Max(1, bars);

    /// <summary>The gains while the hand is on the crossfader: the plan is set aside (the hand always wins) and it goes on when the hand lets go.</summary>
    /// <param name="plan">The gains of the plan.</param>
    /// <param name="held">Whether the hand is on the fader.</param>
    /// <param name="fader">The place of the fader, 0 only A, 1 only B.</param>
    /// <returns>The gains that are heard.</returns>
    public static (double A, double B) WithHand((double A, double B) plan, bool held, double fader) => held ? PerformanceGain.Equal(fader) : plan;

    private static (double A, double B) Equal(double p) => PerformanceGain.Equal(p);
}

/// <summary>The equal-power crossfade, in one place (the single set's crossfader and the transitions use it).</summary>
public static class PerformanceGain
{
    /// <summary>The gains of A and B for a place between 0 (only A) and 1 (only B).</summary>
    /// <param name="place">The place.</param>
    /// <returns>The gains.</returns>
    public static (double A, double B) Equal(double place) => LaneGain.Crossfade(place);
}
