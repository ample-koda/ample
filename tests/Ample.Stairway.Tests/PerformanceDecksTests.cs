using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>PF8 to PF11: the pure parts of the song decks: the key, the sync, the transitions with the crossfader override, the layout presets and the clock of a set at another speed.</summary>
public sealed class PerformanceDecksTests
{
    private static readonly double[] FMinorNotes = Weights(("F", 4), ("G", 1), ("Ab", 3), ("Bb", 2), ("C", 3), ("Db", 2), ("Eb", 1));

    private static double[] Weights(params (string Name, double Beats)[] notes)
    {
        string[] names = ["C", "Db", "D", "Eb", "E", "F", "Gb", "G", "Ab", "A", "Bb", "B"];
        double[] w = new double[12];
        foreach ((string n, double beats) in notes) w[Array.IndexOf(names, n)] += beats;
        return w;
    }

    [Fact]
    public void A_key_is_guessed_from_the_time_the_notes_sound_and_named_with_its_relative()
    {
        MusicalKey? key = KeyGuess.Of(FMinorNotes);
        Assert.Equal(new MusicalKey(5, true), key);
        Assert.Equal("F minor", key!.Value.ToString());
        Assert.Equal("Ab major", key.Value.Relative.ToString());
        Assert.Null(KeyGuess.Of(Weights(("C", 1), ("E", 1))));   // too little to say
        Assert.Null(KeyGuess.Of([1, 2, 3]));
        Assert.Equal(new MusicalKey(0, false), KeyGuess.Of(Weights(("C", 4), ("D", 1), ("E", 3), ("F", 2), ("G", 4), ("A", 2), ("B", 1))));
    }

    [Fact]
    public void Two_keys_fit_when_they_share_their_notes_or_are_a_fifth_apart()
    {
        MusicalKey fMinor = new(5, true), abMajor = new(8, false), cMinor = new(0, true), dMajor = new(2, false), gMajor = new(7, false), cMajor = new(0, false);
        Assert.Equal(KeyFit.Same, KeyGuess.Fit(fMinor, abMajor));   // relative keys
        Assert.Equal(KeyFit.Same, KeyGuess.Fit(fMinor, fMinor));
        Assert.Equal(KeyFit.Fifth, KeyGuess.Fit(fMinor, cMinor));   // a fifth up
        Assert.Equal(KeyFit.Fifth, KeyGuess.Fit(cMajor, gMajor));
        Assert.Equal(KeyFit.Clash, KeyGuess.Fit(cMajor, dMajor));
        Assert.Equal(KeyFit.Unknown, KeyGuess.Fit(null, cMajor));
        Assert.Equal("Ab major (relative of F minor ✓)", KeyGuess.Text(fMinor, abMajor));
        Assert.Equal("key unknown", KeyGuess.Text(fMinor, null));
        Assert.Contains("clashes", KeyGuess.Text(cMajor, dMajor), StringComparison.Ordinal);
    }

    [Fact]
    public void The_sync_makes_B_follow_A_inside_eight_percent_and_lines_up_on_the_next_phrase()
    {
        SyncState sync = DeckSync.Of(128, 124, heardBar: 17, phrase: 8);
        Assert.True(sync.Locked);
        Assert.Equal(128.0 / 124, sync.Speed, 6);
        Assert.Equal(25, sync.StartBar);   // the next phrase of 8 bars after bar 17 starts on bar 25
        Assert.Contains("124 → 128", sync.Text, StringComparison.Ordinal);
        Assert.Contains("bar 25", sync.Text, StringComparison.Ordinal);

        SyncState apart = DeckSync.Of(128, 100, 3);
        Assert.False(apart.Locked);
        Assert.Equal(1, apart.Speed);
        Assert.False(DeckSync.Of(0, 120, 1).Locked);
        Assert.Equal("B has the tempo of A already (120), bars line up on the next phrase (bar 17).", DeckSync.Of(120, 120, 1).Text);
    }

    [Theory]
    [InlineData(1, 8, 9)]
    [InlineData(8, 8, 9)]
    [InlineData(9, 8, 17)]
    [InlineData(17, 8, 25)]
    [InlineData(16, 8, 17)]
    [InlineData(5, 4, 9)]
    public void The_next_phrase_starts_after_the_bar_that_is_heard(int heard, int phrase, int expected) => Assert.Equal(expected, DeckSync.PhraseBar(heard, phrase));

    [Fact]
    public void A_cut_takes_over_on_the_bar_a_fade_crosses_with_equal_power_and_an_echo_rings_out_in_halves()
    {
        Assert.Equal((1.0, 0.0), DeckTransitions.GainsAt(TransitionKind.Cut, 0, -0.5, null));
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Cut, 0, 0, null));

        (double a, double b) = DeckTransitions.GainsAt(TransitionKind.Fade, 8, 4, null);
        Assert.Equal(1.0, (a * a) + (b * b), 6);   // equal power halfway: both are about 0.707
        Assert.Equal(Math.Sqrt(0.5), a, 6);
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Fade, 8, 8, null));

        Assert.Equal(0.5, DeckTransitions.GainsAt(TransitionKind.Echo, 4, 0.2, null).A, 6);
        Assert.Equal(0.25, DeckTransitions.GainsAt(TransitionKind.Echo, 4, 1.5, null).A, 6);
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Echo, 4, 4, null));
        Assert.Equal(1, DeckTransitions.GainsAt(TransitionKind.Echo, 4, 0.2, null).B);
        Assert.True(DeckTransitions.Done(TransitionKind.Merge, 16, 16));
        Assert.False(DeckTransitions.Done(TransitionKind.Merge, 16, 15.9));
    }

    [Fact]
    public void A_merge_takes_the_lanes_over_one_after_the_other_and_never_plays_two_basses()
    {
        const int Bars = 16;
        // lead is over before the middle, the drums only start after it
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, 6, PerformanceRole.Lead));
        Assert.Equal((1.0, 0.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, 7.9, PerformanceRole.Drums));
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, 16, PerformanceRole.Drums));

        // the bass is swapped at once at the middle: before it only A, after it only B, and at no moment both
        for (double p = 0; p <= Bars; p += 0.25)
        {
            (double a, double b) = DeckTransitions.GainsAt(TransitionKind.Merge, Bars, p, PerformanceRole.Bass);
            Assert.True(a == 0 || b == 0, $"two basses at bar {p}");
        }

        Assert.Equal((1.0, 0.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, 7.75, PerformanceRole.Bass));
        Assert.Equal((0.0, 1.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, 8, PerformanceRole.Bass));
        Assert.Equal((1.0, 0.0), DeckTransitions.GainsAt(TransitionKind.Merge, Bars, -1, PerformanceRole.Lead));   // before it starts: A only

        IReadOnlyList<(PerformanceRole Role, double From, double To)> plan = DeckTransitions.MergePlan();
        Assert.Equal(PerformanceRoles.All, plan.Select(p => p.Role));
        Assert.Equal(0, plan.Single(p => p.Role == PerformanceRole.Lead).From);
        Assert.Equal(1, plan.Single(p => p.Role == PerformanceRole.Drums).To);
        (PerformanceRole _, double from, double to) = plan.Single(p => p.Role == PerformanceRole.Bass);
        Assert.Equal(from, to);   // a swap has no length
    }

    [Fact]
    public void The_hand_on_the_crossfader_overrides_the_plan_and_the_plan_goes_on_when_it_lets_go()
    {
        (double A, double B) plan = DeckTransitions.GainsAt(TransitionKind.Fade, 8, 2, null);
        (double A, double B) held = DeckTransitions.WithHand(plan, true, 1);
        Assert.Equal((0.0, 1.0), held);                                  // the fader is at B: only B, whatever the plan says
        Assert.Equal(plan, DeckTransitions.WithHand(plan, false, 1));    // let go: the plan again
        Assert.NotEqual(plan, held);
    }

    [Fact]
    public void A_set_that_plays_faster_has_shorter_bars_on_the_mix_clock()
    {
        Assert.Equal(96000, DeckClock.BarDeviceFrames(96000, 48000, 48000, 1));
        Assert.Equal(48000, DeckClock.BarDeviceFrames(96000, 48000, 48000, 2));
        Assert.Equal(88200L, DeckClock.BarDeviceFrames(96000, 48000, 44100, 1));
        Assert.Equal(96000, DeckClock.BarDeviceFrames(96000, 48000, 0, 1));   // no device rate yet: the song's
    }

    [Fact]
    public void The_presets_make_five_lanes_or_three_and_a_saved_one_keeps_the_clips_the_other_song_has()
    {
        List<QuickBlock> blocks =
        [
            new("kick-loop", "sequencer", [(1, 8)]), new("bass-sub", "synth", [(1, 8)]), new("lead-hook", "synth", [(5, 4)]),
            new("pad-warm", "synth", [(1, 8)]), new("riser", "synth", [(7, 2)]),
        ];
        QuickPlan quick = DeckPresets.Apply(DeckPresets.QuickName, blocks);
        Assert.Equal(5, quick.Layout.Lanes.Count);

        QuickPlan minimal = DeckPresets.Apply(DeckPresets.MinimalName, blocks);
        Assert.Equal(["Drums", "Bass", "Rest"], minimal.Layout.Lanes.Select(l => l.Name));
        Assert.Equal(3, minimal.Layout.Lane("Rest")!.Clips.Count);   // lead, pad and riser
        Assert.Equal('A', minimal.Layout.Decks["Bass"]);
        Assert.Equal('B', minimal.Layout.Decks["Rest"]);
        Assert.NotEmpty(minimal.Layout.Scenes);

        // a saved preset of a set that has a block the other song does not have: that clip is dropped, the rest stays
        PerformanceLayout mine = quick.Layout.AddLane("Extra").Layout!.AddClip("Extra", "gone", "Gone").Layout!;
        QuickPlan other = DeckPresets.Apply("Mine", blocks.Where(b => b.Name != "riser").ToList(), mine);
        Assert.DoesNotContain(other.Layout.Lanes, l => l.Name == "Extra");
        Assert.DoesNotContain(other.Layout.Lanes.SelectMany(l => l.Clips), c => c.Id == "riser");

        // nothing fits: Quick start instead
        Assert.Equal(quick.Layout.Lanes.Count, DeckPresets.Apply("Mine", blocks, PerformanceLayout.Empty.AddLane("Only").Layout!.AddClip("Only", "nothing", "N").Layout!).Layout.Lanes.Count);
    }

    [Fact]
    public void Saved_presets_are_kept_by_name_with_a_cap_and_the_names_of_the_built_in_ones_are_refused()
    {
        PerformanceLayout layout = PerformanceLayout.Empty.AddLane("A").Layout!.AddClip("A", "x", "X").Layout!;
        IReadOnlyDictionary<string, PerformanceLayout> none = new Dictionary<string, PerformanceLayout>();
        (IReadOnlyDictionary<string, PerformanceLayout>? one, string? reason) = DeckPresets.With(none, " Club 1 ", layout);
        Assert.Null(reason);
        Assert.Contains("Club 1", one!.Keys);
        Assert.NotNull(DeckPresets.With(none, DeckPresets.QuickName, layout).Reason);
        Assert.NotNull(DeckPresets.With(none, "", layout).Reason);
        Assert.NotNull(DeckPresets.With(none, "x", PerformanceLayout.Empty).Reason);

        IReadOnlyDictionary<string, PerformanceLayout> full = none;
        for (int i = 0; i < DeckPresets.MaxSaved; i++) full = DeckPresets.With(full, "p" + i, layout).Saved!;
        Assert.NotNull(DeckPresets.With(full, "one more", layout).Reason);
        Assert.Null(DeckPresets.With(full, "p0", layout).Reason);   // replacing one is fine

        IReadOnlyDictionary<string, PerformanceLayout> back = DeckPresets.Parse(DeckPresets.ToJson(one));
        Assert.Equal("x", back["Club 1"].Lane("A")!.Clips[0].Id);
    }

    [Fact]
    public void The_countdown_ring_is_full_at_four_bars_and_empties_towards_the_bar()
    {
        Assert.Equal(1, CountdownRing.Fill(9));
        Assert.Equal(0.5, CountdownRing.Fill(2));
        Assert.Equal(0, CountdownRing.Fill(0));
    }
}
