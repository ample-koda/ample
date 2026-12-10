using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The light of the chosen Fuse or Pulse segment of the mode switch (owner, 2026-12-08; it replaces the old fire and heartbeat glow).</summary>
public sealed class ModeFxTests
{
    [Theory]
    [InlineData(false, true, false, false, ModeFxState.Off)]       // not chosen
    [InlineData(true, false, true, true, ModeFxState.Off)]        // Build has no light
    [InlineData(true, true, false, false, ModeFxState.Armed)]     // chosen, idle or paused
    [InlineData(true, true, true, false, ModeFxState.Starting)]   // Play pressed, no sound yet
    [InlineData(true, true, false, true, ModeFxState.Running)]
    [InlineData(true, true, true, true, ModeFxState.Running)]     // playing wins
    public void The_state_follows_the_choice_and_the_transport(bool chosen, bool lit, bool starting, bool playing, ModeFxState expected) =>
        Assert.Equal(expected, ModeFx.StateOf(chosen, lit, starting, playing));

    [Fact]
    public void The_running_pulse_is_one_beat_long()
    {
        Assert.Equal(TimeSpan.FromSeconds(0.5), ModeFx.Beat(120));
        Assert.Equal(TimeSpan.FromSeconds(1), ModeFx.Beat(60));
        Assert.Equal(TimeSpan.FromSeconds(0.5), ModeFx.Beat(double.NaN));   // no tempo: 120
        Assert.Equal(TimeSpan.FromSeconds(0.2), ModeFx.Beat(10_000));     // held to a sane range
    }

    [Fact]
    public void The_sound_drives_the_orbit_and_the_scope_by_the_owners_numbers()
    {
        Assert.Equal(1.275, OrbitLook.TurnsIn(1, 0.5), 9);   // (0.35 + 2.2) turns a second
        Assert.Equal(0.035, OrbitLook.TurnsIn(0, 0.1), 9);
        Assert.Equal(0.3, OrbitLook.LightAt(0), 9);
        Assert.Equal(1.0, OrbitLook.LightAt(1), 9);
        Assert.Equal(0.15, OrbitLook.TintAt(0), 9);
        Assert.Equal(0.6, OrbitLook.TintAt(1), 9);
        Assert.Equal(0.06, ScopeLook.ScaleOf(ModeFxState.Armed));
        Assert.Equal(0.3, ScopeLook.ScaleOf(ModeFxState.Starting));
        Assert.Equal(1.0, ScopeLook.ScaleOf(ModeFxState.Running));
        Assert.Equal(0.0, ScopeLook.ScaleOf(ModeFxState.Off));
        Assert.Equal(1.0, OrbitLook.AlphaAt(OrbitLook.Audio, 0.82), 9);   // the light's peak
        Assert.Equal(0.0, OrbitLook.AlphaAt(OrbitLook.Audio, 0.3), 9);
        Assert.Equal(17.0, ScopeLook.PointAt(10, 0, 1, 100, 34).Y, 9);   // silence is the middle line
    }

    [Fact]
    public void The_orbit_turns_on_its_own_until_it_plays_then_the_sound_turns_it()
    {
        OnSegment((segment, _) =>
        {
            OrbitLook look = new(OrbitLook.Audio, audio: true);
            ModeFx.Attach(segment, ModeFx.FuseColor, look);
            Grid host = (Grid)segment.Template.FindName("FxHost", segment);
            Assert.True(host.Children.Count > 0 && host.ClipToBounds && !host.IsHitTestVisible);
            Assert.False(ModeFx.Moving(segment));
            Assert.False(ModeFx.WantsLevel(segment), "off: no work per frame");
            ModeFx.Set(segment, ModeFxState.Armed, 120);
            Assert.True(ModeFx.Moving(segment), "armed turns on a storyboard");
            ModeFx.Set(segment, ModeFxState.Starting, 120);
            Assert.True(ModeFx.Moving(segment));
            ModeFx.Set(segment, ModeFxState.Running, 120);
            Assert.False(ModeFx.Moving(segment), "playing: no storyboard, the sound turns it");
            Assert.True(ModeFx.WantsLevel(segment));
            ModeFx.Level(segment, 1, 0.5);
            Assert.Equal(459 % 360, look.Angle, 6);
            Assert.Equal(1.0, look.LightOpacity, 6);
            Assert.Equal(0.6, look.TintOpacity, 6);
            ModeFx.Level(segment, 0, 0.1);
            Assert.Equal(0.3, look.LightOpacity, 6);
            Assert.Equal(0.15, look.TintOpacity, 6);
            ModeFx.Suspend(segment, true);
            Assert.False(ModeFx.WantsLevel(segment), "a minimised window does no work per frame");
            ModeFx.Suspend(segment, false);
            ModeFx.ReducedMotionOverride = true;
            Assert.False(ModeFx.WantsLevel(segment), "animations off in Windows: a still tint");
            ModeFx.Set(segment, ModeFxState.Armed, 120);
            Assert.False(ModeFx.Moving(segment));
        });
    }

    [Fact]
    public void The_scope_draws_the_last_levels_in_place_scaled_by_the_state()
    {
        OnSegment((segment, host) =>
        {
            ScopeLook look = new();
            ModeFx.Attach(segment, ModeFx.PulseColor, look);
            IReadOnlyList<Point> points = look.Points;
            Assert.Equal(ScopeLook.Count, points.Count);
            ModeFx.Set(segment, ModeFxState.Running, 120);
            Assert.False(ModeFx.Moving(segment), "the scope runs on the level feed, not a clock");
            for (int i = 0; i < ScopeLook.Count; i++) ModeFx.Level(segment, i % 5 == 0 ? 1 : 0.2, 1 / 60.0);
            Assert.Same(points, look.Points);   // the same collection, changed in place
            Grid fx = (Grid)segment.Template.FindName("FxHost", segment);
            double w = fx.ActualWidth, h = fx.ActualHeight;
            // 50 levels fill the line in the order they came: the newest (the 50th, 0.2) at the right, a loud one (the 46th) four points before it
            Assert.Equal(ScopeLook.PointAt(49, 0.2, 1, w, h), points[49]);
            Assert.Equal(ScopeLook.PointAt(45, 1, 1, w, h), points[45]);
            ModeFx.Level(segment, 1, 1 / 60.0);
            Assert.Equal(ScopeLook.PointAt(49, 1, 1, w, h), points[49]);   // one more: the line moves one point to the left
            Assert.Equal(ScopeLook.PointAt(44, 1, 1, w, h), points[44]);
            ModeFx.Set(segment, ModeFxState.Armed, 120);
            double reach = points.Max(p => Math.Abs(p.Y - (h / 2)));
            Assert.True(reach <= (0.06 * 14 / 34 * h) + 1e-9, "armed: a small line (" + reach + ")");
            Assert.True(reach > 0, "armed still shows the sound");
            ModeFx.Set(segment, ModeFxState.Off, 120);
            Assert.False(ModeFx.WantsLevel(segment));
        });
    }

    [Fact]
    public void The_build_segment_fills_with_the_progress_then_moves_a_band_then_rests()
    {
        OnSegment((segment, _) =>
        {
            BuildFx.Attach(segment);
            Assert.True(double.IsNaN(BuildFx.Shown(segment)!.Value));
            BuildFx.Show(segment, 0.37);
            Assert.Equal(0.37, BuildFx.Shown(segment));
            BuildFx.Show(segment, null);
            Assert.Null(BuildFx.Shown(segment));
            BuildFx.Show(segment, double.NaN);
            Assert.True(double.IsNaN(BuildFx.Shown(segment)!.Value));
        });
    }

    [Fact]
    public void A_waiting_build_turns_the_chosen_segment_to_the_accent_and_back()
    {
        OnSegment((segment, _) =>
        {
            segment.IsChecked = true;
            segment.Content = new TextBlock { Text = "Build" };
            segment.UpdateLayout();
            Border face = (Border)segment.Template.FindName("Face", segment);
            Brush chosen = face.Background;
            BuildFx.Attach(segment);
            BuildFx.Show(segment, null);
            // the mock's .bld.anim: the accent at 0.42 over 0.16 on the plain segment back, in place of the chosen fill, no border
            DrawingGroup layers = (DrawingGroup)((DrawingBrush)face.Background).Drawing;
            Color pink = ((SolidColorBrush)Application.Current.FindResource("BarButtonOnBorder")).Color;
            GradientStopCollection tint = ((LinearGradientBrush)((GeometryDrawing)layers.Children[1]).Brush).GradientStops;
            Assert.Equal(Color.FromArgb(0x6B, pink.R, pink.G, pink.B), tint[0].Color);
            Assert.Equal(Color.FromArgb(0x29, pink.R, pink.G, pink.B), tint[1].Color);
            Assert.Equal(default, face.BorderThickness);
            Assert.NotNull(((UIElement)segment.Content).Effect);
            BuildFx.Show(segment, 0.5);
            Assert.Same(chosen, face.Background);
            Assert.Null(((UIElement)segment.Content).Effect);
        });
    }

    // a shown segment with the bar's style on the WPF thread; motion on unless the check sets it
    private static void OnSegment(Action<ToggleButton, Window> check)
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            Window? win = null;
            bool? was = ModeFx.ReducedMotionOverride;
            try
            {
                ModeFx.ReducedMotionOverride = false;
                ToggleButton segment = new() { Content = "Fuse", Style = (Style)Application.Current.FindResource("BarSegment") };
                win = new Window { Width = 200, Height = 80, Content = segment, ShowActivated = false, Left = -2000, Top = -2000 };
                win.Show();
                WpfThread.PumpUntil(() => segment.ActualWidth > 0, leastMs: 0, limitMs: 10_000);
                check(segment, win);
            }
            catch (Exception exception) { failure = exception; }
            finally
            {
                ModeFx.ReducedMotionOverride = was;
                win?.Close();
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
