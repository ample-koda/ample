using System.Windows.Controls.Primitives;

namespace Ample.Stairway.Tests;

/// <summary>The glow of the Fuse and Pulse buttons: it runs only while the mode is on, and stands still under reduced motion.</summary>
public sealed class ModeGlowTests
{
    private static void OnSta(Action work)
    {
        Exception? failed = null;
        WpfThread.Run(() =>
        {
            try { work(); }
            catch (Exception ex) { failed = ex; }
        });
        if (failed is not null) throw new InvalidOperationException("the STA work failed", failed);
    }

    [Theory]
    [InlineData(GlowKind.Fuse)]
    [InlineData(GlowKind.Pulse)]
    public void The_glow_starts_with_the_mode_and_stops_when_it_goes_off(GlowKind kind) => OnSta(() =>
    {
        ModeGlow.ReducedMotionOverride = false;
        ToggleButton button = new() { IsChecked = false };
        ModeGlow.Attach(button, kind);
        Assert.False(ModeGlow.IsGlowing(button));
        button.IsChecked = true;
        Assert.True(ModeGlow.IsGlowing(button));
        Assert.False(ModeGlow.IsAnimating(button), "nothing plays: the glow stands still");
        if (kind == GlowKind.Fuse) ModeGlow.SetLevel(button, 0.5);
        else ModeGlow.OnBeat(button, onBar: true, TimeSpan.FromSeconds(0.5));
        Assert.True(ModeGlow.IsAnimating(button), "the music moves it");
        ModeGlow.Idle(button);
        Assert.False(ModeGlow.IsAnimating(button), "and it stands still again when the music stops");
        Assert.NotNull(button.Background);
        button.IsChecked = false;
        Assert.False(ModeGlow.IsGlowing(button));
        Assert.False(ModeGlow.IsAnimating(button));
        button.IsChecked = true;
        button.IsEnabled = false;   // Pulse greyed while Fuse is off: no glow on a button that cannot be pressed
        Assert.False(ModeGlow.IsGlowing(button));
        ModeGlow.ReducedMotionOverride = null;
    });

    [Theory]
    [InlineData(GlowKind.Fuse)]
    [InlineData(GlowKind.Pulse)]
    public void With_reduced_motion_the_glow_is_a_still_picture(GlowKind kind) => OnSta(() =>
    {
        ModeGlow.ReducedMotionOverride = true;
        ToggleButton button = new();
        ModeGlow.Attach(button, kind);
        button.IsChecked = true;
        Assert.True(ModeGlow.IsGlowing(button), "the glow is there");
        Assert.False(ModeGlow.IsAnimating(button), "and it does not move");
        button.IsChecked = false;
        Assert.False(ModeGlow.IsGlowing(button));
        ModeGlow.ReducedMotionOverride = null;
    });
}
