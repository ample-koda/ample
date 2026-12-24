using Ample.Language;

namespace Ample.Serendipity;

/// <summary>One stem as the main window gives it to the visualiser: a name, the envelope of its built take (null while only live audio exists) and its live peak.</summary>
public sealed class StemFeed
{
    /// <summary>Gets or sets the name (the source block of a mixer lane).</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the level envelope of the built take (one peak per <see cref="LaneLevels.HopMs"/>), or null.</summary>
    public float[]? Envelope { get; set; }

    /// <summary>Gets or sets the live peak (0..1) of the stem, or a negative value when there is none.</summary>
    public float Live { get; set; } = -1f;
}

/// <summary>What the visualiser reads of Serendipity each frame. The window fills it from the playback it follows; nothing here renders audio.</summary>
public sealed class VisualiserInput
{
    /// <summary>Gets or sets a value indicating whether something plays.</summary>
    public bool Playing { get; set; }

    /// <summary>Gets or sets the song time that is heard now (the play position minus the output latency), in seconds.</summary>
    public double Heard { get; set; }

    /// <summary>Gets or sets the name of the song.</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>Gets or sets the stems.</summary>
    public IReadOnlyList<StemFeed> Stems { get; set; } = [];

    /// <summary>Gets or sets the live peak of the whole mix (0..1).</summary>
    public float Master { get; set; }

    /// <summary>Gets or sets the live spectrum in dB (<see cref="Playback.LiveSpectrum.BandCount"/> bands), or null.</summary>
    public IReadOnlyList<double>? Bands { get; set; }

    /// <summary>Gets or sets the most recent output samples (the oscilloscope, about 1024 of them, -1..1), or null.</summary>
    public IReadOnlyList<float>? Scope { get; set; }

    /// <summary>Gets or sets the sections on the time line, or null.</summary>
    public SongTimeline? Sections { get; set; }

    /// <summary>Gets or sets the length of a bar, in seconds.</summary>
    public double SecondsPerBar { get; set; } = 2;

    /// <summary>Gets or sets the number of beats in a bar.</summary>
    public int BeatsPerBar { get; set; } = 4;

    /// <summary>Gets or sets the composition line of a song whose tempo or meter changes, or null: its bar lines come from there, not from <see cref="SecondsPerBar"/>.</summary>
    public ProjectInfo? Map { get; set; }
}

/// <summary>The state of one stem on the stage.</summary>
public sealed class StemState
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>Gets or sets the colour, 0xRRGGBB.</summary>
    public uint Colour { get; set; }

    /// <summary>Gets or sets the smoothed level, 0..1.</summary>
    public float Level { get; set; }

    /// <summary>Gets or sets the flash after a hit, 0..1 (falls quickly).</summary>
    public float Flash { get; set; }

    /// <summary>Gets or sets how close the next hit is, 0 (none within a second) to 1 (landing now). It needs look-ahead.</summary>
    public float Anticipation { get; set; }

    /// <summary>Gets or sets the strength of the hit that is coming.</summary>
    public float NextStrength { get; set; }

    internal float[]? Envelope;
    internal float Previous;
    internal double Cooldown;
}

/// <summary>A note-like hit flying towards the centre; it lands exactly when its onset is heard.</summary>
/// <param name="Stem">The stem number.</param>
/// <param name="Time">The song time it lands.</param>
/// <param name="Strength">How hard it is.</param>
public struct Incoming(int Stem, double Time, float Strength)
{
    /// <summary>The stem number.</summary>
    public int Stem = Stem;

    /// <summary>The song time it lands.</summary>
    public double Time = Time;

    /// <summary>How hard it is.</summary>
    public float Strength = Strength;

    /// <summary>Whether it landed and sent its burst.</summary>
    public bool Landed;
}

/// <summary>A spark of a burst (it lives in the stage's own coordinates, units of half the short side).</summary>
public struct Spark
{
    /// <summary>Position.</summary>
    public float X, Y;

    /// <summary>Speed.</summary>
    public float Vx, Vy;

    /// <summary>Seconds left.</summary>
    public float Life;

    /// <summary>Seconds it lives in all.</summary>
    public float Span;

    /// <summary>Size.</summary>
    public float Size;

    /// <summary>Colour 0xRRGGBB.</summary>
    public uint Colour;
}

/// <summary>One drawn stroke of a scene: a round-capped line (a zero-length one is a disc). Every scene is made of the same number of them, so any two scenes can morph.</summary>
public struct Mark
{
    /// <summary>The start point.</summary>
    public float X0, Y0;

    /// <summary>The end point.</summary>
    public float X1, Y1;

    /// <summary>The line width.</summary>
    public float Width;

    /// <summary>The opacity, 0..1.</summary>
    public float Alpha;

    /// <summary>The colour, 0..1 per channel.</summary>
    public float R, G, B;

    /// <summary>Where the stroke goes: the canvas, the top, or both (the default).</summary>
    public DrawLayer Layer;

    /// <summary>How the stroke is mixed into the canvas (the default adds light).</summary>
    public DrawBlend Blend;
}

/// <summary>
/// The state of the stage, with no drawing in it: it reads a <see cref="VisualiserInput"/> each frame and works out the levels, the look-ahead (hits that are coming, the
/// build-up before a drop, the next section) and the scene transition. The window only draws what is here.
/// </summary>
public sealed class VisualiserEngine
{
    /// <summary>The number of strokes in every scene.</summary>
    public const int MarkCount = 160;

    /// <summary>The most stems drawn.</summary>
    public const int MaxStems = 16;

    /// <summary>The number of scenes.</summary>
    public const int SceneCount = 11;

    /// <summary>The number of points of the waveform (<see cref="VisualiserEngine.Wave"/>).</summary>
    public const int WaveLength = 128;

    private readonly HashSet<long> spawned = [];
    private readonly Random random = new(7);
    private readonly float[] past = new float[48];
    private int pastAt;
    private double pastClock;
    private float[]? energy;
    private double lastHeard = double.NaN;
    private string namesKey = string.Empty;
    private string? shownSection;
    private double titleStart = double.NegativeInfinity;
    private double sceneNameStart = double.NegativeInfinity;
    private string theme = StudioTheme.Neon;
    private double sceneSince;
    private readonly float[] wave = new float[WaveLength];
    private float impact;
    private float bassAtt, midAtt, trebleAtt;

    /// <summary>Initializes a new instance of the <see cref="VisualiserEngine"/> class.</summary>
    public VisualiserEngine() => Transition = new SceneTransition(SceneCount);

    /// <summary>Gets the number of frames worked out so far (the picture of the feedback moves once for each).</summary>
    public long Frame { get; private set; }

    /// <summary>Gets the seconds of the last frame (at most 0.1).</summary>
    public double Dt { get; private set; }

    /// <summary>Gets the numbers of the music that drive the feedback.</summary>
    public FeedbackSignals Signals { get; private set; }

    /// <summary>Gets the oscilloscope: <see cref="WaveLength"/> points, -1..1 (the real output when it is known, else drawn from the stems).</summary>
    public float[] Wave => wave;

    /// <summary>Gets or sets the settings (the trails choice).</summary>
    public VisualiserSettings Options { get; set; } = new();

    /// <summary>Shows the name of the scene for a moment (after a change of the trails choice).</summary>
    public void ShowSceneName() => sceneNameStart = Wall;

    /// <summary>Gets or sets the number of bars after which the automatic change goes on even when no section starts (0: only on sections).</summary>
    public int AutoHoldBars { get; set; } = 8;

    /// <summary>Gets the stems.</summary>
    public List<StemState> Stems { get; } = [];

    /// <summary>Gets the hits on their way.</summary>
    public List<Incoming> Incoming { get; } = [];

    /// <summary>Gets the sparks of the bursts.</summary>
    public Spark[] Sparks { get; } = new Spark[400];

    /// <summary>Gets the scene transition.</summary>
    public SceneTransition Transition { get; }

    /// <summary>Gets the clock of the stage in seconds (it runs while nothing plays too).</summary>
    public double Wall { get; private set; }

    /// <summary>Gets the song time the stage draws (the stage clock while nothing plays).</summary>
    public double Clock { get; private set; }

    /// <summary>Gets a value indicating whether something plays.</summary>
    public bool Playing { get; private set; }

    /// <summary>Gets a value indicating whether the stems have envelopes to read ahead in (otherwise the stage only reacts).</summary>
    public bool LookAheadActive { get; private set; }

    /// <summary>Gets the overall energy now, 0..1.</summary>
    public float EnergyNow { get; private set; }

    /// <summary>Gets the glow that swells before a big rise, 0..1.</summary>
    public float Buildup { get; private set; }

    /// <summary>Gets the progress of the ring that contracts before the next hit, 0 (far) to 1 (landing), and its colour.</summary>
    public float RingProgress { get; private set; }

    /// <summary>Gets the colour of that ring.</summary>
    public uint RingColour { get; private set; } = 0xFFFFFF;

    /// <summary>Gets how far the next section's colour has bled in, 0..1.</summary>
    public float Bleed { get; private set; }

    /// <summary>Gets the colour of the section that is coming, or the one that plays.</summary>
    public uint SectionColour { get; private set; } = 0x9B6BFF;

    /// <summary>Gets the title shown (the section, or the song at its start).</summary>
    public string Title { get; private set; } = string.Empty;

    /// <summary>Gets the line under the title.</summary>
    public string Subtitle { get; private set; } = string.Empty;

    /// <summary>Gets the opacity of the title.</summary>
    public double TitleAlpha { get; private set; }

    /// <summary>Gets the opacity of the name of the scene (it shows for a moment when the scene changes).</summary>
    public double SceneNameAlpha => SongTimeline.TitleAlpha(Wall - sceneNameStart) * 0.8;

    /// <summary>Gets or sets a value indicating whether the scene changes by itself, on the start of a section (or every eight bars).</summary>
    public bool AutoCycle { get; set; }

    /// <summary>Gets the live spectrum, 0..1 per band, or null.</summary>
    public float[]? Bands { get; private set; }

    /// <summary>Gets the length of a bar.</summary>
    public double SecondsPerBar { get; private set; } = 2;

    private SongTimeline? sections;
    private ProjectInfo? map;   // only when the tempo or the meter of the song changes

    /// <summary>Sets the theme (the stem colours follow it).</summary>
    /// <param name="name">The theme name.</param>
    public void SetTheme(string name)
    {
        if (theme == name) return;
        theme = name;
        namesKey = string.Empty;
    }

    /// <summary>Asks for the next or the previous scene, timed to land on a bar line when the song plays.</summary>
    /// <param name="step">+1 or -1.</param>
    public void Cycle(int step) => Select(Transition.Latest + step);

    /// <summary>Asks for a scene.</summary>
    /// <param name="scene">The scene number.</param>
    public void Select(int scene)
    {
        double? length = Playing ? Landing() : null;
        if (Transition.Request(scene, Wall, length))
        {
            sceneNameStart = Wall;
            sceneSince = Clock + (length ?? SceneTransition.DefaultSeconds);
        }
    }

    // how long a transition that starts now takes to land on a bar line, or else on a beat
    private double Landing()
    {
        if (map is null) return SceneTransition.LandingLength(Clock, SecondsPerBar, SecondsPerBar / 4);
        double from = Clock + SceneTransition.MinSeconds, bar = BarLine(from) - Clock;
        if (bar <= SceneTransition.MaxSeconds) return bar;
        double beat = SongPlaces.SecondsAt(map, SongPlaces.BarsOfQuarters(map, Math.Ceiling(SongPlaces.QuartersAt(map, SongPlaces.BarsAt(map, from)) - 1e-6))) - Clock;
        return beat >= SceneTransition.MinSeconds - 1e-3 && beat <= SceneTransition.MaxSeconds ? beat : SceneTransition.DefaultSeconds;
    }

    // the first line of a group of bars (1: every bar line) at or after a time
    private double BarLine(double seconds, int bars = 1)
    {
        if (map is null) return Math.Ceiling(seconds / (SecondsPerBar * bars)) * SecondsPerBar * bars;
        double at = SongPlaces.BarsAt(map, Math.Max(0, seconds)) - 1;
        return SongPlaces.SecondsAt(map, 1 + (Math.Ceiling((at / bars) - 1e-6) * bars));
    }

    /// <summary>Gets the spectrum at a place across the width, 0..1 (low to high): the live bands, or the levels of the stems when there are none.</summary>
    /// <param name="x">The place, 0..1.</param>
    /// <returns>The level.</returns>
    public float SpectrumAt(double x)
    {
        x = Math.Clamp(x, 0, 1);
        if (Bands is { Length: > 0 } b)
        {
            double p = x * (b.Length - 1);
            int i = (int)p;
            return b[i] + ((b[Math.Min(b.Length - 1, i + 1)] - b[i]) * (float)(p - i));
        }

        if (Stems.Count == 0) return 0f;
        double q = x * (Stems.Count - 1);
        int k = (int)q;
        float a = Stems[k].Level, c = Stems[Math.Min(Stems.Count - 1, k + 1)].Level;
        float level = a + ((c - a) * (float)(q - k));
        return level * (0.75f + (0.22f * (float)Math.Sin((x * 23) + (Wall * 3.1))));   // a little life between the stems
    }

    /// <summary>Gets the waveform at a place, -1..1.</summary>
    /// <param name="x">The place, 0..1.</param>
    /// <returns>The value.</returns>
    public float WaveAt(double x)
    {
        double p = Math.Clamp(x, 0, 1) * (WaveLength - 1);
        int i = (int)p;
        return wave[i] + ((wave[Math.Min(WaveLength - 1, i + 1)] - wave[i]) * (float)(p - i));
    }

    /// <summary>Works out one frame.</summary>
    /// <param name="dt">Seconds since the last frame.</param>
    /// <param name="input">What Serendipity reports now.</param>
    public void Update(double dt, VisualiserInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        dt = Math.Clamp(dt, 0, 0.1);
        Dt = dt;
        Frame++;
        Wall += dt;
        Playing = input.Playing;
        SecondsPerBar = input.SecondsPerBar > 0 ? input.SecondsPerBar : 2;
        sections = input.Sections;
        map = SongPlaces.Changes(input.Map) ? input.Map : null;
        SyncStems(input);
        double heard = Playing ? input.Heard : Wall * 0.5;
        if (!double.IsNaN(lastHeard) && Math.Abs(heard - lastHeard) > 0.5)
        {
            Incoming.Clear();   // a seek: what was on its way no longer is
            spawned.Clear();
        }

        lastHeard = heard;
        Clock = heard;
        LookAheadActive = Playing && Stems.Any(s => s.Envelope is not null);
        UpdateStems(dt, input);
        UpdateEnergy(dt, input);
        UpdateIncoming();
        UpdateSparks((float)dt);
        UpdateSections(input);
        UpdateBands(input.Bands);
        UpdateWave(input.Scope);
        UpdateSignals(dt);
        Transition.Advance(Wall);
        AutoAdvance();
    }

    /// <summary>Gets the energy at a time offset from now: the future from the envelopes, the past from what was seen.</summary>
    /// <param name="offset">Seconds from now (negative: the past).</param>
    /// <returns>The energy, 0..1.</returns>
    public float EnergyAt(double offset)
    {
        if (energy is not null && Playing) return LookAhead.At(energy, Clock + offset);
        if (offset > 0) return 0f;
        int back = (int)Math.Round(-offset * 30);
        return back >= past.Length ? 0f : past[(((pastAt - 1 - back) % past.Length) + past.Length) % past.Length];
    }

    /// <summary>Where a hit that is on its way is now (half short sides from the centre).</summary>
    /// <param name="hit">The hit.</param>
    /// <param name="x">The x.</param>
    /// <param name="y">The y.</param>
    /// <param name="tau">The seconds until it lands.</param>
    /// <returns>False when it is not to be drawn.</returns>
    public bool IncomingPlace(Incoming hit, out double x, out double y, out double tau)
    {
        x = y = 0;
        tau = hit.Time - Clock;
        if (tau < 0 || tau > LookAhead.Horizon || hit.Stem >= Stems.Count) return false;
        (float ax, float ay) = Anchor(hit.Stem, 0.2f);
        int n = Math.Max(1, Stems.Count);
        double angle = n == 1 ? hit.Stem * 1.7 : (2 * Math.PI * hit.Stem / n) - (Math.PI / 2);
        double r = 0.2 + (0.9 * tau / LookAhead.Horizon);   // it flies in at a steady speed and is at the centre exactly when it is heard
        x = n == 1 ? Math.Cos(angle) * r : ax + (Math.Cos(angle) * (r - 0.2));
        y = n == 1 ? Math.Sin(angle) * r : ay + (Math.Sin(angle) * (r - 0.2));
        return true;
    }

    /// <summary>Gets the position of a stem's anchor near the centre (where its hits land).</summary>
    /// <param name="k">The stem.</param>
    /// <param name="radius">The radius.</param>
    /// <returns>The point.</returns>
    public (float X, float Y) Anchor(int k, float radius)
    {
        int n = Math.Max(1, Math.Min(Stems.Count, MaxStems));
        double a = (2 * Math.PI * k / n) - (Math.PI / 2);
        return n == 1 ? (0f, 0f) : ((float)(Math.Cos(a) * radius), (float)(Math.Sin(a) * radius));
    }

    private void SyncStems(VisualiserInput input)
    {
        IReadOnlyList<StemFeed> feeds = input.Stems;
        string key = string.Join("\n", feeds.Take(MaxStems).Select(f => f.Name)) + "|" + theme;
        if (key != namesKey)
        {
            namesKey = key;
            List<string> names = feeds.Take(MaxStems).Select(f => f.Name).ToList();
            if (names.Count == 0) names.Add("mix");
            uint[] colours = StemPalette.Assign(names, theme);
            Stems.Clear();
            for (int i = 0; i < names.Count; i++) Stems.Add(new StemState { Name = names[i], Colour = colours[i] });
            Incoming.Clear();
            spawned.Clear();
            energy = null;
        }

        if (feeds.Count > 0 && Stems.Count == Math.Min(feeds.Count, MaxStems))
        {
            for (int i = 0; i < Stems.Count; i++) Stems[i].Envelope = feeds[i].Envelope;
            if (energy is null && Stems.All(s => s.Envelope is not null))
            {
                energy = LookAhead.Energy([.. Stems.Select(s => s.Envelope!)]);
            }
        }
        else
        {
            foreach (StemState s in Stems) s.Envelope = null;
            energy = null;
        }
    }

    private void UpdateStems(double dt, VisualiserInput input)
    {
        for (int k = 0; k < Stems.Count; k++)
        {
            StemState s = Stems[k];
            float raw;
            if (!Playing)
            {
                raw = 0.1f + (0.07f * (float)Math.Sin((Wall * 1.3) + k));
                s.Anticipation = 0;
            }
            else if (s.Envelope is { } env)
            {
                raw = LookAhead.At(env, Clock);
                Onset? next = LookAhead.Next(env, Clock);
                s.Anticipation = next is { } n ? 1f - (float)Math.Clamp((n.Time - Clock) / LookAhead.Horizon, 0, 1) : 0f;
                s.NextStrength = next?.Strength ?? 0f;
                ScheduleOnsets(k, env);
            }
            else
            {
                // no take to read ahead in: react to the live level, and fire a burst when it jumps
                raw = input.Stems.Count > k && input.Stems[k].Live >= 0 ? input.Stems[k].Live : input.Master;
                s.Anticipation = 0;
                s.Cooldown -= dt;
                if (raw > (s.Previous * 1.8f) + 0.12f && s.Cooldown <= 0)
                {
                    Burst(k, raw);
                    s.Cooldown = 0.12;
                }
            }

            s.Previous = (s.Previous * 0.7f) + (raw * 0.3f);
            s.Level = Math.Max(raw, s.Level * (float)Math.Exp(-dt * 7));
            s.Flash *= (float)Math.Exp(-dt * 6);
        }
    }

    private void ScheduleOnsets(int k, float[] env)
    {
        foreach (Onset o in LookAhead.Onsets(env, Clock, Clock + LookAhead.Horizon))
        {
            long key = (k * 10_000_000L) + (long)Math.Round(o.Time * 1000);
            if (o.Strength < 0.12f || Incoming.Count >= 48 || !spawned.Add(key)) continue;
            Incoming.Add(new Incoming(k, o.Time, o.Strength));
        }

        if (spawned.Count > 4000) spawned.Clear();
    }

    private void UpdateIncoming()
    {
        for (int i = Incoming.Count - 1; i >= 0; i--)
        {
            Incoming hit = Incoming[i];
            double tau = hit.Time - Clock;
            if (tau <= 0 && !hit.Landed)
            {
                Burst(hit.Stem, hit.Strength);
                hit.Landed = true;
                Incoming[i] = hit;
            }

            if (tau < -0.2 || tau > LookAhead.Horizon + 0.5) Incoming.RemoveAt(i);
        }

        float best = 0f;
        uint colour = 0xFFFFFF;
        foreach (StemState s in Stems)
        {
            float weight = s.Anticipation * Math.Min(1f, 0.4f + (s.NextStrength * 1.5f));
            if (s.NextStrength >= 0.25f && weight > best)
            {
                best = weight;
                colour = s.Colour;
            }
        }

        RingProgress = best;
        RingColour = StemPalette.Lighten(colour, 0.35);
    }

    private void UpdateEnergy(double dt, VisualiserInput input)
    {
        float now = Playing ? (energy is not null ? LookAhead.At(energy, Clock) : Math.Min(1f, input.Master)) : 0.12f;
        EnergyNow = now;
        pastClock += dt;
        while (pastClock >= 1.0 / 30)
        {
            pastClock -= 1.0 / 30;
            past[pastAt] = now;
            pastAt = (pastAt + 1) % past.Length;
        }

        float target = Playing && energy is not null ? LookAhead.Buildup(energy, Clock) : 0f;
        Buildup += (target - Buildup) * (float)Math.Min(1, dt * 10);
    }

    private void UpdateSections(VisualiserInput input)
    {
        if (!Playing || sections is null || sections.Sections.Count == 0)
        {
            Bleed = 0;
            if (!Playing) TitleAlpha = 0;
            return;
        }

        TimedSection? current = sections.Current(Clock);
        string? name = current?.Name;
        if (name != shownSection)
        {
            if (shownSection is not null && name is not null) impact = 1f;
            shownSection = name;
            titleStart = Wall;
        }

        Title = name ?? string.Empty;
        Subtitle = input.Title;
        TitleAlpha = string.IsNullOrEmpty(Title) ? 0 : SongTimeline.TitleAlpha(Wall - titleStart);
        double beat = SecondsPerBar / Math.Max(1, input.BeatsPerBar);
        Bleed = (float)sections.Bleed(Clock, beat);
        TimedSection? upcoming = Bleed > 0 ? sections.Next(Clock) : current;
        if (upcoming is not null) SectionColour = StemPalette.SectionColour(upcoming.Index, theme);
    }

    private void UpdateBands(IReadOnlyList<double>? bands)
    {
        if (bands is null || bands.Count == 0 || !Playing)
        {
            Bands = null;
            return;
        }

        float[] b = Bands is { } old && old.Length == bands.Count ? old : new float[bands.Count];
        for (int i = 0; i < b.Length; i++)
        {
            float fill = (float)Math.Clamp((bands[i] + 70) / 60, 0, 1);
            b[i] = Math.Max(fill, b[i] * 0.85f);
        }

        Bands = b;
    }

    private void AutoAdvance()
    {
        if (!AutoCycle || !Playing || Transition.Active || Transition.Pending is not null) return;
        double? boundary = null;
        if (sections is { Sections.Count: > 0 })
        {
            boundary = sections.Next(Clock)?.Start;
            if (AutoHoldBars > 0)
            {
                // a long section does not keep one scene for ever: the change also comes on a bar line after the hold
                double since = Math.Max(sceneSince, 0);
                double hold = map is null ? since + (AutoHoldBars * SecondsPerBar) : SongPlaces.SecondsAt(map, SongPlaces.BarsAt(map, since) + AutoHoldBars);
                double held = BarLine(Math.Max(hold, Clock + SceneTransition.MinSeconds) - 1e-6);
                if (boundary is not { } next || held < next - (SecondsPerBar / 2)) boundary = held;
            }
        }
        else
        {
            boundary = BarLine(Clock + 0.01, 8);
        }

        if (boundary is not { } at) return;
        double left = at - Clock;
        // start so that the morph lands on the boundary: its length is the time that is left
        if (left > SceneTransition.MaxSeconds || left < SceneTransition.MinSeconds) return;
        if (Transition.Request(Transition.Target + 1, Wall, left))
        {
            sceneNameStart = Wall;
            sceneSince = Clock + left;
        }
    }

    private void UpdateWave(IReadOnlyList<float>? scope)
    {
        if (Playing && scope is { Count: >= WaveLength * 2 })
        {
            // a stable picture: start at a rising zero crossing near the beginning, then take points over the rest
            int span = scope.Count / 2, start = 0;
            for (int i = 1; i < scope.Count - span && i < scope.Count / 2; i++)
            {
                if (scope[i - 1] < 0 && scope[i] >= 0)
                {
                    start = i;
                    break;
                }
            }

            for (int i = 0; i < WaveLength; i++)
            {
                float target = Math.Clamp(scope[start + (i * span / WaveLength)] * 1.6f, -1f, 1f);
                wave[i] += (target - wave[i]) * 0.6f;
            }

            return;
        }

        // no output to read (nothing plays, or the offline picture): a wave that is made of the stems, each with its own pitch, so it moves with the music
        for (int i = 0; i < WaveLength; i++)
        {
            double x = i / (double)(WaveLength - 1);
            double v = 0;
            for (int k = 0; k < Stems.Count; k++) v += Stems[k].Level * Math.Sin(((x * (2.0 + (k * 1.7))) * Math.PI * 2) + (Wall * (2.0 + k)) + k);
            float target = (float)Math.Clamp(v * (1.2 / Math.Sqrt(Math.Max(1, Stems.Count))) * Math.Sin(Math.PI * x), -1, 1);
            wave[i] += (target - wave[i]) * 0.5f;
        }
    }

    private void UpdateSignals(double dt)
    {
        float kick = 0, bass = 0, snare = 0, high = 0, other = 0, any = 0, otherLevel = 0;
        bool lowFound = false, snareFound = false, highFound = false;
        foreach (StemState s in Stems)
        {
            any = Math.Max(any, s.Flash);
            switch (StemRoles.Classify(s.Name))
            {
                case StemRole.Low:
                    lowFound = true;
                    kick = Math.Max(kick, s.Flash);
                    bass = Math.Max(bass, s.Level);
                    break;
                case StemRole.Snare:
                    snareFound = true;
                    snare = Math.Max(snare, s.Flash);
                    break;
                case StemRole.High:
                    highFound = true;
                    high = Math.Max(high, s.Level);
                    snare = Math.Max(snare, s.Flash * 0.5f);
                    break;
                default:
                    other = Math.Max(other, s.Flash);
                    otherLevel = Math.Max(otherLevel, s.Level);
                    break;
            }
        }

        // names that tell nothing: the whole music drives it (hits move the zoom and the ripple, the level moves the turn)
        if (!lowFound)
        {
            kick = any * 0.8f;
            bass = Math.Max(otherLevel * 0.8f, Bands is { Length: > 2 } b ? (b[0] + b[1] + b[2]) / 3f : 0f);
        }

        if (!snareFound && !highFound) snare = other * 0.7f;
        if (!highFound) high = Bands is { Length: > 4 } hb ? (hb[^1] + hb[^2] + hb[^3]) / 3f : EnergyNow * 0.5f;
        impact *= (float)Math.Exp(-dt * 1.5);
        float mid = Bands is { Length: > 6 } mb ? (mb[mb.Length / 3] + mb[mb.Length / 2] + mb[(mb.Length * 2) / 3]) / 3f : otherLevel;
        mid = Math.Max(mid, otherLevel * 0.6f);
        float treble = Math.Min(1f, high);
        float follow = 1f - (float)Math.Exp(-dt * 1.2);   // the slow versions follow over about a second
        bassAtt += (Math.Min(1f, bass) - bassAtt) * follow;
        midAtt += (Math.Min(1f, mid) - midAtt) * follow;
        trebleAtt += (treble - trebleAtt) * follow;
        Signals = new FeedbackSignals
        {
            Mid = Math.Min(1f, mid),
            Treble = treble,
            BassAtt = bassAtt,
            MidAtt = midAtt,
            TrebleAtt = trebleAtt,
            Kick = Math.Min(1f, kick),
            Bass = Math.Min(1f, bass),
            Snare = Math.Min(1f, snare),
            High = Math.Min(1f, high),
            Energy = EnergyNow,
            Buildup = Buildup,
            Bleed = Bleed,
            Impact = impact,
        };
    }

    private void Burst(int stem, float strength)
    {
        if (stem >= 0 && stem < Stems.Count) Stems[stem].Flash = Math.Min(1f, Stems[stem].Flash + 0.6f + strength);
        (float ax, float ay) = Anchor(Math.Max(0, stem), 0.2f);
        uint colour = stem >= 0 && stem < Stems.Count ? Stems[stem].Colour : 0xFFFFFF;
        int count = 6 + (int)(strength * 14);
        for (int i = 0; i < Sparks.Length && count > 0; i++)
        {
            if (Sparks[i].Life > 0) continue;
            double a = random.NextDouble() * Math.PI * 2;
            float speed = 0.25f + ((float)random.NextDouble() * 0.6f * (0.5f + strength));
            Sparks[i] = new Spark
            {
                X = ax,
                Y = ay,
                Vx = (float)Math.Cos(a) * speed,
                Vy = (float)Math.Sin(a) * speed,
                Life = 0.5f + ((float)random.NextDouble() * 0.5f),
                Size = 0.006f + (strength * 0.01f),
                Colour = colour,
            };
            Sparks[i].Span = Sparks[i].Life;
            count--;
        }
    }

    private void UpdateSparks(float dt)
    {
        for (int i = 0; i < Sparks.Length; i++)
        {
            if (Sparks[i].Life <= 0) continue;
            ref Spark s = ref Sparks[i];
            s.Life -= dt;
            s.X += s.Vx * dt;
            s.Y += s.Vy * dt;
            float drag = 1f - Math.Min(1f, 2.2f * dt);
            s.Vx *= drag;
            s.Vy *= drag;
        }
    }
}
