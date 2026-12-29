using Ample.Language;

namespace Ample.Serendipity;

/// <summary>A note-like attack found in a stem's level envelope: when it lands (song seconds) and how hard.</summary>
/// <param name="Time">The start of the envelope step where the level jumps.</param>
/// <param name="Strength">How far the level jumps above what came just before (0..1).</param>
public readonly record struct Onset(double Time, float Strength);

/// <summary>
/// Reading a level envelope ahead of the play position (the visualiser's look-ahead). The envelopes are the ones the Mixer meters already use
/// (<see cref="LaneLevels.Envelope"/>, one peak per <see cref="LaneLevels.HopMs"/>): the take was rendered once, so the future is only read, never rendered again.
/// </summary>
public static class LookAhead
{
    /// <summary>How far ahead the visualiser looks, in seconds.</summary>
    public const double Horizon = 1.0;

    /// <summary>The level at a time, interpolated between two steps (0 outside the envelope).</summary>
    /// <param name="env">The envelope.</param>
    /// <param name="seconds">The song time.</param>
    /// <returns>The level.</returns>
    public static float At(IReadOnlyList<float> env, double seconds)
    {
        ArgumentNullException.ThrowIfNull(env);
        if (seconds < 0 || env.Count == 0) return 0f;
        double x = seconds * 1000.0 / LaneLevels.HopMs;
        int i = (int)x;
        if (i >= env.Count) return 0f;
        float a = env[i], b = i + 1 < env.Count ? env[i + 1] : 0f;
        return a + ((b - a) * (float)(x - i));
    }

    /// <summary>The highest level in a stretch of time.</summary>
    /// <param name="env">The envelope.</param>
    /// <param name="from">The start, in seconds.</param>
    /// <param name="to">The end, in seconds.</param>
    /// <returns>The highest level (0 when the stretch is outside).</returns>
    public static float Max(IReadOnlyList<float> env, double from, double to)
    {
        ArgumentNullException.ThrowIfNull(env);
        int first = Math.Max(0, (int)(from * 1000.0 / LaneLevels.HopMs));
        int last = Math.Min(env.Count - 1, (int)(to * 1000.0 / LaneLevels.HopMs));
        float max = 0f;
        for (int i = first; i <= last; i++) max = Math.Max(max, env[i]);
        return max;
    }

    /// <summary>The attacks in a stretch of time: a step that is clearly louder than the four before it.</summary>
    /// <param name="env">The envelope.</param>
    /// <param name="from">The start, in seconds (exclusive).</param>
    /// <param name="to">The end, in seconds (inclusive).</param>
    /// <returns>The onsets, in time order.</returns>
    public static List<Onset> Onsets(IReadOnlyList<float> env, double from, double to)
    {
        ArgumentNullException.ThrowIfNull(env);
        List<Onset> found = [];
        int first = Math.Max(0, (int)Math.Floor(from * 1000.0 / LaneLevels.HopMs));
        int last = Math.Min(env.Count - 1, (int)Math.Ceiling(to * 1000.0 / LaneLevels.HopMs));
        for (int i = first; i <= last; i++)
        {
            double time = i * LaneLevels.HopMs / 1000.0;
            if (time <= from || time > to) continue;
            float v = env[i];
            float before = 0f;
            int n = 0;
            for (int k = Math.Max(0, i - 4); k < i; k++, n++) before += env[k];
            before = n == 0 ? 0f : before / n;
            bool rising = i == 0 || v >= env[i - 1];   // the step after the peak is falling: it is the tail of a hit, not another one
            if (rising && v >= 0.1f && v - before >= 0.08f && v > (before * 1.8f)) found.Add(new Onset(time, Math.Clamp(v - before, 0f, 1f)));
        }

        return found;
    }

    /// <summary>The next attack after a time, within the horizon.</summary>
    /// <param name="env">The envelope.</param>
    /// <param name="seconds">The song time now.</param>
    /// <param name="horizon">How far to look.</param>
    /// <returns>The onset, or null when none comes.</returns>
    public static Onset? Next(IReadOnlyList<float> env, double seconds, double horizon = Horizon)
    {
        List<Onset> list = Onsets(env, seconds, seconds + horizon);
        return list.Count == 0 ? null : list[0];
    }

    /// <summary>
    /// How strongly a big rise in energy is coming: 0 when the next second is no louder than the last moments, up to 1 when a peak is about to land.
    /// The value grows as the peak comes closer, so a glow can swell just before a drop.
    /// </summary>
    /// <param name="energy">The summed envelope of all stems.</param>
    /// <param name="seconds">The song time now.</param>
    /// <param name="horizon">How far to look.</param>
    /// <returns>The build-up, 0..1.</returns>
    public static float Buildup(IReadOnlyList<float> energy, double seconds, double horizon = Horizon)
    {
        ArgumentNullException.ThrowIfNull(energy);
        float now = Math.Max(At(energy, seconds), Max(energy, seconds - 0.4, seconds));
        float peak = 0f;
        double at = seconds;
        for (double t = seconds; t <= seconds + horizon; t += LaneLevels.HopMs / 1000.0)
        {
            float v = At(energy, t);
            if (v > peak)
            {
                peak = v;
                at = t;
            }
        }

        float rise = Math.Clamp((peak - (now * 1.5f) - 0.1f) / 0.6f, 0f, 1f);
        float near = 1f - (float)Math.Clamp((at - seconds) / horizon, 0, 1);
        return rise * (0.25f + (0.75f * near));
    }

    /// <summary>The summed envelope of several stems (what the stage "feels"): the loudest overall level at each step.</summary>
    /// <param name="stems">The envelopes.</param>
    /// <returns>The energy, 0..1 per step.</returns>
    public static float[] Energy(IReadOnlyList<float[]> stems)
    {
        ArgumentNullException.ThrowIfNull(stems);
        int length = stems.Count == 0 ? 0 : stems.Max(s => s.Length);
        float[] sum = new float[length];
        foreach (float[] s in stems)
        {
            for (int i = 0; i < s.Length; i++) sum[i] += s[i];
        }

        for (int i = 0; i < length; i++) sum[i] = Math.Min(1f, sum[i] * 0.7f);
        return sum;
    }
}

/// <summary>The colour of each stem, from the theme: a stem keeps its colour for as long as the song's stem list stays as it is.</summary>
public static class StemPalette
{
    private static readonly uint[] Neon = [0xFF4FD8, 0x3CE8FF, 0x9B6BFF, 0xFFB454, 0x5BFF9D, 0xFF6B6B, 0x7AA2FF, 0xE9FF5B];
    private static readonly uint[] Dark = [0xF48771, 0x4EC9B0, 0xC586C0, 0xDCDCAA, 0x569CD6, 0xCE9178, 0x9CDCFE, 0xB5CEA8];

    private static readonly uint[] Studio = [0xF0568F, 0x6FE3F7, 0xAE85E2, 0xFFB347, 0x5EE08A, 0xFF7A7A, 0x8FA6F2, 0xE6E07A];

    // a stem whose name says what it is gets the slot of its role (drums hot, bass deep, lead bright), when the slot is free
    private static readonly (string Word, int Slot)[] Roles =
    [
        ("kick", 0), ("drum", 0), ("beat", 0), ("perc", 0), ("lead", 1), ("melod", 1), ("synth", 1), ("bass", 2), ("sub", 2),
        ("vocal", 3), ("voice", 3), ("vox", 3), ("pad", 4), ("chord", 4), ("string", 4), ("fx", 5), ("noise", 5),
    ];

    /// <summary>The colours of a theme (eight slots).</summary>
    /// <param name="theme">The theme name of <see cref="StudioTheme"/>.</param>
    /// <returns>RGB colours.</returns>
    public static IReadOnlyList<uint> Slots(string theme) => theme switch { StudioTheme.Dark => Dark, StudioTheme.Metal => Studio, _ => Neon };

    /// <summary>Gives each stem its colour (RGB, 0xRRGGBB): by the role in its name when that slot is free, else the next free slot, then the slots again, lighter.</summary>
    /// <param name="names">The stem names, in song order.</param>
    /// <param name="theme">The theme name.</param>
    /// <returns>One colour per name.</returns>
    public static uint[] Assign(IReadOnlyList<string> names, string theme)
    {
        ArgumentNullException.ThrowIfNull(names);
        IReadOnlyList<uint> slots = Slots(theme);
        int[] taken = new int[names.Count];
        bool[] used = new bool[slots.Count];
        Array.Fill(taken, -1);
        for (int i = 0; i < names.Count; i++)
        {
            string lower = names[i].ToLowerInvariant();
            foreach ((string word, int slot) in Roles)
            {
                if (!lower.Contains(word, StringComparison.Ordinal) || used[slot]) continue;
                taken[i] = slot;
                used[slot] = true;
                break;
            }
        }

        int next = 0;
        uint[] result = new uint[names.Count];
        for (int i = 0; i < names.Count; i++)
        {
            if (taken[i] < 0)
            {
                while (next < used.Length && used[next]) next++;
                if (next < used.Length)
                {
                    taken[i] = next;
                    used[next] = true;
                }
            }

            int round = 0;
            if (taken[i] < 0) taken[i] = i % slots.Count;
            if (i >= slots.Count && names.Count > slots.Count) round = i / slots.Count;
            result[i] = round == 0 ? slots[taken[i]] : Lighten(slots[taken[i]], Math.Min(0.5, 0.2 * round));
        }

        return result;
    }

    /// <summary>The colour a section tints the stage with (by its place in the song).</summary>
    /// <param name="index">The section's number.</param>
    /// <param name="theme">The theme name.</param>
    /// <returns>An RGB colour.</returns>
    public static uint SectionColour(int index, string theme) => Slots(theme)[(Math.Abs(index) + 1) % 8];

    /// <summary>Mixes a colour towards white.</summary>
    /// <param name="rgb">The colour.</param>
    /// <param name="amount">0 keeps it, 1 is white.</param>
    /// <returns>The lighter colour.</returns>
    public static uint Lighten(uint rgb, double amount)
    {
        static uint Part(uint c, double a) => (uint)Math.Clamp(c + ((255 - c) * a), 0, 255);
        return (Part((rgb >> 16) & 0xFF, amount) << 16) | (Part((rgb >> 8) & 0xFF, amount) << 8) | Part(rgb & 0xFF, amount);
    }
}

/// <summary>A section placed in seconds.</summary>
/// <param name="Name">The name.</param>
/// <param name="Start">The first second.</param>
/// <param name="End">The second it ends.</param>
/// <param name="Index">The number in the song (for its colour).</param>
public sealed record TimedSection(string Name, double Start, double End, int Index);

/// <summary>The sections of the song on the time line: which one plays, which comes next, and how the title of a new one fades.</summary>
public sealed class SongTimeline
{
    /// <summary>The seconds a title fades in.</summary>
    public const double FadeIn = 0.5;

    /// <summary>The seconds a title stays after it faded in.</summary>
    public const double Hold = 2.5;

    /// <summary>The seconds a title fades out.</summary>
    public const double FadeOut = 1.0;

    /// <summary>Initializes a new instance of the <see cref="SongTimeline"/> class.</summary>
    /// <param name="sections">The sections.</param>
    public SongTimeline(IEnumerable<TimedSection> sections) => Sections = [.. sections.OrderBy(s => s.Start)];

    /// <summary>Gets the sections in time order.</summary>
    public IReadOnlyList<TimedSection> Sections { get; }

    /// <summary>Places the bar-based sections of the song text on the time line.</summary>
    /// <param name="sections">The sections of the song (bars, 1-based).</param>
    /// <param name="secondsPerBar">The length of a bar.</param>
    /// <returns>The time line.</returns>
    public static SongTimeline From(IReadOnlyList<SongSection> sections, double secondsPerBar)
    {
        ArgumentNullException.ThrowIfNull(sections);
        double bar = secondsPerBar > 0 ? secondsPerBar : 2;
        return new SongTimeline(sections.Select((s, i) => new TimedSection(s.Name, (s.At - 1) * bar, (s.At - 1 + s.Length) * bar, i)));
    }

    /// <summary>Places the sections of a song on the time line, through its later tempos and meters.</summary>
    /// <param name="sections">The sections of the song (bars, 1-based).</param>
    /// <param name="project">The composition line, or null.</param>
    /// <returns>The time line.</returns>
    public static SongTimeline From(IReadOnlyList<SongSection> sections, Ample.Language.ProjectInfo? project)
    {
        ArgumentNullException.ThrowIfNull(sections);
        return new SongTimeline(sections.Select((s, i) => new TimedSection(
            s.Name, Ample.Language.SongPlaces.SecondsAt(project, s.At), Ample.Language.SongPlaces.SecondsAt(project, s.At + s.Length), i)));
    }

    /// <summary>The section that plays at a time, or null.</summary>
    /// <param name="seconds">The song time.</param>
    /// <returns>The section.</returns>
    public TimedSection? Current(double seconds) => Sections.FirstOrDefault(s => seconds >= s.Start && seconds < s.End);

    /// <summary>The first section that starts after a time, or null.</summary>
    /// <param name="seconds">The song time.</param>
    /// <returns>The section.</returns>
    public TimedSection? Next(double seconds) => Sections.FirstOrDefault(s => s.Start > seconds);

    /// <summary>How far the next section's colour has bled in: 0 until the last beat before it, then up to 1 as it starts.</summary>
    /// <param name="seconds">The song time.</param>
    /// <param name="beatSeconds">The length of a beat.</param>
    /// <returns>The amount, 0..1.</returns>
    public double Bleed(double seconds, double beatSeconds)
    {
        if (Next(seconds) is not { } next || beatSeconds <= 0) return 0;
        double left = next.Start - seconds;
        return left > beatSeconds ? 0 : 1 - (left / beatSeconds);
    }

    /// <summary>The opacity of a title that started <paramref name="since"/> seconds ago: in, hold, out.</summary>
    /// <param name="since">Seconds since it started.</param>
    /// <returns>0..1.</returns>
    public static double TitleAlpha(double since)
    {
        if (since < 0) return 0;
        if (since < FadeIn) return since / FadeIn;
        if (since < FadeIn + Hold) return 1;
        return Math.Clamp(1 - ((since - FadeIn - Hold) / FadeOut), 0, 1);
    }
}

/// <summary>Whether the visualiser fills the screen, and when the mouse pointer goes away.</summary>
public sealed class FullScreenState
{
    /// <summary>The seconds without a mouse move after which the pointer is hidden in full screen.</summary>
    public const double HideAfter = 2.0;

    private double lastMove;

    /// <summary>Gets a value indicating whether the window is full screen.</summary>
    public bool IsFull { get; private set; }

    /// <summary>Toggles full screen (F11, a double click).</summary>
    /// <param name="now">The time now, in seconds.</param>
    /// <returns>The new state.</returns>
    public bool Toggle(double now)
    {
        IsFull = !IsFull;
        lastMove = now;
        return IsFull;
    }

    /// <summary>Leaves full screen (Esc).</summary>
    /// <returns>True when it was full screen.</returns>
    public bool Leave()
    {
        bool was = IsFull;
        IsFull = false;
        return was;
    }

    /// <summary>Notes that the mouse moved.</summary>
    /// <param name="now">The time now, in seconds.</param>
    public void Moved(double now) => lastMove = now;

    /// <summary>Whether the pointer should be hidden now: only in full screen, after a pause.</summary>
    /// <param name="now">The time now, in seconds.</param>
    /// <returns>True to hide it.</returns>
    public bool CursorHidden(double now) => IsFull && now - lastMove >= HideAfter;
}

/// <summary>
/// The change from one scene to another. It is never a cut: the transition runs for 0.8 to 1.5 seconds, drawn as a morph of both scenes, and when the song plays
/// it is timed to land on a bar line. A request while a transition runs does not break it: the newest request waits and runs when it is done.
/// </summary>
public sealed class SceneTransition
{
    /// <summary>The shortest transition, in seconds.</summary>
    public const double MinSeconds = 0.8;

    /// <summary>The longest transition, in seconds.</summary>
    public const double MaxSeconds = 1.5;

    /// <summary>The length when nothing plays to time it to, in seconds.</summary>
    public const double DefaultSeconds = 1.1;

    private double started;
    private double length = DefaultSeconds;

    /// <summary>Initializes a new instance of the <see cref="SceneTransition"/> class.</summary>
    /// <param name="sceneCount">How many scenes there are.</param>
    public SceneTransition(int sceneCount)
    {
        SceneCount = Math.Max(1, sceneCount);
    }

    /// <summary>Gets the number of scenes.</summary>
    public int SceneCount { get; }

    /// <summary>Gets the scene that is shown (the scene it morphs from, while a transition runs).</summary>
    public int Current { get; private set; }

    /// <summary>Gets the scene it morphs to (the same as Current when idle).</summary>
    public int Target { get; private set; }

    /// <summary>Gets the scene that is asked while a transition runs, or null.</summary>
    public int? Pending { get; private set; }

    /// <summary>Gets a value indicating whether a transition runs.</summary>
    public bool Active { get; private set; }

    /// <summary>Gets the progress, 0 to 1 (0 when idle).</summary>
    public double Progress { get; private set; }

    /// <summary>Gets the length of the running transition, in seconds.</summary>
    public double Length => length;

    /// <summary>Gets the progress with the ease applied (slow start, slow end).</summary>
    public double Eased => Progress * Progress * (3 - (2 * Progress));

    /// <summary>Gets the scene a "next" or "previous" step counts from: the newest one asked.</summary>
    public int Latest => Pending ?? Target;

    /// <summary>Asks for a scene.</summary>
    /// <param name="scene">The scene.</param>
    /// <param name="now">The time now, in seconds.</param>
    /// <param name="duration">The length to take (clamped to the allowed range), or null for the default.</param>
    /// <returns>True when it starts or waits; false when it is the scene already shown or asked.</returns>
    public bool Request(int scene, double now, double? duration = null)
    {
        int wanted = ((scene % SceneCount) + SceneCount) % SceneCount;
        if (Active)
        {
            if (wanted == Target)
            {
                Pending = null;
                return false;
            }

            Pending = wanted;
            return true;
        }

        if (wanted == Current) return false;
        Target = wanted;
        Active = true;
        Progress = 0;
        started = now;
        length = duration is { } d ? Math.Clamp(d, MinSeconds, MaxSeconds) : DefaultSeconds;
        return true;
    }

    /// <summary>Moves the transition to a time.</summary>
    /// <param name="now">The time now, in seconds.</param>
    public void Advance(double now)
    {
        if (!Active) return;
        Progress = Math.Clamp((now - started) / length, 0, 1);
        if (Progress < 1) return;
        Current = Target;
        Active = false;
        Progress = 0;
        if (Pending is { } next)
        {
            Pending = null;
            Request(next, now);
        }
    }

    /// <summary>
    /// How long a transition started now should take to land on a bar line (or else a beat) of the song: the first boundary at least
    /// <see cref="MinSeconds"/> away, when it is not more than <see cref="MaxSeconds"/> away.
    /// </summary>
    /// <param name="songSeconds">The song time now.</param>
    /// <param name="secondsPerBar">The length of a bar.</param>
    /// <param name="secondsPerBeat">The length of a beat.</param>
    /// <returns>The length in seconds (the default when no boundary fits).</returns>
    public static double LandingLength(double songSeconds, double secondsPerBar, double secondsPerBeat)
    {
        foreach (double grid in new[] { secondsPerBar, secondsPerBeat })
        {
            if (grid <= 0) continue;
            double boundary = Math.Ceiling((songSeconds + MinSeconds) / grid) * grid;
            double length = boundary - songSeconds;
            if (length >= MinSeconds && length <= MaxSeconds) return length;
        }

        return DefaultSeconds;
    }
}
