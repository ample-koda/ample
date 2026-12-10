using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Ample.Serendipity;

/// <summary>What the chosen segment of the mode switch shows.</summary>
public enum ModeFxState
{
    /// <summary>The segment is not chosen (or it is Build): nothing.</summary>
    Off,

    /// <summary>Chosen, nothing plays (or paused): a slow breathing glow.</summary>
    Armed,

    /// <summary>Play was pressed and the sound is not there yet (build, warm-up): a light band sweeps across, the glow is faster.</summary>
    Starting,

    /// <summary>It plays: stripes flow and the glow pulses on the beat.</summary>
    Running,
}

/// <summary>A look of the mode light: its layers, made once per segment, and one storyboard per state.</summary>
public interface IModeFxLook
{
    /// <summary>Makes the layers in the host grid of a segment (frozen brushes, transforms to animate).</summary>
    /// <param name="host">The grid over the segment face (clipped, not hit-tested).</param>
    /// <param name="color">The colour of the mode.</param>
    void Build(Grid host, Color color);

    /// <summary>Sets the still part of a state (opacities) and gives its storyboard, or null for a still state.</summary>
    /// <param name="state">The state.</param>
    /// <param name="beat">The time of one beat.</param>
    /// <param name="still">Whether motion is reduced (a still tint).</param>
    /// <returns>The storyboard to run, or null.</returns>
    Storyboard? Enter(ModeFxState state, TimeSpan beat, bool still);

    /// <summary>Gets whether the look follows the sound while it plays (it then gets <see cref="Level"/> at each UI frame).</summary>
    bool WantsLevel => false;

    /// <summary>The level of what plays (0 to 1, the peak of the meter at this UI frame) and the seconds since the last call; called in every lit state.</summary>
    /// <param name="level">The level.</param>
    /// <param name="seconds">The seconds since the last frame.</param>
    void Level(double level, double seconds)
    {
    }
}

/// <summary>
/// The light of the chosen Fuse or Pulse segment (owner's mock 2026-12-08; it replaces the old fire and heartbeat glow). Each segment gets the layers of
/// its look once in the <c>FxHost</c> grid of its template (Fuse: an orbit round the edge, Pulse: a heartbeat line; ModeFxLooks.cs), brushes frozen; a state
/// runs one storyboard on opacities and transforms only, so the composition does the work and nothing is made per frame. With
/// "Show animations in Windows" off the chosen segment is a still tint. A minimised window stops the storyboards.
/// </summary>
public static class ModeFx
{
    private static readonly ConditionalWeakTable<ToggleButton, Lit> All = [];


    /// <summary>The Fuse colour (blue).</summary>
    public static readonly Color FuseColor = Color.FromRgb(70, 165, 255);

    /// <summary>The Pulse colour (green).</summary>
    public static readonly Color PulseColor = Color.FromRgb(90, 225, 130);

    /// <summary>Gets or sets whether motion is reduced (set by a test; null reads the setting of Windows).</summary>
    public static bool? ReducedMotionOverride { get; set; }

    /// <summary>Gets whether motion is reduced: the chosen segment is then a still tint.</summary>
    public static bool ReducedMotion => ReducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>The time of one beat at a tempo: 60 / tempo seconds, 0.5 s at 120 BPM.</summary>
    /// <param name="tempo">Beats per minute.</param>
    /// <returns>The beat time, held between 0.2 s and 2 s.</returns>
    public static TimeSpan Beat(double tempo) => TimeSpan.FromSeconds(Math.Clamp(60 / (double.IsFinite(tempo) && tempo > 0 ? tempo : 120), 0.2, 2));

    /// <summary>The state of a segment: only the chosen Fuse or Pulse segment lights; playing beats starting beats armed.</summary>
    /// <param name="chosen">Whether the segment is the chosen mode.</param>
    /// <param name="lit">Whether the segment has a light at all (Fuse and Pulse do, Build does not).</param>
    /// <param name="starting">Whether Play was pressed and nothing sounds yet.</param>
    /// <param name="playing">Whether it plays (not paused).</param>
    /// <returns>The state.</returns>
    public static ModeFxState StateOf(bool chosen, bool lit, bool starting, bool playing) =>
        !chosen || !lit ? ModeFxState.Off : playing ? ModeFxState.Running : starting ? ModeFxState.Starting : ModeFxState.Armed;

    /// <summary>The period of the moving part of a look in a state: slow when armed, faster when starting, one beat when playing.</summary>
    /// <param name="state">The state.</param>
    /// <param name="armed">The period when armed.</param>
    /// <param name="starting">The period when starting.</param>
    /// <param name="beat">The time of one beat.</param>
    /// <returns>The period.</returns>
    public static TimeSpan Period(ModeFxState state, TimeSpan armed, TimeSpan starting, TimeSpan beat) =>
        state switch { ModeFxState.Running => beat, ModeFxState.Starting => starting, _ => armed };

    /// <summary>Gives a segment its layers (once its template is there).</summary>
    /// <param name="segment">The segment.</param>
    /// <param name="color">Its colour.</param>
    /// <param name="look">The look.</param>
    public static void Attach(ToggleButton segment, Color color, IModeFxLook look)
    {
        ArgumentNullException.ThrowIfNull(segment);
        ArgumentNullException.ThrowIfNull(look);
        if (All.TryGetValue(segment, out _)) return;
        segment.ApplyTemplate();
        if (segment.Template?.FindName("FxHost", segment) is not Grid host) return;
        host.ClipToBounds = true;   // the layers move past the edges (the grid holds no text)
        host.IsHitTestVisible = false;
        look.Build(host, color);
        System.Windows.Media.Effects.DropShadowEffect glow = new() { Color = color, BlurRadius = 6, ShadowDepth = 0, Opacity = 0.9 };
        glow.Freeze();
        All.Add(segment, new Lit(host, look, segment.Content as UIElement, glow));
    }

    /// <summary>Sets what a segment shows; the same state again changes nothing.</summary>
    /// <param name="segment">The segment.</param>
    /// <param name="state">The state.</param>
    /// <param name="tempo">The tempo of the song (the beat of the running pulse).</param>
    public static void Set(ToggleButton segment, ModeFxState state, double tempo)
    {
        if (!All.TryGetValue(segment, out Lit? layers)) return;
        layers.Show(state, Beat(tempo), ReducedMotion);
    }

    /// <summary>Stops or restarts every storyboard (a minimised window shows nothing, so it moves nothing).</summary>
    /// <param name="segment">The segment.</param>
    /// <param name="suspended">True to stop.</param>
    public static void Suspend(ToggleButton segment, bool suspended)
    {
        if (All.TryGetValue(segment, out Lit? layers)) layers.Suspend(suspended);
    }

    /// <summary>Gives the level of what plays to a segment whose look follows the sound (lit, not suspended).</summary>
    /// <param name="segment">The segment.</param>
    /// <param name="level">The level, 0 to 1.</param>
    /// <param name="seconds">The seconds since the last frame.</param>
    public static void Level(ToggleButton segment, double level, double seconds)
    {
        if (All.TryGetValue(segment, out Lit? lit) && lit.Fed && !ReducedMotion) lit.Look.Level(Math.Clamp(level, 0, 1), seconds);
    }

    /// <summary>Gets whether a segment wants the level now (it is lit and not suspended, motion is on and its look follows the sound).</summary>
    /// <param name="segment">The segment.</param>
    /// <returns>True when <see cref="Level"/> should be called at each frame.</returns>
    public static bool WantsLevel(ToggleButton segment) => All.TryGetValue(segment, out Lit? lit) && lit.Fed && !ReducedMotion;

    /// <summary>Gets the state a segment shows (for a test).</summary>
    /// <param name="segment">The segment.</param>
    /// <returns>The state, or Off when it has no layers.</returns>
    public static ModeFxState Shown(ToggleButton segment) => All.TryGetValue(segment, out Lit? layers) ? layers.State : ModeFxState.Off;

    /// <summary>Gets whether a storyboard of the segment runs (for a test).</summary>
    /// <param name="segment">The segment.</param>
    /// <returns>True while one runs.</returns>
    public static bool Moving(ToggleButton segment) => All.TryGetValue(segment, out Lit? layers) && layers.Moving;

    // a segment with its look: runs the storyboard of the state it shows, one at a time
    private sealed class Lit(Grid host, IModeFxLook look, UIElement? label, System.Windows.Media.Effects.Effect glow)
    {
        private Storyboard? running;
        private TimeSpan beat;
        private bool suspended;

        public ModeFxState State { get; private set; } = ModeFxState.Off;

        public IModeFxLook Look => look;

        public bool Moving => running is not null && !suspended;

        public bool Fed => State != ModeFxState.Off && !suspended && look.WantsLevel;

        public void Show(ModeFxState state, TimeSpan beatNow, bool still)
        {
            if (state == State && (state != ModeFxState.Running || beatNow == beat)) return;
            State = state;
            beat = beatNow;
            if (label is not null) label.Effect = state == ModeFxState.Off ? null : glow;   // the name glows in the colour of the mode, above the light
            running?.Stop(host);
            running?.Remove(host);
            running = look.Enter(state, beatNow, still);
            if (running is not null && !suspended) running.Begin(host, true);
        }

        public void Suspend(bool now)
        {
            if (suspended == now) return;
            suspended = now;
            if (running is null) return;
            if (now) running.Pause(host);
            else running.Resume(host);
        }
    }
}
