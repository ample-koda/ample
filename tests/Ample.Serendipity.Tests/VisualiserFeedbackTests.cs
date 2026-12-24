using System.IO;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The feedback of the Visualiser: the warp maths, the signals of the music, the colour, the pixel buffer and the scenes that live on it (no window needed).</summary>
public sealed class VisualiserFeedbackTests
{
    private static VisualiserEngine Warm(float level = 0.8f, SongTimeline? sections = null, double start = 2.0)
    {
        VisualiserEngine e = new();
        float[] env = [.. Enumerable.Repeat(level, 4000)];
        VisualiserInput input = new()
        {
            Playing = true,
            Heard = start,
            Stems = [new StemFeed { Name = "kick", Envelope = env }, new StemFeed { Name = "snare", Envelope = env }, new StemFeed { Name = "lead", Envelope = env }],
            Bands = [.. Enumerable.Repeat(-30.0, 24)],
            SecondsPerBar = 2,
            Sections = sections,
        };
        for (int i = 0; i < 20; i++)
        {
            input.Heard += 0.016;
            e.Update(0.016, input);
        }

        return e;
    }

    [Fact]
    public void There_are_at_least_four_new_scenes_with_names_of_their_own_and_every_scene_has_a_recipe()
    {
        Assert.Equal(VisualiserEngine.SceneCount, VisualiserScenes.Names.Length);
        Assert.True(VisualiserScenes.Names.Length >= 8);
        Assert.Equal(VisualiserScenes.Names.Length, VisualiserScenes.Names.Distinct().Count());
        Assert.DoesNotContain(VisualiserScenes.Names, n => n.Contains("milk", StringComparison.OrdinalIgnoreCase));
        for (int s = 0; s < VisualiserScenes.Names.Length; s++)
        {
            FeedbackRecipe r = VisualiserScenes.Recipe(s);
            Assert.InRange(r.Decay, 0.5f, 0.99f);
            Assert.True(r.Opacity > 0f);
        }

        Assert.Equal(MirrorMode.Kaleidoscope, VisualiserScenes.Recipe(5).Mirror);
        Assert.Contains(Enumerable.Range(4, 5), s => VisualiserScenes.Recipe(s).Mirror == MirrorMode.Vertical);
        Assert.Contains(Enumerable.Range(4, 5), s => VisualiserScenes.Recipe(s).Mirror == MirrorMode.Quad);
    }

    [Fact]
    public void Any_two_scenes_morph_into_each_other_without_a_number_that_is_not_one()
    {
        VisualiserEngine e = Warm();
        Mark[][] scenes = [.. Enumerable.Range(0, VisualiserEngine.SceneCount).Select(_ => new Mark[VisualiserEngine.MarkCount])];
        for (int s = 0; s < scenes.Length; s++) VisualiserScenes.Fill(s, e, scenes[s]);
        Mark[] mixed = new Mark[VisualiserEngine.MarkCount];
        for (int a = 0; a < scenes.Length; a++)
        {
            Assert.Contains(scenes[a], m => m.Alpha > 0.1f);
            for (int b = 0; b < scenes.Length; b++)
            {
                VisualiserScenes.Blend(scenes[a], scenes[b], 0.5, mixed);
                Assert.All(mixed, m => Assert.True(float.IsFinite(m.X0 + m.Y0 + m.X1 + m.Y1 + m.Width + m.Alpha + m.R + m.G + m.B)));
                Assert.Contains(mixed, m => m.Alpha > 0.1f);
            }
        }
    }

    [Fact]
    public void The_automatic_change_visits_every_scene_also_in_a_song_with_one_long_section()
    {
        SongTimeline one = SongTimeline.From([new SongSection("Everything", 1, 200)], 2.0);
        VisualiserEngine e = new() { AutoCycle = true };
        float[] env = new float[8000];
        VisualiserInput input = new() { Playing = true, Stems = [new StemFeed { Name = "x", Envelope = env }], SecondsPerBar = 2, Sections = one };
        HashSet<int> seen = [];
        for (double t = 0.5; t < 400; t += 0.05)
        {
            input.Heard = t;
            e.Update(0.05, input);
            seen.Add(e.Transition.Target);
        }

        Assert.Equal(VisualiserEngine.SceneCount, seen.Count);
    }

    [Fact]
    public void The_hold_can_be_turned_off_so_that_only_sections_change_the_scene()
    {
        SongTimeline one = SongTimeline.From([new SongSection("Everything", 1, 200)], 2.0);
        VisualiserEngine e = new() { AutoCycle = true, AutoHoldBars = 0 };
        VisualiserInput input = new() { Playing = true, Stems = [new StemFeed { Name = "x", Envelope = new float[8000] }], SecondsPerBar = 2, Sections = one };
        for (double t = 0.5; t < 100; t += 0.05)
        {
            input.Heard = t;
            e.Update(0.05, input);
        }

        Assert.Equal(0, e.Transition.Target);
    }

    [Fact]
    public void Folding_does_nothing_without_symmetry_and_mirrors_a_half_with_it()
    {
        Assert.Equal((0.3f, -0.4f), FeedbackWarp.Fold(0.3f, -0.4f, MirrorMode.None, 6));
        Assert.Equal((0.3f, -0.4f), FeedbackWarp.Fold(-0.3f, -0.4f, MirrorMode.Horizontal, 6));
        Assert.Equal((0.3f, 0.4f), FeedbackWarp.Fold(0.3f, -0.4f, MirrorMode.Vertical, 6));
        Assert.Equal((0.3f, 0.4f), FeedbackWarp.Fold(-0.3f, -0.4f, MirrorMode.Quad, 6));
    }

    [Fact]
    public void A_kaleidoscope_gives_the_same_point_in_every_wedge_and_keeps_the_radius()
    {
        const int segments = 6;
        double wedge = 2 * Math.PI / segments;
        (float x, float y) = (0.42f, 0.17f);
        (float fx, float fy) = FeedbackWarp.Fold(x, y, MirrorMode.Kaleidoscope, segments);
        Assert.Equal(Math.Sqrt((x * x) + (y * y)), Math.Sqrt((fx * fx) + (fy * fy)), 4);
        for (int k = 1; k < segments; k++)
        {
            double a = k * wedge;
            float rx = (float)((x * Math.Cos(a)) - (y * Math.Sin(a))), ry = (float)((x * Math.Sin(a)) + (y * Math.Cos(a)));
            (float gx, float gy) = FeedbackWarp.Fold(rx, ry, MirrorMode.Kaleidoscope, segments);
            Assert.Equal(fx, gx, 3);
            Assert.Equal(fy, gy, 3);
        }

        (float mx, float my) = FeedbackWarp.Fold(x, -y, MirrorMode.Kaleidoscope, segments);   // the mirror image in the same wedge
        Assert.Equal(Math.Sqrt((x * x) + (y * y)), Math.Sqrt((mx * mx) + (my * my)), 4);
    }

    [Fact]
    public void The_identity_warp_changes_nothing_and_a_zoom_takes_the_colour_from_nearer_to_the_centre()
    {
        WarpParams id = WarpParams.Identity;
        (float x, float y) = FeedbackWarp.Source(0.5f, -0.25f, id);
        Assert.Equal(0.5f, x, 5);
        Assert.Equal(-0.25f, y, 5);
        WarpParams zoom = id;
        zoom.Zoom = 1.25f;
        (float zx, float zy) = FeedbackWarp.Source(0.5f, -0.25f, zoom);
        Assert.Equal(0.4f, zx, 4);   // the picture grows: what is at 0.5 now was at 0.4
        Assert.Equal(-0.2f, zy, 4);
    }

    [Fact]
    public void A_turn_a_drift_and_a_ripple_move_the_source_and_a_swirl_turns_most_in_the_middle()
    {
        WarpParams turn = WarpParams.Identity;
        turn.Rotation = (float)(Math.PI / 2);
        (float tx, float ty) = FeedbackWarp.Source(0.5f, 0f, turn);
        Assert.Equal(0f, tx, 4);
        Assert.Equal(0.5f, ty, 4);
        WarpParams drift = WarpParams.Identity;
        drift.DriftX = 0.1f;
        Assert.Equal(0.6f, FeedbackWarp.Source(0.5f, 0f, drift).X, 5);
        WarpParams ripple = WarpParams.Identity;
        ripple.RippleAmp = 0.05f;
        ripple.RippleFreq = 8f;
        ripple.RipplePhase = 1f;
        (float rx, float ry) = FeedbackWarp.Source(0.5f, 0f, ripple);
        Assert.NotEqual(0.5f, rx, 3);
        Assert.Equal(0f, ry, 5);   // a ripple moves along the radius
        WarpParams swirl = WarpParams.Identity;
        swirl.Swirl = 0.5f;
        (float nx, float ny) = FeedbackWarp.Source(0.1f, 0f, swirl);
        (float fx, float fy) = FeedbackWarp.Source(1.0f, 0f, swirl);
        Assert.True(Math.Abs(Math.Atan2(ny, nx)) > Math.Abs(Math.Atan2(fy, fx)));
    }

    [Fact]
    public void The_warp_stays_finite_everywhere_with_every_symmetry()
    {
        foreach (MirrorMode mode in Enum.GetValues<MirrorMode>())
        {
            WarpParams p = FeedbackDrive.Compute(VisualiserScenes.Recipe(5) with { Mirror = mode }, new FeedbackSignals { Kick = 1, Bass = 1, Snare = 1, Buildup = 1, Impact = 1 }, 0.016, 3.0);
            for (float y = -1.8f; y <= 1.8f; y += 0.3f)
            {
                for (float x = -1.8f; x <= 1.8f; x += 0.3f)
                {
                    (float sx, float sy) = FeedbackWarp.Source(x, y, p);
                    Assert.True(float.IsFinite(sx) && float.IsFinite(sy));
                }
            }
        }
    }

    [Fact]
    public void The_kick_zooms_the_snare_ripples_and_the_bass_turns()
    {
        FeedbackRecipe r = VisualiserScenes.Recipe(4);
        WarpParams quiet = FeedbackDrive.Compute(r, default, 1 / 60.0, 1);
        WarpParams kick = FeedbackDrive.Compute(r, new FeedbackSignals { Kick = 1 }, 1 / 60.0, 1);
        WarpParams snare = FeedbackDrive.Compute(r, new FeedbackSignals { Snare = 1 }, 1 / 60.0, 1);
        WarpParams bass = FeedbackDrive.Compute(r, new FeedbackSignals { Bass = 1 }, 1 / 60.0, 1);
        Assert.True(kick.Zoom > quiet.Zoom);
        Assert.True(snare.RippleAmp > quiet.RippleAmp);
        Assert.True(bass.Rotation > quiet.Rotation);
        Assert.True(bass.Swirl > quiet.Swirl);
    }

    [Fact]
    public void The_warp_builds_before_the_drop_the_look_ahead_sees_and_before_a_section_change()
    {
        FeedbackRecipe r = VisualiserScenes.Recipe(4);
        WarpParams none = FeedbackDrive.Compute(r, default, 1 / 60.0, 1);
        WarpParams build = FeedbackDrive.Compute(r, new FeedbackSignals { Buildup = 0.8f }, 1 / 60.0, 1);   // no kick yet
        WarpParams bleed = FeedbackDrive.Compute(r, new FeedbackSignals { Bleed = 1f }, 1 / 60.0, 1);
        Assert.True(build.Zoom > none.Zoom);
        Assert.True(build.Rotation > none.Rotation);
        Assert.True(bleed.Zoom > none.Zoom);
    }

    [Fact]
    public void The_engine_reads_a_build_up_ahead_into_the_signals()
    {
        // a quiet take, then a loud drop half a second on: the swell shows in the signals before the drop is heard
        float[] env = new float[800];
        for (int i = 50; i < 800; i++) env[i] = 0.9f;   // 2.5 s on (50 ms steps); the stage is at 2.0 s when it looks ahead
        VisualiserEngine e = new();
        VisualiserInput input = new() { Playing = true, Heard = 1.0, Stems = [new StemFeed { Name = "pad", Envelope = env }], SecondsPerBar = 2 };
        for (int i = 0; i < 60; i++)
        {
            input.Heard += 0.016;
            e.Update(0.016, input);
        }

        Assert.True(e.Buildup > 0.2f);
        Assert.Equal(e.Buildup, e.Signals.Buildup, 4);
        Assert.True(e.EnergyNow < 0.2f);
    }

    [Fact]
    public void The_decay_does_not_depend_on_the_frame_rate()
    {
        FeedbackRecipe r = VisualiserScenes.Recipe(4);
        float one = FeedbackDrive.Compute(r, default, 1 / 30.0, 0).Decay;
        float two = FeedbackDrive.Compute(r, default, 1 / 60.0, 0).Decay;
        Assert.Equal(one, two * two, 4);
        float zoomOne = FeedbackDrive.Compute(r, default, 1 / 30.0, 0).Zoom;
        float zoomTwo = FeedbackDrive.Compute(r, default, 1 / 60.0, 0).Zoom;
        Assert.Equal(zoomOne, zoomTwo * zoomTwo, 4);
    }

    [Fact]
    public void A_dark_picture_keeps_its_trails_longer_and_a_bright_one_fades_faster()
    {
        Assert.Equal(0.9f, FeedbackDrive.KeepBright(0.9f, 0.2f), 5);
        Assert.True(FeedbackDrive.KeepBright(0.9f, 0.01f) > 0.95f);
        Assert.True(FeedbackDrive.KeepBright(0.9f, 0.02f) > 0.9f);
        Assert.True(FeedbackDrive.KeepBright(0.9f, 0.6f) < 0.9f);
        Assert.InRange(FeedbackDrive.KeepBright(0.99f, 0f), 0.9f, 0.995f);
    }

    [Fact]
    public void Two_recipes_mix_and_the_symmetry_follows_the_nearest()
    {
        FeedbackRecipe a = VisualiserScenes.Recipe(0), b = VisualiserScenes.Recipe(5);
        Assert.Equal(MirrorMode.None, FeedbackRecipe.Lerp(a, b, 0.3f).Mirror);
        Assert.Equal(MirrorMode.Kaleidoscope, FeedbackRecipe.Lerp(a, b, 0.7f).Mirror);
        Assert.Equal((a.Decay + b.Decay) / 2, FeedbackRecipe.Lerp(a, b, 0.5f).Decay, 5);
        Assert.Equal(a.Spin, FeedbackRecipe.Lerp(a, b, 0).Spin);
        Assert.Equal(b.Spin, FeedbackRecipe.Lerp(a, b, 1).Spin);
    }

    [Fact]
    public void The_hue_turns_back_to_where_it_began_and_leaves_grey_alone()
    {
        Assert.Equal(0xFF0000u, FeedbackColour.Spectrum(0));
        Assert.Equal(0x00FF00u, FeedbackColour.Spectrum(1 / 3.0));
        Assert.Equal(0x0000FFu, FeedbackColour.Spectrum(2 / 3.0));
        Assert.Equal(FeedbackColour.Spectrum(0.25), FeedbackColour.Spectrum(1.25));
        Assert.Equal(0x808080u, FeedbackColour.Rotate(0x808080, 1.7));
        uint colour = 0xC03060;
        Assert.Equal(colour, FeedbackColour.Rotate(colour, 2 * Math.PI) is var back && Near(back, colour) ? colour : back);
        uint third = FeedbackColour.Rotate(0xFF0000, 2 * Math.PI / 3);   // red turns to green
        Assert.True(((third >> 8) & 0xFF) > 0xF0 && ((third >> 16) & 0xFF) < 0x10);
    }

    private static bool Near(uint a, uint b) =>
        Math.Abs((int)((a >> 16) & 0xFF) - (int)((b >> 16) & 0xFF)) <= 1 && Math.Abs((int)((a >> 8) & 0xFF) - (int)((b >> 8) & 0xFF)) <= 1 && Math.Abs((int)(a & 0xFF) - (int)(b & 0xFF)) <= 1;

    [Fact]
    public void The_hue_matrix_scales_the_brightness_with_the_decay()
    {
        int[] m = new int[9];
        FeedbackColour.Matrix(0, 0.5, m);
        Assert.Equal(128, m[0]);
        Assert.Equal(0, m[1]);
        Assert.Equal(128, m[4]);
        Assert.Equal(128, m[8]);
    }

    [Theory]
    [InlineData("kick", StemRole.Low)]
    [InlineData("Sub Bass", StemRole.Low)]
    [InlineData("snare", StemRole.Snare)]
    [InlineData("clap", StemRole.Snare)]
    [InlineData("hats", StemRole.High)]
    [InlineData("shaker", StemRole.High)]
    [InlineData("lead", StemRole.Other)]
    public void A_stem_gets_its_role_from_its_name(string name, StemRole role) => Assert.Equal(role, StemRoles.Classify(name));

    [Fact]
    public void The_canvas_is_at_least_960_wide_or_half_the_window_and_never_larger_than_the_window()
    {
        Assert.Equal((960, 536), FeedbackBuffer.SizeFor(1920, 1080));
        Assert.Equal((960, 536), FeedbackBuffer.SizeFor(1280, 720));
        Assert.Equal((1920, 1080), FeedbackBuffer.SizeFor(3840, 2160, 1920));   // half of a 4K window is larger than the minimum
        (int bw, int bh) = FeedbackBuffer.SizeFor(3840, 2160);
        Assert.Equal(1920, bw);
        Assert.Equal(1080, bh);
        Assert.Equal((480, 264), FeedbackBuffer.SizeFor(480, 270));   // a small window is not drawn larger than itself
        (int tw, int th) = FeedbackBuffer.SizeFor(1080, 1920);
        Assert.True(th >= 960 && tw < th);
        (int w, int h) = FeedbackBuffer.SizeFor(1, 1);
        Assert.True(w >= 64 && h >= 64);
        Assert.All(new[] { bw, bh, tw, th }, v => Assert.Equal(0, v % 8));
    }

    [Fact]
    public void The_canvas_gets_smaller_when_frames_are_slow_never_below_the_floor_and_grows_back_when_there_is_time()
    {
        FeedbackQuality q = new(960, 12);
        for (int i = 0; i < 300; i++) q.Observe(30);
        Assert.True(q.LongSide < 960);
        Assert.True(q.LongSide >= FeedbackQuality.FloorLongSide);
        for (int i = 0; i < 3000; i++) q.Observe(40);
        Assert.Equal(FeedbackQuality.FloorLongSide, q.LongSide);
        for (int i = 0; i < 3000; i++) q.Observe(2);
        Assert.Equal(960, q.LongSide);
        FeedbackQuality steady = new(960, 12);
        for (int i = 0; i < 300; i++) steady.Observe(10);
        Assert.Equal(960, steady.LongSide);
    }

    [Fact]
    public void A_resize_keeps_the_picture_scaled_when_asked_and_starts_black_when_not()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 96);
        b.Stamp(80, 48, 80, 48, 4, 1f, 1f, 1f, 1f);
        b.Resize(320, 192, keepPicture: true);
        Assert.Equal(320, b.Width);
        Assert.True(b.Pixels[((96 * 320) + 160) * 4] > 150);   // the dot is in the middle of the larger canvas
        Assert.Equal(0, b.Pixels[((20 * 320) + 20) * 4]);
        b.Resize(160, 96);
        Assert.All(b.Pixels.Take(160 * 96 * 4), v => Assert.Equal(0, v));
    }

    [Fact]
    public void The_decay_takes_a_small_constant_off_so_that_the_darks_reach_black()
    {
        Assert.Equal(8.8f, FeedbackDrive.Fade(10f, 0.98f, 1f), 3);
        Assert.Equal(0f, FeedbackDrive.Fade(1f, 0.98f, 1f));
        Assert.Equal(0f, FeedbackDrive.Fade(0.5f, 0.97f, 1f));
        float v = 255f;
        int steps = 0;
        while (v > 0f && steps < 5000)
        {
            v = FeedbackDrive.Fade(v, 0.98f, 1f);
            steps++;
        }

        Assert.Equal(0f, v);   // without the constant, 0.98 never gets to zero
        Assert.True(steps < 600);
    }

    [Fact]
    public void A_dim_canvas_that_is_stepped_on_fades_to_exact_black_and_leaves_no_haze()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 96);
        for (int i = 0; i < b.Pixels.Length; i += 4)
        {
            b.Pixels[i] = b.Pixels[i + 1] = b.Pixels[i + 2] = 40;
            b.Pixels[i + 3] = 255;
        }

        WarpParams p = WarpParams.Identity;
        p.Decay = 0.975f;
        p.Floor = 1;
        for (int i = 0; i < 400; i++) b.Step(p);
        Assert.Equal(0f, b.AverageLuma());
    }

    [Fact]
    public void The_centre_where_the_picture_hardly_moves_is_darkened_a_little()
    {
        Assert.Equal(0.97f, FeedbackDrive.CentreDarken(0f), 4);
        Assert.Equal(1f, FeedbackDrive.CentreDarken(0.005f), 4);
        Assert.Equal(1f, FeedbackDrive.CentreDarken(0.5f), 4);
        float mid = FeedbackDrive.CentreDarken(0.0025f);
        Assert.InRange(mid, 0.97f, 1f);
        Assert.True(FeedbackDrive.CentreDarken(0.001f) < FeedbackDrive.CentreDarken(0.003f));
    }

    [Fact]
    public void A_zoom_darkens_the_still_centre_of_a_uniform_canvas_but_not_the_edge()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 96);
        for (int i = 0; i < b.Pixels.Length; i += 4)
        {
            b.Pixels[i] = b.Pixels[i + 1] = b.Pixels[i + 2] = 200;
            b.Pixels[i + 3] = 255;
        }

        WarpParams p = WarpParams.Identity;
        p.Zoom = 1.04f;
        b.Step(p);
        int centre = ((48 * 160) + 80) * 4, edge = ((48 * 160) + 20) * 4;
        Assert.True(b.Pixels[centre] < b.Pixels[edge]);
        Assert.Equal(200, (int)b.Pixels[edge]);
    }

    [Fact]
    public void The_echo_looks_up_a_zoomed_and_flipped_place_of_the_canvas()
    {
        Assert.Equal((0.5f, 0.5f), FeedbackComposite.EchoUv(0.5f, 0.5f, 1.05f, EchoFlip.None));
        (float u, float v) = FeedbackComposite.EchoUv(1f, 0.5f, 2f, EchoFlip.None);
        Assert.Equal(0.75f, u, 4);
        Assert.Equal(0.5f, v, 4);
        Assert.Equal(0.25f, FeedbackComposite.EchoUv(0.75f, 0.5f, 1f, EchoFlip.X).U, 4);
        Assert.Equal(0.75f, FeedbackComposite.EchoUv(0.75f, 0.5f, 1f, EchoFlip.Y).U, 4);
        Assert.Equal(0.2f, FeedbackComposite.EchoUv(0.5f, 0.8f, 1f, EchoFlip.Y).V, 4);
        (float xu, float xv) = FeedbackComposite.EchoUv(0.9f, 0.9f, 1f, EchoFlip.XY);
        Assert.Equal(0.1f, xu, 4);
        Assert.Equal(0.1f, xv, 4);
        Assert.Equal(0.5f, FeedbackComposite.EchoUv(0.5f, 0.5f, 0f, EchoFlip.None).U, 4);   // no zoom given: none
    }

    [Fact]
    public void Only_what_is_above_the_threshold_glows()
    {
        Assert.Equal(0f, FeedbackComposite.Bloom(0.3f, 0.4f, 2f));
        Assert.Equal(0f, FeedbackComposite.Bloom(0.4f, 0.4f, 2f));
        Assert.Equal(0.4f, FeedbackComposite.Bloom(0.6f, 0.4f, 2f), 4);
        Assert.True(FeedbackComposite.Bloom(0.9f, 0.4f, 1f) > FeedbackComposite.Bloom(0.6f, 0.4f, 1f));
    }

    [Fact]
    public void The_light_that_is_added_climbs_towards_white_and_never_clips_hard()
    {
        Assert.Equal(100, FeedbackBuffer.Screen(100, 0));
        Assert.Equal(255, FeedbackBuffer.Screen(0, 255));
        Assert.Equal(255, FeedbackBuffer.Screen(255, 200));
        int v = 0;
        int last = -1;
        for (int i = 0; i < 6; i++)
        {
            v = FeedbackBuffer.Screen(v, 100);
            Assert.True(v > last);
            last = v;
        }

        Assert.True(v < 255);
        Assert.True(FeedbackBuffer.Screen(200, 100) - 200 < FeedbackBuffer.Screen(50, 100) - 50);
    }

    [Fact]
    public void The_display_is_overbright_and_blooms_and_echoes_but_the_canvas_is_not_changed_by_it()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 96);
        for (int i = 0; i < b.Pixels.Length; i += 4)
        {
            b.Pixels[i] = b.Pixels[i + 1] = b.Pixels[i + 2] = 100;
            b.Pixels[i + 3] = 255;
        }

        byte[] before = [.. b.Pixels];
        b.Composite(new CompositeParams { Overbright = 1.8f, EchoZoom = 1f });
        Assert.InRange((int)b.Display[((48 * 160) + 80) * 4], 178, 181);
        Assert.Equal(255, b.Display[(((48 * 160) + 80) * 4) + 3]);

        b.Clear();
        b.Stamp(80, 48, 80, 48, 6, 1f, 1f, 1f, 1f);
        b.Composite(new CompositeParams { Overbright = 1f, EchoZoom = 1f });
        int beside = ((48 * 160) + 90) * 4;
        int plainBeside = b.Display[beside];
        b.Composite(new CompositeParams { Overbright = 1f, EchoZoom = 1f, BloomGain = 3f, BloomThreshold = 0.05f });
        Assert.True(b.Display[beside] > plainBeside);   // light spreads out of the bright dot
        Assert.True(b.Display[((10 * 160) + 10) * 4] <= 4);   // and not into the empty corner far away

        b.Clear();
        b.Stamp(30, 48, 30, 48, 4, 1f, 1f, 1f, 1f);
        b.Composite(new CompositeParams { Overbright = 1f, EchoAlpha = 0.5f, EchoZoom = 1f, EchoFlip = EchoFlip.X });
        Assert.True(b.Display[((48 * 160) + 130) * 4] > 40);   // the mirrored copy is on the right
        Assert.True(b.Display[((48 * 160) + 30) * 4] > 40);
        Assert.Equal(0, b.Pixels[((48 * 160) + 130) * 4]);   // the canvas itself has no echo in it

        byte[] after = [.. b.Pixels];
        b.Composite(new CompositeParams { Overbright = 2f, EchoAlpha = 0.5f, EchoZoom = 1.1f, BloomGain = 2f, BloomThreshold = 0.1f, Brighten = true });
        Assert.Equal(after, b.Pixels);
        Assert.NotEmpty(before);
    }

    [Fact]
    public void A_textured_shape_holds_a_smaller_copy_of_the_old_canvas()
    {
        FeedbackBuffer b = new();
        b.Resize(200, 120);
        b.Stamp(100, 60, 100, 60, 3, 1f, 0f, 0f, 1f);   // a red dot in the middle of the old canvas
        WarpParams p = WarpParams.Identity;
        b.Step(p);   // front is the new canvas, the old one is kept for the shape
        b.StampTextured(100, 60, 40, 4, 0f, 0.5f, 0f, 1f);
        // the old picture shown at half size: the dot, seen from the centre, stays in the middle but covers half as much, and the rest of the shape is black
        Assert.True(b.Pixels[((60 * 200) + 100) * 4 + 2] > 100);
        Assert.Equal(0, b.Pixels[((60 * 200) + 120) * 4 + 2]);
        Assert.Equal(0, b.Pixels[((10 * 200) + 10) * 4 + 2]);
    }

    [Fact]
    public void A_pen_width_is_cut_into_a_few_steps_so_that_the_cache_stays_small_in_full_screen()
    {
        HashSet<int> steps = [];
        for (double w = 1; w <= 400; w += 0.05) steps.Add(VisualiserView.WidthStep(w));
        Assert.True(steps.Count < 60);
        for (double w = 1; w <= 400; w += 0.37)
        {
            double q = VisualiserView.WidthOf(VisualiserView.WidthStep(w));
            Assert.InRange(q / w, 0.7, 1.4);
        }
    }

    [Fact]
    public void Text_is_formatted_again_only_when_something_changes()
    {
        CachedText t = new();
        System.Windows.Media.Brush white = System.Windows.Media.Brushes.White, grey = System.Windows.Media.Brushes.Gray;
        System.Windows.Media.FormattedText a = t.Get("Verse", 20, 1, white);
        Assert.Same(a, t.Get("Verse", 20, 1, white));
        Assert.NotSame(a, t.Get("Verse", 21, 1, white));
        System.Windows.Media.FormattedText c = t.Get("Verse", 21, 1, white);
        Assert.NotSame(c, t.Get("Chorus", 21, 1, white));
        System.Windows.Media.FormattedText d = t.Get("Chorus", 21, 1, white);
        Assert.NotSame(d, t.Get("Chorus", 21, 2, white));
        System.Windows.Media.FormattedText e = t.Get("Chorus", 21, 2, white);
        Assert.NotSame(e, t.Get("Chorus", 21, 2, grey));
    }
    [Fact]
    public void A_stamped_dot_shows_where_it_was_put_and_nowhere_far_from_it()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 90);
        b.Stamp(80, 45, 80, 45, 3, 1f, 0.5f, 0f, 1f);
        int at = ((45 * 160) + 80) * 4;
        Assert.True(b.Pixels[at + 2] > 200);   // red
        Assert.InRange(b.Pixels[at + 1], 100, b.Pixels[at + 2] - 20);   // about half the green
        Assert.Equal(0, b.Pixels[at]);   // no blue
        Assert.Equal(0, b.Pixels[((10 * 160) + 10) * 4 + 2]);
        Assert.True(b.AverageLuma() > 0f);
    }

    [Fact]
    public void A_step_fades_the_picture_by_the_decay_and_a_zoom_moves_a_dot_outwards()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 90);
        b.Stamp(80, 45, 80, 45, 3, 1f, 1f, 1f, 1f);
        WarpParams fade = WarpParams.Identity;
        fade.Decay = 0.5f;
        b.Step(fade);
        int centre = ((45 * 160) + 80) * 4;
        Assert.InRange(b.Pixels[centre], 120, 135);
        Assert.Equal(255, b.Pixels[centre + 3]);
        b.Clear();
        b.Stamp(100, 45, 100, 45, 2, 1f, 1f, 1f, 1f);   // 20 px right of the centre
        WarpParams zoom = WarpParams.Identity;
        zoom.Zoom = 1.3f;
        b.Step(zoom);
        float centreX = 79.5f;
        float sum = 0, weight = 0;
        for (int x = 0; x < 160; x++)
        {
            float v = b.Pixels[((45 * 160) + x) * 4];
            sum += v * x;
            weight += v;
        }

        Assert.True(weight > 0);
        Assert.True((sum / weight) - centreX > 24f);   // it moved from 20.5 px out to about 27 px out
    }

    [Fact]
    public void A_mirrored_step_makes_both_halves_alike_and_a_chromatic_shift_pulls_the_colours_apart()
    {
        FeedbackBuffer b = new();
        b.Resize(160, 90);
        b.Stamp(110, 45, 110, 45, 3, 1f, 1f, 1f, 1f);
        WarpParams mirror = WarpParams.Identity;
        mirror.Mirror = MirrorMode.Horizontal;
        b.Step(mirror);
        Assert.True(b.Pixels[((45 * 160) + 110) * 4] > 100);
        Assert.True(b.Pixels[((45 * 160) + 49) * 4] > 100);   // the left side got it too
        b.Clear();
        b.Stamp(110, 45, 110, 45, 3, 1f, 1f, 1f, 1f);
        WarpParams shift = WarpParams.Identity;
        shift.Zoom = 1.02f;
        shift.Chroma = 0.03f;
        b.Step(shift);
        float RedAt(int channel)
        {
            float sum = 0, weight = 0;
            for (int x = 0; x < 160; x++)
            {
                float v = b.Pixels[((45 * 160) + x) * 4 + channel];
                sum += v * x;
                weight += v;
            }

            return weight > 0 ? sum / weight : 0;
        }

        Assert.True(RedAt(2) > RedAt(0));   // red is further out than blue
    }

    [Fact]
    public void Many_steps_with_a_scene_recipe_keep_the_buffer_valid_and_never_blank_in_the_middle_of_a_song()
    {
        VisualiserEngine e = Warm();
        FeedbackBuffer b = new();
        b.Resize(320, 180);
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        for (int scene = 4; scene < VisualiserEngine.SceneCount; scene++)
        {
            b.Clear();
            FeedbackRecipe recipe = VisualiserScenes.Recipe(scene);
            for (int frame = 0; frame < 60; frame++)
            {
                WarpParams p = FeedbackDrive.Compute(recipe, e.Signals, 1 / 60.0, frame / 60.0);
                p.Decay = FeedbackDrive.KeepBright(p.Decay, b.AverageLuma());
                b.Step(p);
                VisualiserScenes.Fill(scene, e, marks);
                foreach (Mark m in marks)
                {
                    if (m.Alpha > 0.02f) b.Stamp(160 + (m.X0 * 90), 90 + (m.Y0 * 90), 160 + (m.X1 * 90), 90 + (m.Y1 * 90), m.Width * 45, m.R, m.G, m.B, m.Alpha);
                }
            }

            Assert.InRange(b.AverageLuma(), 0.01f, 0.9f);
        }
    }

    [Fact]
    public void The_kick_and_the_snare_stems_drive_their_own_signals_and_a_section_change_gives_an_impact()
    {
        SongTimeline song = SongTimeline.From([new SongSection("A", 1, 2), new SongSection("B", 3, 4)], 2.0);
        VisualiserEngine e = new();
        VisualiserInput input = new()
        {
            Playing = true,
            Heard = 1.0,
            SecondsPerBar = 2,
            Sections = song,
            Stems = [new StemFeed { Name = "kick", Live = 0f }, new StemFeed { Name = "snare", Live = 0f }],
        };
        e.Update(0.016, input);
        input.Stems = [new StemFeed { Name = "kick", Live = 0.9f }, new StemFeed { Name = "snare", Live = 0f }];
        e.Update(0.016, input);
        Assert.True(e.Signals.Kick > 0.5f);
        Assert.True(e.Signals.Snare < 0.1f);
        input.Stems = [new StemFeed { Name = "kick", Live = 0f }, new StemFeed { Name = "snare", Live = 0.9f }];
        e.Update(0.016, input);
        e.Update(0.016, input);
        Assert.True(e.Signals.Snare > 0.5f);
        Assert.Equal(0f, e.Signals.Impact, 3);
        input.Heard = 4.5;   // inside B
        e.Update(0.016, input);
        Assert.True(e.Signals.Impact > 0.8f);
        for (int i = 0; i < 100; i++) e.Update(0.03, input);
        Assert.True(e.Signals.Impact < 0.1f);
    }

    [Fact]
    public void The_waveform_follows_the_output_when_it_is_known_and_is_made_from_the_stems_when_it_is_not()
    {
        VisualiserEngine e = new();
        float[] scope = new float[1024];
        for (int i = 0; i < scope.Length; i++) scope[i] = (float)Math.Sin(i * 2 * Math.PI / 128) * 0.5f;
        VisualiserInput input = new() { Playing = true, Heard = 1, Stems = [new StemFeed { Name = "x", Live = 0.5f }], Scope = scope, SecondsPerBar = 2 };
        for (int i = 0; i < 20; i++) e.Update(0.016, input);
        Assert.Equal(VisualiserEngine.WaveLength, e.Wave.Length);
        Assert.Contains(e.Wave, v => v > 0.3f);
        Assert.Contains(e.Wave, v => v < -0.3f);
        Assert.All(e.Wave, v => Assert.InRange(v, -1f, 1f));

        VisualiserEngine drawn = Warm();
        Assert.Contains(drawn.Wave, v => Math.Abs(v) > 0.05f);
        Assert.All(drawn.Wave, v => Assert.InRange(v, -1f, 1f));
        Assert.Equal(drawn.Wave[10], drawn.WaveAt(10 / (double)(VisualiserEngine.WaveLength - 1)), 4);
    }

    [Fact]
    public void One_frame_of_the_engine_is_one_step_of_the_feedback()
    {
        VisualiserEngine e = new();
        long before = e.Frame;
        e.Update(0.016, new VisualiserInput());
        Assert.Equal(before + 1, e.Frame);
        Assert.Equal(0.016, e.Dt, 6);
        e.Update(5, new VisualiserInput());
        Assert.Equal(0.1, e.Dt, 6);
    }

    [Fact]
    public void Trails_are_on_by_default_in_every_scene_and_the_new_scenes_put_all_shapes_into_the_feedback()
    {
        VisualiserSettings o = new();
        Assert.Equal(VisualiserSettings.PerScene, o.Trails);
        for (int s = 0; s < VisualiserEngine.SceneCount; s++)
        {
            Assert.True(o.TrailsFor(s));
            FeedbackRecipe r = VisualiserScenes.Recipe(s, o);
            Assert.True(r.Inject >= 0.8f);
            Assert.True(r.Opacity > 0.5f);
        }

        for (int s = 4; s < VisualiserEngine.SceneCount; s++) Assert.Equal(1f, VisualiserScenes.Recipe(s, o).Inject);
    }

    [Fact]
    public void Trails_off_draws_the_shapes_on_top_only_and_the_choices_override_the_scene_switch()
    {
        VisualiserSettings o = new();
        Assert.False(o.ToggleScene(5));
        Assert.False(o.TrailsFor(5));
        Assert.True(o.TrailsFor(4));
        FeedbackRecipe off = VisualiserScenes.Recipe(5, o);
        Assert.Equal(0f, off.Inject);
        Assert.Equal(0f, off.Opacity);
        Assert.Equal(1f, off.Crisp);
        Assert.True(o.ToggleScene(5));
        Assert.Equal(VisualiserSettings.AllShapes, o.CycleGlobal());
        Assert.True(o.TrailsFor(5));
        o.TrailsOff.Add(5);
        Assert.True(o.TrailsFor(5));   // "all shapes" beats the switch of the scene
        Assert.Equal(VisualiserSettings.OverlayOnly, o.CycleGlobal());
        Assert.All(Enumerable.Range(0, VisualiserEngine.SceneCount), s => Assert.False(o.TrailsFor(s)));
        Assert.Equal(VisualiserSettings.PerScene, o.CycleGlobal());
        Assert.False(o.TrailsFor(5));
    }

    [Fact]
    public void The_trails_choice_is_saved_with_the_settings_and_odd_values_in_the_file_are_put_right()
    {
        string file = Path.Combine(Path.GetTempPath(), "ample-viz-trails-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            StudioSettings s = new();
            s.Visualiser.ToggleScene(6);
            s.Visualiser.Trails = VisualiserSettings.OverlayOnly;
            Assert.True(s.Save(file));
            StudioSettings back = StudioSettings.Load(file);
            Assert.Equal(VisualiserSettings.OverlayOnly, back.Visualiser.Trails);
            Assert.Equal([6], back.Visualiser.TrailsOff);
            s.Visualiser.Trails = VisualiserSettings.AllShapes;
            Assert.True(s.Save(file));
            Assert.Equal(VisualiserSettings.AllShapes, StudioSettings.Load(file).Visualiser.Trails);
            File.WriteAllText(file, "{\"visualiser\":{\"trails\":\"nonsense\",\"trailsOff\":[2,2,99,-1]}}");
            StudioSettings odd = StudioSettings.Load(file);
            Assert.Equal(VisualiserSettings.PerScene, odd.Visualiser.Trails);
            Assert.Equal([2], odd.Visualiser.TrailsOff);
            Assert.Equal(new VisualiserSettings().Trails, StudioSettings.Load(Path.Combine(Path.GetTempPath(), "none-" + Guid.NewGuid().ToString("N"))).Visualiser.Trails);
        }
        finally
        {
            File.Delete(file);
        }
    }

    // a song that hits: a kick every half second, a snare on the off beats, a pad
    private static VisualiserInput Beat()
    {
        float[] Hits(double period, double offset, float level)
        {
            float[] env = new float[1600];
            for (int i = 0; i < env.Length; i++)
            {
                double t = i * 0.05, x = ((t - offset) % period + period) % period;
                env[i] = (float)Math.Min(1.0, level * Math.Exp(-x / 0.12));
            }

            return env;
        }

        float[] pad = [.. Enumerable.Range(0, 1600).Select(i => 0.3f + (0.2f * (float)Math.Sin(i * 0.05 * 0.9)))];
        return new VisualiserInput
        {
            Playing = true,
            SecondsPerBar = 2,
            Stems =
            [
                new StemFeed { Name = "kick", Envelope = Hits(0.5, 0, 0.95f) },
                new StemFeed { Name = "snare", Envelope = Hits(1.0, 0.5, 0.8f) },
                new StemFeed { Name = "pad", Envelope = pad },
            ],
        };
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(7)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void After_two_seconds_a_rendered_scene_fills_the_picture_with_light(int scene)
    {
        VisualiserEngine e = new();
        e.Select(scene);
        VisualiserInput input = Beat();
        FeedbackBuffer fb = new();
        fb.Resize(480, 272);
        Mark[] from = new Mark[VisualiserEngine.MarkCount], to = new Mark[VisualiserEngine.MarkCount], mix = new Mark[VisualiserEngine.MarkCount];
        const double dt = 1 / 30.0;
        for (int i = 0; i < 90; i++)   // three seconds: the first one is the morph into the scene
        {
            input.Heard = 2 + (i * dt);
            e.Update(dt, input);
            SceneTransition t = e.Transition;
            Mark[] marks;
            FeedbackRecipe recipe;
            if (t.Active)
            {
                VisualiserScenes.Fill(t.Current, e, from);
                VisualiserScenes.Fill(t.Target, e, to);
                VisualiserScenes.Blend(from, to, t.Eased, mix);
                marks = mix;
                recipe = FeedbackRecipe.Lerp(VisualiserScenes.Recipe(t.Current, e.Options), VisualiserScenes.Recipe(t.Target, e.Options), (float)t.Eased);
            }
            else
            {
                VisualiserScenes.Fill(t.Current, e, from);
                marks = from;
                recipe = VisualiserScenes.Recipe(t.Current, e.Options);
            }

            FeedbackPainter.Paint(fb, marks, recipe, e);
        }

        Assert.True(fb.DisplayLuma() > 0.15f, "mean luminance " + fb.DisplayLuma());
        Assert.True(fb.DisplayBlackShare() < 0.5f, "black share " + fb.DisplayBlackShare());
    }

    [Fact]
    public void A_quiet_stage_still_gets_colour_all_round_the_edge_from_the_border()
    {
        VisualiserEngine e = new();
        e.Select(4);
        FeedbackBuffer fb = new();
        fb.Resize(480, 272);
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        for (int i = 0; i < 90; i++)
        {
            e.Update(1 / 30.0, new VisualiserInput());   // nothing plays
            VisualiserScenes.Fill(4, e, marks);
            FeedbackPainter.Paint(fb, marks, VisualiserScenes.Recipe(4, e.Options), e);
        }

        // the warp pulls the border inwards, so a band along each side holds colour even though nothing plays
        int w = fb.Width, h = fb.Height;
        int Light(int x, int y) { int at = ((y * w) + x) * 4; return fb.Display[at] + fb.Display[at + 1] + fb.Display[at + 2]; }
        int top = 0, bottom = 0, left = 0, right = 0;
        for (int i = 0; i < w; i++) for (int k = 0; k < h / 6; k++) { top = Math.Max(top, Light(i, k)); bottom = Math.Max(bottom, Light(i, h - 1 - k)); }
        for (int i = 0; i < h; i++) for (int k = 0; k < w / 6; k++) { left = Math.Max(left, Light(k, i)); right = Math.Max(right, Light(w - 1 - k, i)); }
        Assert.All(new[] { top, bottom, left, right }, v => Assert.True(v > 40, "edge band dark: " + v));
    }

    [Fact]
    public void The_mix_of_a_morph_has_every_new_field_and_the_trails_off_recipe_has_no_feedback_at_all()
    {
        FeedbackRecipe a = VisualiserScenes.Recipe(9), b = VisualiserScenes.Recipe(0);
        FeedbackRecipe m = FeedbackRecipe.Lerp(a, b, 0.5f);
        Assert.Equal((a.Overbright + b.Overbright) / 2, m.Overbright, 4);
        Assert.Equal((a.BloomGain + b.BloomGain) / 2, m.BloomGain, 4);
        Assert.Equal((a.EchoAlpha + b.EchoAlpha) / 2, m.EchoAlpha, 4);
        Assert.Equal((a.Border + b.Border) / 2, m.Border, 4);
        Assert.Equal((a.Tile + b.Tile) / 2, m.Tile, 4);
        Assert.Equal(b.EchoFlip, FeedbackRecipe.Lerp(a, b, 0.7f).EchoFlip);
        VisualiserSettings off = new() { Trails = VisualiserSettings.OverlayOnly };
        FeedbackRecipe none = VisualiserScenes.Recipe(9, off);
        Assert.Equal(0f, none.Inject);
        Assert.Equal(0f, none.Opacity);
    }

    [Fact]
    public void The_reference_style_scenes_have_two_colour_waveforms_one_warm_and_one_cool()
    {
        VisualiserEngine e = Warm();
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        VisualiserScenes.Fill(9, e, marks);
        Assert.True(marks[10].R > marks[10].B);   // the first waveform is warm
        Assert.True(marks[72 + 10].B > marks[72 + 10].R);   // the second is cool
        Assert.Equal("Starlane", VisualiserScenes.Names[9]);
        Assert.True(VisualiserScenes.Recipe(9).BloomGain > 0f && VisualiserScenes.Recipe(9).EchoAlpha > 0f);
    }

    private static readonly PxRect Left1080 = new(0, 0, 1920, 1080), Right1080 = new(1920, 0, 3840, 1080), Below4K = new(0, 1080, 3840, 3240);

    [Fact]
    public void Full_screen_goes_to_the_monitor_that_holds_most_of_the_window()
    {
        PxRect[] monitors = [Left1080, Right1080];
        Assert.Equal(0, FullScreenPlacement.Largest(new PxRect(100, 100, 1100, 700), monitors));
        Assert.Equal(1, FullScreenPlacement.Largest(new PxRect(2100, 100, 3100, 700), monitors));
        Assert.Equal(1, FullScreenPlacement.Largest(new PxRect(1500, 100, 2900, 700), monitors));   // 1400 wide: 420 on the left, 980 on the right
        Assert.Equal(0, FullScreenPlacement.Largest(new PxRect(1000, 100, 2000, 700), monitors));
        Assert.Equal(1, FullScreenPlacement.Largest(new PxRect(5000, 100, 5500, 700), monitors));   // on none: the nearest
        Assert.Equal(0, FullScreenPlacement.Largest(new PxRect(-900, 100, -300, 700), monitors));
        Assert.Equal(-1, FullScreenPlacement.Largest(new PxRect(0, 0, 10, 10), []));
        Assert.Equal(2, FullScreenPlacement.Largest(new PxRect(100, 1500, 900, 2000), [Left1080, Right1080, Below4K]));
    }

    [Fact]
    public void A_pixel_rectangle_becomes_units_with_the_dpi_of_its_monitor()
    {
        DipRect same = FullScreenPlacement.ToDips(Left1080, 96, 96);
        Assert.Equal(new DipRect(0, 0, 1920, 1080), same);
        DipRect scaled = FullScreenPlacement.ToDips(Below4K, 192, 192);
        Assert.Equal(1920, scaled.Width, 3);
        Assert.Equal(1080, scaled.Height, 3);
        Assert.Equal(540, scaled.Top, 3);
        DipRect odd = FullScreenPlacement.ToDips(new PxRect(1920, 0, 3840, 1080), 144, 144);
        Assert.Equal(1280, odd.Left, 3);
        Assert.Equal(1280, odd.Width, 3);
        Assert.Equal(1920, FullScreenPlacement.ToDips(Left1080, 0, 0).Width, 3);   // no dpi known: one to one
    }

    [Fact]
    public void The_window_is_fitted_again_only_when_it_is_off_the_monitor_and_the_change_is_not_ours()
    {
        Assert.False(FullScreenPlacement.NeedsRefit(Left1080, Left1080, false));
        Assert.True(FullScreenPlacement.NeedsRefit(new PxRect(1920, 0, 3840, 1080), Left1080, false));
        Assert.True(FullScreenPlacement.NeedsRefit(new PxRect(0, 0, 1919, 1080), Left1080, false));   // a pixel short
        Assert.False(FullScreenPlacement.NeedsRefit(new PxRect(1920, 0, 3840, 1080), Left1080, true));   // the message of our own placing
        // a move by Win+Shift+Right: the window keeps its size and lands on the next monitor, which holds most of it, so it is fitted there and then is quiet
        PxRect[] monitors = [Left1080, Right1080];
        PxRect moved = new(1920, 0, 3840, 1080);
        PxRect target = monitors[FullScreenPlacement.Largest(moved, monitors)];
        Assert.Equal(Right1080, target);
        Assert.False(FullScreenPlacement.NeedsRefit(target, monitors[FullScreenPlacement.Largest(target, monitors)], false));
    }

    [Fact]
    public void Leaving_full_screen_puts_the_normal_window_back_on_the_monitor_it_is_on_now_and_inside_it()
    {
        DipRect saved = new(200, 100, 1100, 680), oldMonitor = new(0, 0, 1920, 1080), same = new(0, 0, 1920, 1080);
        Assert.Equal(saved, FullScreenPlacement.RestoreOnto(saved, oldMonitor, same));
        DipRect next = new(1920, 0, 1920, 1080);
        Assert.Equal(new DipRect(2120, 100, 1100, 680), FullScreenPlacement.RestoreOnto(saved, oldMonitor, next));
        DipRect small = new(1920, 0, 800, 600);
        DipRect fitted = FullScreenPlacement.RestoreOnto(saved, oldMonitor, small);
        Assert.Equal(800, fitted.Width);
        Assert.Equal(600, fitted.Height);
        Assert.Equal(1920, fitted.Left);
        Assert.Equal(0, fitted.Top);
        DipRect edge = FullScreenPlacement.RestoreOnto(new DipRect(1700, 900, 500, 400), oldMonitor, next);   // stuck out of the old monitor
        Assert.True(edge.Left + edge.Width <= 3840 && edge.Top + edge.Height <= 1080);
    }

    [Fact]
    public void F11_and_Alt_Enter_toggle_full_screen_and_nothing_else_does()
    {
        Assert.True(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.F11, System.Windows.Input.Key.None, System.Windows.Input.ModifierKeys.None));
        Assert.True(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.System, System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.Alt));
        Assert.False(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.Enter, System.Windows.Input.Key.None, System.Windows.Input.ModifierKeys.None));
        Assert.False(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.Enter, System.Windows.Input.Key.None, System.Windows.Input.ModifierKeys.Alt));
        Assert.False(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.System, System.Windows.Input.Key.F4, System.Windows.Input.ModifierKeys.Alt));
        Assert.False(VisualiserWindow.IsFullScreenKey(System.Windows.Input.Key.System, System.Windows.Input.Key.Enter, System.Windows.Input.ModifierKeys.None));
    }

    [Fact]
    public void A_real_window_fills_exactly_its_monitor_with_no_border_in_full_screen_and_comes_back()
    {
        WpfThread.Run(() =>
        {
            VisualiserWindow w = new(_ => { }) { Left = 120, Top = 90, Width = 900, Height = 600, ShowActivated = false };
            try
            {
                w.Show();
                Assert.Equal(System.Windows.WindowStyle.SingleBorderWindow, w.WindowStyle);
                w.ToggleFullScreen();
                (PxRect window, PxRect monitor) = w.FullScreenRects();
                Assert.Equal(monitor, window);   // the whole monitor, rcMonitor and not the work area, so the taskbar is covered
                Assert.Equal(System.Windows.WindowStyle.None, w.WindowStyle);
                Assert.Equal(System.Windows.ResizeMode.NoResize, w.ResizeMode);
                (int cw, int ch) = FullScreenNative.ClientSize(new System.Windows.Interop.WindowInteropHelper(w).Handle);
                Assert.Equal((monitor.Width, monitor.Height), (cw, ch));   // no title, no border: the client area is the window
                w.RefitIfNeeded();   // already exactly on it: nothing changes
                Assert.Equal(monitor, w.FullScreenRects().Window);
                w.ToggleFullScreen();
                Assert.Equal(System.Windows.WindowStyle.SingleBorderWindow, w.WindowStyle);
                Assert.Equal(System.Windows.ResizeMode.CanResize, w.ResizeMode);
                Assert.Equal(System.Windows.WindowState.Normal, w.WindowState);
                Assert.Equal(900, w.Width, 1);
                Assert.Equal(600, w.Height, 1);
                Assert.False(w.FullScreen.IsFull);
            }
            finally
            {
                w.Close();
            }
        });
    }

    private sealed class Probe : IVisualiserScene, IWarpVertexFunction
    {
        public string Name => "Probe";

        public int Calls;

        public void Look(in SceneFrame frame, ref SceneLook look)
        {
            look.Recipe = VisualiserScenes.Recipe(0);
            look.Vertex = this;
        }

        public void Draw(in SceneFrame frame, DrawList list)
        {
            list.Marks[0] = new Mark { X0 = -0.5f, X1 = 0.5f, Width = 0.05f, Alpha = 1f, R = 1f, G = 1f, B = 1f, Layer = DrawLayer.Overlay };
            list.Marks[1] = new Mark { X0 = 0f, X1 = 0f, Width = 0.05f, Alpha = 1f, R = 1f, Layer = DrawLayer.Canvas };
        }

        public void Apply(float x, float y, float radius, float angle, ref float dx, ref float dy, ref float zoom, ref float rotation) => Calls++;
    }

    [Fact]
    public void The_registry_holds_the_eleven_built_in_scenes_and_every_scene_draws_through_it()
    {
        Assert.Equal(VisualiserEngine.SceneCount, SceneRegistry.Count);
        for (int i = 0; i < SceneRegistry.Count; i++)
        {
            Assert.Equal(VisualiserScenes.Names[i], SceneRegistry.Get(i).Name);
            VisualiserEngine e = Warm();
            Mark[] viaRegistry = new Mark[VisualiserEngine.MarkCount], direct = new Mark[VisualiserEngine.MarkCount];
            VisualiserScenes.Fill(i, e, viaRegistry);
            VisualiserScenes.FillBuiltIn(i, e, direct);
            Assert.Equal(direct, viaRegistry);
            SceneLook look = default;
            SceneRegistry.Get(i).Look(new SceneFrame(e), ref look);
            Assert.Equal(VisualiserScenes.BuiltInRecipe(i), look.Recipe);
            Assert.False(look.HasWarp || look.HasComposite);
            Assert.Null(look.Vertex);
        }

        Assert.Same(SceneRegistry.Get(3), SceneRegistry.Get(3 + SceneRegistry.Count));   // any number wraps
        Assert.Same(SceneRegistry.Get(SceneRegistry.Count - 1), SceneRegistry.Get(-1));
    }

    private static byte[] Render(bool throughLook, int scene, int frames)
    {
        VisualiserEngine e = new() { AutoCycle = false };
        e.Select(scene);
        VisualiserInput input = Beat();
        FeedbackBuffer fb = new();
        fb.Resize(256, 144);
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        for (int i = 0; i < frames; i++)
        {
            input.Heard = 2 + (i / 30.0);
            e.Update(1 / 30.0, input);
            if (throughLook)
            {
                SceneLook look = default;
                VisualiserScenes.Look(scene, e, ref look);
                Array.Clear(marks);
                SceneRegistry.Get(scene).Draw(new SceneFrame(e), new DrawList(marks));
                FeedbackPainter.Paint(fb, marks, look, e);
            }
            else
            {
                Array.Clear(marks);
                VisualiserScenes.FillBuiltIn(scene, e, marks);   // the way it was done before the registry
                FeedbackPainter.Paint(fb, marks, VisualiserScenes.BuiltInRecipe(scene), e);
            }
        }

        return [.. fb.Display, .. fb.Pixels];
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(9)]
    [InlineData(10)]
    public void A_frame_through_the_registry_is_pixel_identical_to_the_frame_made_directly(int scene)
    {
        Assert.Equal(Render(false, scene, 40), Render(true, scene, 40));
    }

    [Fact]
    public void A_scene_can_keep_a_stroke_off_the_canvas_or_off_the_top_and_can_give_a_vertex_function()
    {
        Probe probe = new();
        VisualiserEngine e = Warm();
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        probe.Draw(new SceneFrame(e), new DrawList(marks));
        FeedbackBuffer fb = new();
        fb.Resize(160, 96);
        SceneLook look = default;
        probe.Look(new SceneFrame(e), ref look);
        look.Recipe.Inject = 1f;
        look.Recipe.Border = 0f;
        look.Recipe.Dashes = 0f;
        look.Recipe.Tile = 0f;
        look.Recipe.Opacity = 1f;
        FeedbackPainter.Paint(fb, marks, look, e);
        Assert.True(probe.Calls > 0, "the grid did not ask the vertex function");
        int dot = ((48 * 160) + 80) * 4;
        Assert.True(fb.Pixels[dot + 2] > 0, "the canvas stroke is missing");   // the red stroke is in the canvas
        long wide = 0;
        for (int x = 50; x < 70; x++) wide += fb.Pixels[(((48 * 160) + x) * 4) + 1];   // green: only the white overlay line has any, and it is not in the canvas
        Assert.True(wide < 200, "the overlay-only line was drawn into the canvas: " + wide);
    }

    private sealed class Shift : IWarpVertexFunction
    {
        public void Apply(float x, float y, float radius, float angle, ref float dx, ref float dy, ref float zoom, ref float rotation) => dx = 0.25f;
    }

    [Fact]
    public void A_vertex_function_moves_where_the_grid_looks_and_none_leaves_the_picture_alone()
    {
        FeedbackBuffer a = new(), b = new();
        a.Resize(160, 96);
        b.Resize(160, 96);
        foreach (FeedbackBuffer f in new[] { a, b }) f.Stamp(40, 48, 40, 48, 4, 1f, 1f, 1f, 1f);
        WarpParams p = WarpParams.Identity;
        a.Step(p);
        b.Vertex = new Shift();
        b.Step(p);
        int plain = ((48 * 160) + 40) * 4, moved = ((48 * 160) + 40 - 12) * 4;   // 0.25 of half the short side is 12 pixels at this size, so the dot lands left of its place
        Assert.True(a.Pixels[plain] > 100);
        Assert.True(b.Pixels[plain] < a.Pixels[plain]);
        Assert.Equal(b.Pixels.Length, a.Pixels.Length);
        Assert.NotEqual(a.Pixels, b.Pixels);
        Assert.True(b.Pixels[moved] > 100, "the dot is 12 pixels to the left with the vertex function");   // #2531: was moved >= 0, a constant
        Assert.True(a.Pixels[moved] < b.Pixels[moved], "without the function the dot stays in its place");
    }

    [Fact]
    public void A_normal_stroke_covers_what_is_there_and_an_additive_one_adds_to_it()
    {
        FeedbackBuffer add = new(), over = new();
        add.Resize(160, 96);
        over.Resize(160, 96);
        foreach (FeedbackBuffer f in new[] { add, over }) f.Stamp(80, 48, 80, 48, 6, 1f, 1f, 1f, 1f);   // a white dot
        add.Stamp(80, 48, 80, 48, 6, 1f, 0f, 0f, 1f);
        over.Stamp(80, 48, 80, 48, 6, 1f, 0f, 0f, 1f, normal: true);
        int at = ((48 * 160) + 80) * 4;
        Assert.True(add.Pixels[at] > 200);   // still white: red added to white stays white
        Assert.True(over.Pixels[at] < 40);   // blue is covered
        Assert.True(over.Pixels[at + 2] > 200);
    }
}
