using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The look-ahead reading, stem colours, section titles, full screen state and scene transition of the Visualiser (no window needed).</summary>
public sealed class VisualiserTests
{
    // 50 ms steps: quiet, then a hit of the given level at the given second
    private static float[] Envelope(double seconds, params (double At, float Level)[] hits)
    {
        float[] env = new float[(int)(seconds * 1000 / LaneLevels.HopMs)];
        foreach ((double at, float level) in hits)
        {
            int i = (int)(at * 1000 / LaneLevels.HopMs);
            env[i] = level;
            if (i + 1 < env.Length) env[i + 1] = level * 0.5f;
        }

        return env;
    }

    [Fact]
    public void The_level_is_read_between_two_steps_and_is_zero_outside()
    {
        float[] env = [0f, 1f, 0f];
        Assert.Equal(0.5f, LookAhead.At(env, 0.025), 3);
        Assert.Equal(1f, LookAhead.At(env, 0.05), 3);
        Assert.Equal(0f, LookAhead.At(env, -1));
        Assert.Equal(0f, LookAhead.At(env, 5));
    }

    [Fact]
    public void The_window_ahead_finds_the_loudest_level_and_stays_inside_the_envelope()
    {
        float[] env = Envelope(3, (1.5, 0.8f));
        Assert.Equal(0.8f, LookAhead.Max(env, 1.0, 2.0), 3);
        Assert.Equal(0f, LookAhead.Max(env, 0, 1.0));
        Assert.Equal(0f, LookAhead.Max(env, 10, 11));
    }

    [Fact]
    public void An_onset_is_a_jump_above_the_steps_before_and_a_steady_level_has_none()
    {
        float[] env = Envelope(4, (1.0, 0.9f), (2.5, 0.5f));
        List<Onset> found = LookAhead.Onsets(env, 0, 4);
        Assert.Equal(2, found.Count);
        Assert.Equal(1.0, found[0].Time, 3);
        Assert.Equal(2.5, found[1].Time, 3);
        Assert.True(found[0].Strength > found[1].Strength);
        float[] steady = [.. Enumerable.Repeat(0.6f, 80)];
        Assert.Empty(LookAhead.Onsets(steady, 0.5, 3));
    }

    [Fact]
    public void The_next_onset_is_only_looked_for_inside_the_horizon()
    {
        float[] env = Envelope(6, (2.0, 0.9f), (5.0, 0.9f));
        Assert.Equal(2.0, LookAhead.Next(env, 1.2)!.Value.Time, 3);
        Assert.Null(LookAhead.Next(env, 2.5));   // 5.0 is more than a second away
        Assert.Equal(5.0, LookAhead.Next(env, 4.2)!.Value.Time, 3);
    }

    [Fact]
    public void The_buildup_grows_as_a_big_peak_comes_closer_and_is_zero_when_nothing_comes()
    {
        float[] energy = Envelope(4, (2.0, 1f));
        float far = LookAhead.Buildup(energy, 1.1);
        float near = LookAhead.Buildup(energy, 1.8);
        Assert.True(far > 0);
        Assert.True(near > far);
        Assert.Equal(0f, LookAhead.Buildup(energy, 3.0));
        Assert.Equal(0f, LookAhead.Buildup(new float[80], 1.0));
    }

    [Fact]
    public void Stems_get_colours_of_their_role_then_the_free_slots_and_the_theme_changes_them()
    {
        uint[] colours = StemPalette.Assign(["bass", "kick", "pluck", "lead"], StudioTheme.Neon);
        IReadOnlyList<uint> neon = StemPalette.Slots(StudioTheme.Neon);
        Assert.Equal(neon[2], colours[0]);
        Assert.Equal(neon[0], colours[1]);
        Assert.Equal(neon[1], colours[3]);
        Assert.Equal(4, colours.Distinct().Count());
        Assert.NotEqual(colours, StemPalette.Assign(["bass", "kick", "pluck", "lead"], StudioTheme.Dark));
        Assert.Equal(colours, StemPalette.Assign(["bass", "kick", "pluck", "lead"], StudioTheme.Neon));   // stable
    }

    [Fact]
    public void More_stems_than_colours_still_give_each_its_own_colour()
    {
        string[] names = [.. Enumerable.Range(0, 12).Select(i => "stem" + i)];
        Assert.Equal(12, StemPalette.Assign(names, StudioTheme.Neon).Distinct().Count());
    }

    private static SongTimeline Song() => SongTimeline.From([new SongSection("Intro", 1, 4), new SongSection("Drop", 5, 8)], 2.0);

    [Fact]
    public void Sections_are_placed_in_seconds_and_found_by_time()
    {
        SongTimeline song = Song();
        Assert.Equal("Intro", song.Current(0)!.Name);
        Assert.Equal("Drop", song.Current(8.0)!.Name);
        Assert.Equal("Drop", song.Next(3)!.Name);
        Assert.Null(song.Next(9));
        Assert.Null(song.Current(100));
    }

    [Fact]
    public void The_next_section_bleeds_in_during_the_last_beat_only()
    {
        SongTimeline song = Song();   // Drop starts at 8.0 s
        Assert.Equal(0, song.Bleed(6.0, 0.5));
        Assert.Equal(0, song.Bleed(7.4, 0.5));
        Assert.Equal(0.5, song.Bleed(7.75, 0.5), 3);
        Assert.True(song.Bleed(7.99, 0.5) > 0.95);
        Assert.Equal(0, song.Bleed(9.0, 0.5));   // nothing comes after Drop
    }

    [Fact]
    public void A_title_fades_in_holds_and_fades_out()
    {
        Assert.Equal(0, SongTimeline.TitleAlpha(-1));
        Assert.Equal(0.5, SongTimeline.TitleAlpha(0.25), 3);
        Assert.Equal(1, SongTimeline.TitleAlpha(1.5));
        Assert.Equal(0.5, SongTimeline.TitleAlpha(0.5 + 2.5 + 0.5), 3);
        Assert.Equal(0, SongTimeline.TitleAlpha(10));
    }

    [Fact]
    public void Full_screen_toggles_leaves_with_escape_and_hides_the_pointer_only_there_after_a_pause()
    {
        FullScreenState state = new();
        Assert.False(state.CursorHidden(100));
        Assert.True(state.Toggle(0));
        Assert.False(state.CursorHidden(1.0));
        Assert.True(state.CursorHidden(2.1));
        state.Moved(2.2);
        Assert.False(state.CursorHidden(3.0));
        Assert.True(state.Leave());
        Assert.False(state.IsFull);
        Assert.False(state.Leave());   // Esc outside full screen does nothing
        Assert.False(state.CursorHidden(100));
        Assert.True(state.Toggle(5));   // and it can be entered again
    }

    [Fact]
    public void A_transition_runs_from_zero_to_one_and_ends_on_the_new_scene()
    {
        SceneTransition t = new(4);
        Assert.True(t.Request(2, 10));
        Assert.True(t.Active);
        Assert.Equal(0, t.Progress);
        t.Advance(10 + (SceneTransition.DefaultSeconds / 2));
        Assert.InRange(t.Progress, 0.45, 0.55);
        Assert.Equal(0, t.Current);   // the old scene is still the one it morphs from
        Assert.Equal(2, t.Target);
        t.Advance(20);
        Assert.False(t.Active);
        Assert.Equal(2, t.Current);
        Assert.Equal(0, t.Progress);
    }

    [Theory]
    [InlineData(0.1, SceneTransition.MinSeconds)]
    [InlineData(5.0, SceneTransition.MaxSeconds)]
    [InlineData(1.0, 1.0)]
    public void A_transition_is_never_shorter_than_0_8_or_longer_than_1_5_seconds(double asked, double expected)
    {
        SceneTransition t = new(4);
        t.Request(1, 0, asked);
        Assert.Equal(expected, t.Length, 6);
    }

    [Fact]
    public void Both_scenes_are_part_of_every_moment_of_a_transition_and_the_ease_is_smooth()
    {
        SceneTransition t = new(4);
        t.Request(3, 0);
        double last = 0;
        for (double now = 0.05; now < SceneTransition.DefaultSeconds; now += 0.05)
        {
            t.Advance(now);
            Assert.True(t.Active);
            Assert.NotEqual(t.Current, t.Target);   // from and to are both known: both are drawn
            Assert.InRange(t.Eased, last, 1);
            last = t.Eased;
        }
    }

    [Fact]
    public void A_request_during_a_transition_waits_and_the_newest_one_wins()
    {
        SceneTransition t = new(4);
        t.Request(1, 0);
        Assert.True(t.Request(2, 0.2));
        Assert.True(t.Request(3, 0.3));
        Assert.Equal(1, t.Target);   // the running one is not broken
        Assert.Equal(3, t.Pending);
        Assert.Equal(3, t.Latest);
        Assert.False(t.Request(1, 0.4));   // asking for the one that runs cancels the wait
        Assert.Null(t.Pending);
        t.Request(3, 0.5);
        t.Advance(5);   // the first ends, the pending one starts at once
        Assert.True(t.Active);
        Assert.Equal(1, t.Current);
        Assert.Equal(3, t.Target);
        t.Advance(10);
        Assert.Equal(3, t.Current);
        Assert.False(t.Active);
    }

    [Fact]
    public void Asking_for_the_scene_that_shows_changes_nothing_and_scene_numbers_wrap()
    {
        SceneTransition t = new(4);
        Assert.False(t.Request(0, 0));
        Assert.False(t.Active);
        Assert.True(t.Request(-1, 0));
        Assert.Equal(3, t.Target);
    }

    [Fact]
    public void A_transition_lands_on_the_next_bar_line_when_one_is_between_0_8_and_1_5_seconds_away()
    {
        // bars of 2 s: at 1.0 s the next line is 2.0 (1.0 s away) 
        Assert.Equal(1.0, SceneTransition.LandingLength(1.0, 2.0, 0.5), 6);
        // at 0.5 s the bar line at 2.0 is 1.5 s away
        Assert.Equal(1.5, SceneTransition.LandingLength(0.5, 2.0, 0.5), 6);
        // at 0.0 s the line at 2.0 is too far: the beat line at 1.0 is used
        Assert.Equal(1.0, SceneTransition.LandingLength(0.0, 2.0, 0.5), 6);
        // no grid fits: the default
        Assert.Equal(SceneTransition.DefaultSeconds, SceneTransition.LandingLength(0.3, 0, 0), 6);
        double length = SceneTransition.LandingLength(37.3, 1.9, 0.475);
        Assert.InRange(length, SceneTransition.MinSeconds, SceneTransition.MaxSeconds);
        double land = (37.3 + length) / 0.475;   // no bar line fits, so it lands on a beat line
        Assert.Equal(0, land - Math.Round(land), 6);
    }

    private static VisualiserInput Playing(double heard, float[] env, SongTimeline? sections = null) => new()
    {
        Playing = true,
        Heard = heard,
        Stems = [new StemFeed { Name = "kick", Envelope = env }],
        SecondsPerBar = 2,
        Sections = sections,
    };

    [Fact]
    public void A_hit_flies_in_and_lands_exactly_when_its_onset_is_heard_and_bursts_once()
    {
        VisualiserEngine e = new();
        float[] env = Envelope(6, (3.0, 0.9f));
        e.Update(0.016, Playing(2.2, env));
        Assert.True(e.LookAheadActive);
        Assert.Single(e.Incoming);
        Assert.Equal(3.0, e.Incoming[0].Time, 3);
        Assert.True(e.Stems[0].Anticipation > 0.1f);
        Assert.True(e.RingProgress > 0f);
        e.Update(0.016, Playing(2.9, env));
        Assert.Single(e.Incoming);   // not landed yet: no burst
        Assert.All(e.Sparks, s => Assert.True(s.Life <= 0));
        e.Update(0.016, Playing(3.01, env));
        Assert.Contains(e.Sparks, s => s.Life > 0);
        int alive = e.Sparks.Count(s => s.Life > 0);
        e.Update(0.016, Playing(3.02, env));
        Assert.True(e.Sparks.Count(s => s.Life > 0) <= alive);   // landed once: no second burst
        e.Update(0.016, Playing(3.4, env));
        Assert.Empty(e.Incoming);
    }

    [Fact]
    public void A_hit_is_scheduled_once_and_a_seek_forgets_what_was_on_its_way()
    {
        VisualiserEngine e = new();
        float[] env = Envelope(10, (3.0, 0.9f));
        e.Update(0.016, Playing(2.2, env));
        e.Update(0.016, Playing(2.25, env));
        Assert.Single(e.Incoming);
        e.Update(0.016, Playing(8.0, env));   // a seek
        Assert.Empty(e.Incoming);
        e.Update(0.016, Playing(2.3, env));   // and back: it is found again
        Assert.Single(e.Incoming);
    }

    [Fact]
    public void Without_a_take_the_stage_reacts_to_the_live_level_and_has_no_look_ahead()
    {
        VisualiserEngine e = new();
        VisualiserInput quiet = new() { Playing = true, Heard = 1, Stems = [new StemFeed { Name = "x", Live = 0.02f }] };
        for (int i = 0; i < 5; i++) e.Update(0.016, quiet);
        Assert.False(e.LookAheadActive);
        Assert.Empty(e.Incoming);
        Assert.Equal(0f, e.Stems[0].Anticipation);
        VisualiserInput hit = new() { Playing = true, Heard = 1.1, Stems = [new StemFeed { Name = "x", Live = 0.9f }] };
        e.Update(0.016, hit);
        Assert.Contains(e.Sparks, s => s.Life > 0);   // it reacts, a moment after the sound
        Assert.True(e.Stems[0].Level > 0.8f);
    }

    [Fact]
    public void A_scene_can_be_drawn_before_the_first_frame_has_run()
    {
        VisualiserEngine e = new();   // no Update yet: the window draws once before its first frame
        Mark[] marks = new Mark[VisualiserEngine.MarkCount];
        for (int scene = 0; scene < VisualiserEngine.SceneCount; scene++) VisualiserScenes.Fill(scene, e, marks);
    }

    [Fact]
    public void Nothing_playing_gives_a_calm_idle_stage_with_one_stem_and_no_title()
    {
        VisualiserEngine e = new();
        e.Update(0.016, new VisualiserInput());
        Assert.False(e.Playing);
        Assert.Single(e.Stems);
        Assert.Equal(0, e.TitleAlpha);
        Assert.Equal(0f, e.Bleed);
    }

    [Fact]
    public void A_new_section_shows_its_title_and_the_next_one_bleeds_in_during_the_last_beat()
    {
        VisualiserEngine e = new();
        float[] env = new float[400];
        e.Update(0.016, Playing(1.0, env, Song()));
        for (int i = 0; i < 40; i++) e.Update(0.016, Playing(1.0 + (i * 0.016), env, Song()));
        Assert.Equal("Intro", e.Title);
        Assert.True(e.TitleAlpha > 0.5);
        Assert.Equal(0f, e.Bleed);
        e.Update(0.016, Playing(7.8, env, Song()));   // the beat before Drop (a beat is 0.5 s)
        Assert.True(e.Bleed > 0.3f);
        e.Update(0.016, Playing(8.2, env, Song()));
        Assert.Equal("Drop", e.Title);
    }

    [Fact]
    public void A_scene_change_asked_while_playing_lands_on_a_beat_or_bar_line()
    {
        VisualiserEngine e = new();
        float[] env = new float[400];
        e.Update(0.016, Playing(5.3, env));
        e.Select(1);
        Assert.True(e.Transition.Active);
        Assert.InRange(5.3 + e.Transition.Length, 5.3 + SceneTransition.MinSeconds, 5.3 + SceneTransition.MaxSeconds);
        double land = (5.3 + e.Transition.Length) / 0.5;   // the bar line is too far: a beat line
        Assert.Equal(0, land - Math.Round(land), 6);
    }

    [Fact]
    public void The_automatic_change_starts_so_that_it_lands_on_the_start_of_the_next_section()
    {
        VisualiserEngine e = new() { AutoCycle = true };
        float[] env = new float[400];
        e.Update(0.016, Playing(3.0, env, Song()));   // Drop is 5 s away: too early
        Assert.False(e.Transition.Active);
        e.Update(0.016, Playing(6.9, env, Song()));   // 1.1 s left
        Assert.True(e.Transition.Active);
        Assert.Equal(1.1, e.Transition.Length, 3);
    }

    [Fact]
    public void Every_scene_has_the_same_number_of_strokes_so_that_any_two_can_morph_and_nothing_is_not_a_number()
    {
        VisualiserEngine e = new();
        float[] env = Envelope(10, (3.0, 0.9f), (3.5, 0.6f));
        VisualiserInput input = new()
        {
            Playing = true,
            Heard = 2.6,
            Stems = [new StemFeed { Name = "kick", Envelope = env }, new StemFeed { Name = "lead", Envelope = env }],
            Bands = [.. Enumerable.Repeat(-30.0, 24)],
            SecondsPerBar = 2,
        };
        for (int i = 0; i < 20; i++)
        {
            input.Heard += 0.016;
            e.Update(0.016, input);
        }

        Mark[][] scenes = [.. Enumerable.Range(0, VisualiserEngine.SceneCount).Select(_ => new Mark[VisualiserEngine.MarkCount])];
        for (int s = 0; s < scenes.Length; s++)
        {
            VisualiserScenes.Fill(s, e, scenes[s]);
            Assert.All(scenes[s], m => Assert.True(float.IsFinite(m.X0 + m.Y0 + m.X1 + m.Y1 + m.Width + m.Alpha)));
            Assert.Contains(scenes[s], m => m.Alpha > 0.1f);
        }

        Mark[] mixed = new Mark[VisualiserEngine.MarkCount];
        VisualiserScenes.Blend(scenes[0], scenes[1], 0, mixed);
        Assert.Equal(scenes[0][5].X1, mixed[5].X1, 4);   // at 0 it is the first scene
        VisualiserScenes.Blend(scenes[0], scenes[1], 1, mixed);
        Assert.Equal(scenes[1][5].X1, mixed[5].X1, 4);   // at 1 it is the second
        VisualiserScenes.Blend(scenes[0], scenes[1], 0.5, mixed);
        Assert.All(mixed, m => Assert.True(float.IsFinite(m.X0 + m.Y0 + m.X1 + m.Y1 + m.Alpha)));
        Assert.Contains(mixed, m => m.Alpha > 0.1f);   // halfway something is drawn: no blank frame between scenes
    }
}
