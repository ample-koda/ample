using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Ample.Stairway;

/// <summary>Which glow a play mode button has.</summary>
public enum GlowKind
{
    /// <summary>Fuse: a warm flicker, orange to red, like embers in the sun.</summary>
    Fuse,

    /// <summary>Pulse: teal and green that swells and fades like a heartbeat or a sonar ping.</summary>
    Pulse,
}

/// <summary>
/// The glow behind the Fuse and Pulse buttons while their mode is on. It is a WPF animation on the opacity and the gradient of a brush only (the composition thread runs it: no timer, no redraw
/// of the window, nothing on the audio thread) and it stops when the mode goes off. With reduced motion in Windows (<see cref="SystemParameters.ClientAreaAnimation"/> off) the glow is a still
/// picture. The colours are resources of the theme (<c>FuseGlowHot</c>, <c>FuseGlowWarm</c>, <c>PulseGlowTeal</c>, <c>PulseGlowGreen</c> in App.xaml), with the colours below as the fallback.
/// </summary>
public static class ModeGlow
{
    /// <summary>The period of the Fuse flicker.</summary>
    public static readonly TimeSpan FusePeriod = TimeSpan.FromSeconds(2.0);

    /// <summary>The period of the Pulse heartbeat (one beat a second).</summary>
    public static readonly TimeSpan PulsePeriod = TimeSpan.FromSeconds(1.0);

    private static readonly ConditionalWeakTable<ToggleButton, Running> State = [];

    /// <summary>Gets or sets whether motion is reduced (set by a test; null reads the setting of Windows).</summary>
    public static bool? ReducedMotionOverride { get; set; }

    /// <summary>Gets whether motion is reduced: the glow then stands still.</summary>
    public static bool ReducedMotion => ReducedMotionOverride ?? !SystemParameters.ClientAreaAnimation;

    /// <summary>Makes a button glow while it is checked (and enabled).</summary>
    /// <param name="button">The button.</param>
    /// <param name="kind">Which glow.</param>
    public static void Attach(ToggleButton button, GlowKind kind)
    {
        ArgumentNullException.ThrowIfNull(button);
        void Update()
        {
            if (button.IsChecked == true && button.IsEnabled) Start(button, kind);
            else Stop(button);
        }

        button.Checked += (_, _) => Update();
        button.Unchecked += (_, _) => Update();
        button.IsEnabledChanged += (_, _) => Update();
        Update();
    }

    /// <summary>Whether the music drives the glow of the button now.</summary>
    /// <param name="button">The button.</param>
    /// <returns>True after a beat or a level was given and before <see cref="Idle"/>.</returns>
    public static bool IsMusical(ToggleButton button) => State.TryGetValue(button, out Running? r) && r.Musical;

    /// <summary>The Pulse glow swells on a beat of the song (stronger on the first beat of a bar) and fades by the next one. Called at the 24 Hz tick when a new beat starts.</summary>
    /// <param name="button">The Pulse button.</param>
    /// <param name="onBar">Whether the beat opens a bar.</param>
    /// <param name="beat">How long the beat lasts.</param>
    public static void OnBeat(ToggleButton button, bool onBar, TimeSpan beat)
    {
        if (!State.TryGetValue(button, out Running? r) || r.Kind != GlowKind.Pulse || !r.Animated || r.Brush is not Brush brush) return;
        r.Musical = true;
        double length = Math.Clamp(beat.TotalSeconds, 0.2, 2.0);
        DoubleAnimationUsingKeyFrames swell = new() { Duration = TimeSpan.FromSeconds(length) };
        swell.KeyFrames.Add(new EasingDoubleKeyFrame(GlowMusic.SwellTop(onBar), KeyTime.FromPercent(0.2), new SineEase { EasingMode = EasingMode.EaseOut }));
        swell.KeyFrames.Add(new EasingDoubleKeyFrame(0.25, KeyTime.FromPercent(1.0), new SineEase { EasingMode = EasingMode.EaseIn }));
        Timeline.SetDesiredFrameRate(swell, 30);
        brush.BeginAnimation(Brush.OpacityProperty, swell);
    }

    /// <summary>The Fuse fire burns with the (smoothed) level of the music. Called at the 24 Hz tick; a small change does nothing.</summary>
    /// <param name="button">The Fuse button.</param>
    /// <param name="level">The smoothed level, 0 to 1.</param>
    public static void SetLevel(ToggleButton button, double level)
    {
        if (!State.TryGetValue(button, out Running? r) || r.Kind != GlowKind.Fuse || !r.Animated || r.Brush is not Brush brush) return;
        if (r.Musical && Math.Abs(level - r.Level) < 0.04) return;
        r.Musical = true;
        r.Level = level;
        DoubleAnimation to = new(GlowMusic.FireOpacity(level), TimeSpan.FromMilliseconds(160)) { EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut } };
        Timeline.SetDesiredFrameRate(to, 30);
        brush.BeginAnimation(Brush.OpacityProperty, to);
    }

    /// <summary>Nothing plays: the glow goes back to its idle animation.</summary>
    /// <param name="button">The button.</param>
    public static void Idle(ToggleButton button)
    {
        if (!State.TryGetValue(button, out Running? r) || !r.Musical) return;
        Start(button, r.Kind);   // a new brush with the idle loops
    }

    /// <summary>Gets whether the glow of the button runs an animation now (false when it stands still, for reduced motion, or is off).</summary>
    /// <param name="button">The button.</param>
    /// <returns>True when a brush is animated.</returns>
    public static bool IsAnimating(ToggleButton button) => State.TryGetValue(button, out Running? r) && r.Animated;

    /// <summary>Gets whether the button shows a glow at all (still or moving).</summary>
    /// <param name="button">The button.</param>
    /// <returns>True when the glow is on.</returns>
    public static bool IsGlowing(ToggleButton button) => State.TryGetValue(button, out Running? r) && r.Brush is not null;

    private static void Start(ToggleButton button, GlowKind kind)
    {
        Stop(button);
        Brush brush;
        bool animated = !ReducedMotion;
        if (kind == GlowKind.Fuse)
        {
            GradientStopCollection stops =
            [
                new GradientStop(Colour(button, "FuseGlowHot", Color.FromRgb(0xFF, 0x4A, 0x1C)), 0.0),
                new GradientStop(Colour(button, "FuseGlowWarm", Color.FromRgb(0xFF, 0xB3, 0x2E)), 1.0),
            ];
            LinearGradientBrush fire = new(stops, 0) { Opacity = 0.55 };
            if (animated)
            {
                // a slow flicker: the opacity rises and falls, and the hot stop drifts a little, so the colour seems to lick upward
                fire.BeginAnimation(Brush.OpacityProperty, Loop(0.45, 0.85, FusePeriod));
                stops[0].BeginAnimation(GradientStop.OffsetProperty, Loop(0.0, 0.45, TimeSpan.FromSeconds(FusePeriod.TotalSeconds * 1.3)));
            }

            brush = fire;
        }
        else
        {
            RadialGradientBrush ping = new()
            {
                GradientStops =
                [
                    new GradientStop(Colour(button, "PulseGlowGreen", Color.FromRgb(0x3D, 0xF2, 0x8C)), 0.0),
                    new GradientStop(Colour(button, "PulseGlowTeal", Color.FromRgb(0x1F, 0xD6, 0xC8)), 0.7),
                    new GradientStop(Color.FromArgb(0, 0x1F, 0xD6, 0xC8), 1.0),
                ],
                Opacity = 0.6,
            };
            if (animated)
            {
                // a heartbeat: a quick swell in a quarter of the beat, then a slow fade
                DoubleAnimationUsingKeyFrames beat = new() { Duration = PulsePeriod, RepeatBehavior = RepeatBehavior.Forever };
                beat.KeyFrames.Add(new EasingDoubleKeyFrame(0.25, KeyTime.FromPercent(0.0)));
                beat.KeyFrames.Add(new EasingDoubleKeyFrame(0.9, KeyTime.FromPercent(0.25), new SineEase { EasingMode = EasingMode.EaseOut }));
                beat.KeyFrames.Add(new EasingDoubleKeyFrame(0.25, KeyTime.FromPercent(1.0), new SineEase { EasingMode = EasingMode.EaseIn }));
                Timeline.SetDesiredFrameRate(beat, 30);
                ping.BeginAnimation(Brush.OpacityProperty, beat);
                ping.BeginAnimation(RadialGradientBrush.RadiusXProperty, Loop(0.5, 0.8, PulsePeriod));
            }

            brush = ping;
        }

        Border glow = HostOf(button);
        glow.Background = brush;
        glow.Visibility = Visibility.Visible;
        State.AddOrUpdate(button, new Running(brush, animated, kind));
    }

    private static void Stop(ToggleButton button)
    {
        if (!State.TryGetValue(button, out Running? running)) return;
        State.Remove(button);
        if (running.Animated)
        {
            running.Brush?.BeginAnimation(Brush.OpacityProperty, null);
            if (running.Brush is LinearGradientBrush fire) foreach (GradientStop stop in fire.GradientStops) stop.BeginAnimation(GradientStop.OffsetProperty, null);
            if (running.Brush is RadialGradientBrush ping) ping.BeginAnimation(RadialGradientBrush.RadiusXProperty, null);
        }

        if (button.Content is Grid { Tag: GlowHostTag } host && host.Children[0] is Border glow)
        {
            glow.Background = null;
            glow.Visibility = Visibility.Collapsed;
        }
    }

    private const string GlowHostTag = "mode-glow-host";

    // the template of the button paints its own checked state over its Background, so the glow is a layer inside the button, behind the icon and the text
    private static Border HostOf(ToggleButton button)
    {
        if (button.Content is Grid { Tag: GlowHostTag } existing && existing.Children[0] is Border found) return found;
        object? inner = button.Content;
        button.Content = null;
        Border glow = new() { CornerRadius = new CornerRadius(3), Margin = new Thickness(-6, -3, -6, -3), IsHitTestVisible = false, Visibility = Visibility.Collapsed };
        Grid host = new() { Tag = GlowHostTag };
        host.Children.Add(glow);
        if (inner is UIElement element) host.Children.Add(element);
        else if (inner is not null) host.Children.Add(new ContentPresenter { Content = inner });
        button.Content = host;
        return glow;
    }

    private static DoubleAnimation Loop(double from, double to, TimeSpan period)
    {
        DoubleAnimation animation = new(from, to, TimeSpan.FromSeconds(period.TotalSeconds / 2))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(animation, 30);   // a glow needs no more than this
        return animation;
    }

    private static Color Colour(FrameworkElement owner, string key, Color fallback) => owner.TryFindResource(key) is Color c ? c : fallback;

    private sealed class Running(Brush? brush, bool animated, GlowKind kind)
    {
        public Brush? Brush { get; } = brush;

        public bool Animated { get; } = animated;

        public GlowKind Kind { get; } = kind;

        /// <summary>Gets or sets whether the music drives the glow now (a swell on each beat, a level for the fire) instead of the idle loop.</summary>
        public bool Musical { get; set; }

        public double Level { get; set; } = -1;
    }
}
