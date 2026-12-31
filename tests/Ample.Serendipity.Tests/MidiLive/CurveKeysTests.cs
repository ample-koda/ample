using System.Diagnostics;
using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// A knob is heard under a key while it moves, in the note that is held, with the song stopped. On a parameter with a curve it is not written and the next key has it too
/// (<see cref="CurveTurns"/>); the curve is followed again after a Release. On another one it is written once, and that text changes no sound. The output has no device.
/// </summary>
[Collection(KnobTapeAlone.Name)]
[KnobsClean]
public sealed class CurveKeysTests : IAsyncLifetime
{
    private const int Rate = 44100;
    private const string Bright = "auto(1:8000, 3:8000)", Even = "auto(1:0, 3:0)";
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-curve-keys-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] buffer = new byte[441 * 8];
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private LiveInstruments? live;
    private IWaveProvider? device;

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), global::Ample.Testing.RepoRoot.Folder);
        output.LiveLatency = LiveLatencyChoices.Safe;
        device = output.AttachForTests(new AudioMix(Rate, 2));
        live = NewKeys(output);
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.All });
    }

    // the end of the test lets go of it: made here, because the analyzer looks for a class that is disposable (CA1001)
    private static LiveInstruments NewKeys(StudioAudioOutput output) => new(output, Spec) { Playhead = () => 0 };

    public Task DisposeAsync()
    {
        live!.Dispose();
        output.Dispose();
        // the session writes its Redux steps into the journal on a thread of its own and its Dispose does not wait for them: emptied first, as the window does
        Assert.True(session!.FlushRedux(TimeSpan.FromSeconds(10)), "the Redux steps are not written");
        session.Dispose();
        TestFolders.DeleteWhenFree(folder);
        return Task.CompletedTask;
    }

    private static string Text(string synth, string gain = Even, string effect = "", string last = "level") =>
        "composition \"held\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 1 for 1 {\n" + synth + "  from tune.notes -> notes\n}\n\nvolume level {\n  gain " + gain + "\n  from lead.audio -> audio\n}\n\n" + effect
        + "master out {\n  tail off\n  from " + last + ".audio -> audio\n}\n";

    private static string Flat(string cutoff) => "  wave saw\n  cutoff " + cutoff + "\n";

    private static string Sections(string cutoff) => "  osc 1 {\n    wave saw\n  }\n  filter 1 {\n    type lowpass\n    cutoff " + cutoff + "\n  }\n";

    // the song on the screen, its synth under the keys
    private void With(string text, Action<SongDocument, ILiveInstrument> test) => WpfThread.Run(() =>
    {
        SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
        File.WriteAllText(session!.FirstSong, text);
        SongDocument song = new(session, session.FirstSong, text);
        Func<SongDocument?>? shown = KnobTape.Shown;
        CurveTurns.Turned += live!.TurnKnobs;
        try
        {
            WpfThread.PumpUntil(() => song.Parsed is not null);
            KnobTape.Shown = () => song;
            ILiveInstrument keys = live.ForSong(LiveTarget.Melody, session.Parse(text), Spec, session.ProjectRoot, "lead", 0, session, song.Path, text)!;
            Assert.Equal("lead", live.SoundOf(LiveTarget.Melody));
            Settle();
            test(song, keys);
        }
        finally
        {
            KnobTape.Close();
            CurveTurns.Release();
            CurveTurns.Closed(song.Path);   // as the Studio: a value that was written and not yet seen is not held for the next row
            Settle();
            CurveTurns.Turned -= live.TurnKnobs;
            KnobTape.Shown = shown;
            song.Close();
        }
    });

    // what a knob asked is made, and the effects after the instrument with it
    private void Settle() => Assert.True(
        SpinWait.SpinUntil(() => live!.Curves.IsCompleted && live.Effects.IsCompleted && live.Follow(), TimeSpan.FromSeconds(60)), "the sound is not made");

    // the peak of the last of these buffers; a note that stops on the way fails
    private float Heard(string otherwise)
    {
        float last = 0;
        for (int i = 0; i < 60; i++)
        {
            device!.Read(buffer, 0, buffer.Length);
            last = output.Peak;
            Assert.True(last > 1e-4f, otherwise);
        }

        return last;
    }

    private float Press(ILiveInstrument keys)
    {
        keys.NoteOn(1, 60, 100, Stopwatch.GetTimestamp());
        Until(p => p > 0.001f, "the key is not heard");
        return Heard("the note stopped by itself");
    }

    private void Up(ILiveInstrument keys)
    {
        keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
        Until(_ => Change() < 1e-4f, "the note hangs");
    }

    // how much the last buffer moves, the side that moves most: after a note the filter of a synth can stay on a small constant, which is no sound
    private float Change()
    {
        ReadOnlySpan<float> samples = System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(buffer);
        float most = 0;
        for (int side = 0; side < 2; side++)
        {
            float low = samples[side], high = samples[side];
            for (int i = side + 2; i < samples.Length; i += 2) (low, high) = (Math.Min(low, samples[i]), Math.Max(high, samples[i]));
            most = Math.Max(most, high - low);
        }

        return most;
    }

    private void Until(Func<float, bool> heard, string otherwise)
    {
        Stopwatch limit = Stopwatch.StartNew();
        List<float> peaks = [];   // a failure says whether the sound went on, or the machine stood still
        double slowest = 0;
        do
        {
            TimeSpan before = limit.Elapsed;
            device!.Read(buffer, 0, buffer.Length);
            slowest = Math.Max(slowest, (limit.Elapsed - before).TotalSeconds);
            peaks.Add(output.Peak);
            if (limit.Elapsed > TimeSpan.FromSeconds(30))   // test-pattern-ok: a limit for a note that never comes or never ends, no budget
            {
                Assert.Fail($"{otherwise}: {peaks.Count} buffers of 10 ms in {limit.Elapsed.TotalSeconds:0.0} s, the slowest read {slowest:0.0} s; peak at buffer 1, 100, 1000 and now "
                    + $"{peaks[0]}, {peaks[Math.Min(99, peaks.Count - 1)]}, {peaks[Math.Min(999, peaks.Count - 1)]}, {peaks[^1]}; {live!.LeavingCount} sounds that were replaced");
            }
        }
        while (!heard(output.Peak));
    }

    private static double Db(float now, float before) => 20 * Math.Log10(now / before);

    private static void Move(string block, string parameter, string value) => FuseChainHost.Preview(block, parameter, value);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cutoff_with_a_curve_is_turned_in_the_note_that_is_held(bool sections)
    {
        string name = sections ? "filter1.cutoff" : "cutoff";
        With(Text(sections ? Sections(Bright) : Flat(Bright)), (song, keys) =>
        {
            string before = song.Text;
            float open = Press(keys);
            Move("lead", name, "100 Hz");   // the knob still moves
            Settle();
            float moving = Heard("the note stopped at the turn");
            Assert.True(Db(moving, open) < -6, $"the turn is not heard while the knob moves: {Db(moving, open):0.0} dB");
            song.SetParameter("lead", name, "100 Hz");   // it is let go
            Settle();
            Assert.InRange(Db(Heard("the note stopped when the knob was let go"), moving), -1, 1);
            Assert.Equal(before, song.Text);
            Up(keys);
            Assert.InRange(Db(Press(keys), moving), -1, 1);   // the next key too
            CurveTurns.Release();
            Settle();
            Assert.InRange(Db(Heard("the note stopped at the curve"), open), -1, 1);
            Up(keys);
            Assert.InRange(Db(Press(keys), open), -1, 1);
            Up(keys);
            Assert.Equal(before, song.Text);
        });
    }

    // Pins: the first encoder of a synth with sections turned the flat cutoff, which its sections replace: nothing was heard, and on release a dead line was written
    [Theory]
    [InlineData(Bright, "8000 Hz")]
    [InlineData("3400", "3400 Hz")]
    public void The_first_encoder_of_a_synth_with_sections_turns_the_cutoff_that_is_heard(string cutoff, string start) => With(Text(Sections(cutoff)), (song, keys) =>
    {
        song.SelectBlock("lead");
        LaunchkeyStudio surface = new(() => song, () => null, _ => { }, () => 0);
        LaunchkeyKnob first = surface.Knobs(LaunchkeyKnobPage.Plugin)[0];
        Assert.Equal(("filter1.cutoff", start), (first.Name, first.Text));
        string before = song.Text;
        float open = Press(keys);
        surface.Turn(first.Key, 0.54, false);   // about 100 Hz
        Settle();
        float moving = Heard("the note stopped at the turn");
        Assert.True(Db(moving, open) < -6, $"the turn is not heard: {Db(moving, open):0.0} dB");
        string said = surface.Turn(first.Key, 0.54, true)!;
        Settle();
        Assert.InRange(Db(Heard("the note stopped when the encoder rested"), moving), -1, 1);
        BlockNode block = session!.Parse(song.Text).Blocks.Single(b => b.Name == "lead");
        Assert.DoesNotContain(block.Parameters, p => p.Name == "cutoff");
        if (cutoff == Bright)
        {
            Assert.Equal(before, song.Text);
            Assert.Equal(said, surface.Knobs(LaunchkeyKnobPage.Plugin)[0].Text);   // it stands where it was turned to
        }
        else
        {
            Assert.Contains("    cutoff " + said, song.Text, StringComparison.Ordinal);
        }

        Up(keys);
    });

    // Pins: the attack of a synth without an amp section was not heard, and took the held cutoff with it
    [Fact]
    public void An_envelope_that_is_not_written_is_heard_and_leaves_the_held_cutoff() => With(Text(Sections(Bright)), (song, keys) =>
    {
        song.SelectBlock("lead");
        LaunchkeyStudio surface = new(() => song, () => null, _ => { }, () => 0);
        IReadOnlyList<LaunchkeyKnob> page = surface.Knobs(LaunchkeyKnobPage.Plugin);
        Assert.Equal(("filter1.cutoff", "amp.attack"), (page[0].Name, page[2].Name));
        surface.Turn(page[0].Key, 0.54, false);   // about 100 Hz, held: the cutoff follows a curve
        surface.Turn(page[0].Key, 0.54, true);
        Settle();
        float dull = Press(keys);
        Up(keys);
        surface.Turn(page[2].Key, 0.74, false);   // about 3 s
        Settle();
        // a device reads all the time: the instrument takes new values at a buffer, and the key comes after it
        for (int i = 0; i < 20; i++) device!.Read(buffer, 0, buffer.Length);
        float slow = Press(keys);
        Assert.True(Db(slow, dull) < -6, $"the attack is not heard: {Db(slow, dull):0.0} dB");
        Up(keys);
        surface.Turn(page[2].Key, 0.74, true);
        Settle();
        Assert.Contains("amp {", song.Text, StringComparison.Ordinal);
        Assert.Contains(Bright, song.Text, StringComparison.Ordinal);
        Assert.InRange(Db(Press(keys), slow), -1, 1);
        Up(keys);
    });

    [Fact]
    public void A_value_that_cannot_be_placed_leaves_the_others()
    {
        AmpleDocument doc = session!.Parse(Text(Sections(Bright)));
        BlockNode lead = doc.Blocks.First(b => b.Name == "lead");
        HeardKnobs turned = new(
        [
            new TurnedKnob("a", "lead", "filter1.cutoff", Bright, "100 Hz"), new TurnedKnob("a", "lead", "amp.attack", string.Empty, "3000 ms"),
            new TurnedKnob("a", "lead", "nothing.here", string.Empty, "1"),
        ]);
        BlockNode heard = turned.Over(doc, "a", lead, lead, Spec);
        Assert.Equal(("100 Hz", "3000 ms"), (CurveTargets.Written(heard, "filter1.cutoff"), CurveTargets.Written(heard, "amp.attack")));
    }

    // Pins: an encoder turned away and back before the knobs were read again wrote only the way there
    [Fact]
    public void An_encoder_that_comes_back_before_the_knobs_are_read_again_is_written() => With(Text(Sections("3400")), (song, _) =>
    {
        song.SelectBlock("lead");
        LaunchkeyStudio surface = new(() => song, () => null, _ => { }, () => 0);
        LaunchkeyKnob first = surface.Knobs(LaunchkeyKnobPage.Plugin)[0];
        string there = surface.Turn(first.Key, 0.54, true)!;
        Assert.Contains("    cutoff " + there, song.Text, StringComparison.Ordinal);
        string back = surface.Turn(first.Key, first.Norm, true)!;
        Assert.Contains("    cutoff " + back, song.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("    cutoff " + there, song.Text, StringComparison.Ordinal);
    });

    [Theory]
    [InlineData("lead", "gain", "  wave triangle\n  gain " + Even + "\n")]
    [InlineData("level", "gain", "  wave triangle\n")]   // an effect after the instrument
    public void A_gain_with_a_curve_is_turned_in_the_note_that_is_held(string block, string name, string synth) => With(Text(synth), (song, keys) =>
    {
        string before = song.Text;
        float full = Press(keys);
        Move(block, name, "-20 dB");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);
        song.SetParameter(block, name, "-20 dB");
        Settle();
        Up(keys);
        Assert.InRange(Db(Press(keys), full), -21, -19);
        CurveTurns.Release();
        Settle();
        Assert.InRange(Db(Heard("the note stopped at the curve"), full), -1, 1);
        Up(keys);
        Assert.Equal(before, song.Text);
    });

    // Esc puts back what was heard before the movement: the curve, or the value the knob was held at
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, -10)]
    public void A_movement_that_is_taken_back_is_not_heard_any_more(bool held, double expected) => With(Text("  wave triangle\n  gain " + Even + "\n"), (song, keys) =>
    {
        float full = Press(keys);
        if (held)
        {
            Move("lead", "gain", "-10 dB");
            song.SetParameter("lead", "gain", "-10 dB");
        }

        Move("lead", "gain", "-20 dB");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);
        KnobTape.Cancel("lead", "gain");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at Esc"), full), expected - 1, expected + 1);
        Up(keys);
    });

    // while a take listens the tape holds the knob, and the song is followed again after it
    [Fact]
    public void A_turn_that_a_take_keeps_sounds_until_the_take_ends() => With(Text("  wave triangle\n  gain " + Even + "\n"), (song, keys) =>
    {
        Func<bool> wanted = KnobTape.Wanted;
        try
        {
            KnobTape.Wanted = () => true;
            KnobTape.Open(song);
            float full = Press(keys);
            Move("lead", "gain", "-20 dB");
            song.SetParameter("lead", "gain", "-20 dB");
            Settle();
            Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);
            Assert.NotEmpty(KnobTape.Close());
            Settle();
            Assert.InRange(Db(Heard("the note stopped at the end of the take"), full), -1, 1);
            Up(keys);
        }
        finally
        {
            KnobTape.Wanted = wanted;
        }
    });

    // the window: the keys get the text of the song that was read, and what was written in it is done
    private void Given(SongDocument song, string parameter, string value, string block = "lead")
    {
        WpfThread.PumpUntil(() => song.IsSettled && CurveTargets.Written(song.Parsed!.Blocks.FirstOrDefault(b => b.Name == block), parameter) == value);
        long mark = CurveTurns.Mark;
        live!.ForSong(LiveTarget.Melody, song.Parsed, Spec, session!.ProjectRoot, "lead", 0, session, song.Path, song.Text);
        CurveTurns.Seen(song.Path, song.Parsed!, mark);
        Settle();
    }

    private static readonly string[] Closing = ["1000 Hz", "300 Hz", "100 Hz"];

    // without a curve: heard while it moves, written once, and the text that comes in is the sound that is there already
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_cutoff_without_a_curve_is_heard_while_the_knob_moves_and_written_once(bool sections)
    {
        string name = sections ? "filter1.cutoff" : "cutoff";
        With(Text(sections ? Sections("3400") : Flat("3400")), (song, keys) =>
        {
            string before = song.Text;
            float open = Press(keys);
            foreach (string step in Closing)
            {
                Move("lead", name, step);
                Settle();
            }

            float moving = Heard("the note stopped at the turn");
            Assert.True(Db(moving, open) < -6, $"the turn is not heard while the knob moves: {Db(moving, open):0.0} dB");
            Assert.Equal(before, song.Text);
            int sounds = 0;
            live!.Changed += _ => sounds++;
            song.SetParameter("lead", name, "100 Hz");
            Settle();
            Assert.InRange(Db(Heard("the note stopped when the knob was let go"), moving), -1, 1);   // the text is still being read
            Given(song, name, "100 Hz");
            Assert.False(CurveTurns.Now.Any);
            Assert.InRange(Db(Heard("the note stopped when the text came"), moving), -1, 1);
            Assert.Equal(0, sounds);
            Up(keys);
            Assert.InRange(Db(Press(keys), moving), -1, 1);
            Up(keys);
            song.Undo();
            Assert.Equal(before, song.Text);   // one step
        });
    }

    // the same for an effect after the instrument: its old value does not come back between the write and the next chain
    [Fact]
    public void A_gain_after_the_instrument_is_heard_while_the_knob_moves() => With(Text("  wave triangle\n", "0"), (song, keys) =>
    {
        float full = Press(keys);
        Move("level", "gain", "-20 dB");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);
        song.SetParameter("level", "gain", "-20 dB");
        Given(song, "gain", "-20 dB", "level");
        for (int i = 0; i < 5; i++)
        {
            Assert.InRange(Db(Heard("the note stopped when the text came"), full), -21, -19);
            Settle();
        }

        Up(keys);
    });

    [Fact]
    public void Esc_and_the_written_value_put_the_old_sound_back() => With(Text("  wave triangle\n  gain 0 dB\n"), (song, keys) =>
    {
        float full = Press(keys);
        Move("lead", "gain", "-20 dB");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);
        KnobTape.Cancel("lead", "gain");
        Settle();
        Assert.InRange(Db(Heard("the note stopped at Esc"), full), -1, 1);
        Move("lead", "gain", "-20 dB");
        Move("lead", "gain", "0 dB");   // turned back by hand
        Assert.False(CurveTurns.Now.Any);
        song.SetParameter("lead", "gain", "0 dB");   // nothing changes: no text comes
        Assert.False(CurveTurns.Now.Any);
        Up(keys);
    });

    // a normalize after the instrument has the gain of the song as it is written: a knob far up is not louder than what it was measured on
    [Theory]
    [InlineData("auto(1:-30, 3:-30)", "lead", "gain")]
    [InlineData("-30 dB", "lead", "gain")]
    [InlineData("auto(1:-30, 3:-30)", "level", "gain")]
    [InlineData("-30 dB", "level", "gain")]
    public void A_knob_far_up_before_a_normalize_is_not_louder_than_the_measured_sound(string written, string block, string name)
    {
        bool own = block == "lead";
        With(Text("  wave triangle\n  gain " + (own ? written : "0 dB") + "\n", own ? "0" : written, Loud("level"), "loud"), (_, keys) =>
        {
            Measured();
            float measured = Press(keys);
            Assert.InRange(measured, Most / 30, Most * 1.02f);   // much below it without its gain: this test proves nothing then
            Move(block, name, "0 dB");
            NeverLouder(200);
            Settle();
            Assert.True(Heard("the note stopped at the turn") <= Most * 1.02f);
            KnobTape.Cancel(block, name);
            CurveTurns.Release();
            Settle();
            NeverLouder(200);   // the gain comes back 20 dB in a second
            Assert.InRange(Db(Heard("the note stopped when the knob was back"), measured), -1, 1);
            Up(keys);
        });
    }

    private const float Most = 0.5012f;   // -6 dBFS: the peak the normalize brings the song to

    private static string Loud(string after) => "normalize loud {\n  peak -6\n  from " + after + ".audio -> audio\n}\n\n";

    // the chain with the normalize is made, and the audio thread of the test took it: it waits for a rest
    private void Measured() => WpfThread.PumpUntil(
        () =>
        {
            for (int i = 0; i < 5; i++) device!.Read(buffer, 0, buffer.Length);
            return live!.Effects.IsCompleted && live.EffectsOf(LiveTarget.Melody).Lines.Count == 0;
        },
        what: "the measured normalize");

    private float NeverLouder(int buffers)
    {
        float most = 0;
        for (int i = 0; i < buffers; i++)
        {
            live!.Follow();
            device!.Read(buffer, 0, buffer.Length);
            most = Math.Max(most, output.Peak);
            Assert.True(output.Peak <= Most * 1.02f, $"{output.Peak} is louder than the measured {Most}, in buffer {i}");
        }

        return most;
    }

    // the text of an undo reaches the effects of the chain that plays at once, and its normalize was measured on the softer song: 20 dB too loud until it is measured again
    [Fact]
    public void An_undo_of_a_gain_before_a_normalize_is_not_louder_than_the_measured_sound() => With(
        Text("  wave triangle\n  gain 0 dB\n", "0", Loud("level"), "loud"),
        (song, keys) =>
        {
            Measured();
            Move("level", "gain", "-20 dB");
            song.SetParameter("level", "gain", "-20 dB");
            Given(song, "gain", "-20 dB", "level");
            Measured();
            Assert.InRange(Press(keys), Most / 4, Most * 1.02f);
            // the chain that is heard takes a text of the volume only when a knob of it was turned there; and a normalize that was let go looks on for some seconds
            Move("level", "gain", "-24 dB");
            NeverLouder(20);
            KnobTape.Cancel("level", "gain");
            Settle();
            NeverLouder(PastTheLook);
            TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            live!.BeforeEffects = () => hold.Task;
            try
            {
                song.Undo();
                WpfThread.PumpUntil(() => song.IsSettled && CurveTargets.Written(song.Parsed!.Blocks.FirstOrDefault(b => b.Name == "level"), "gain") == "0");
                live.ForSong(LiveTarget.Melody, song.Parsed, Spec, session!.ProjectRoot, "lead", 0, session, song.Path, song.Text);
                Assert.True(NeverLouder(200) > Most / 4, "the note stopped");
            }
            finally
            {
                live.BeforeEffects = null;
                hold.TrySetResult();
            }

            Settle();
            Up(keys);
        });

    private const int PastTheLook = 600;   // buffers of 441 frames: longer than a normalize looks on after it was let go

    // the same instrument, other values, and the chain stays: its normalize was measured on the softer one, and no knob tells it
    [Fact]
    public void A_typed_gain_of_the_instrument_before_a_normalize_is_not_louder_than_the_measured_sound() => With(
        Text("  wave triangle\n  gain -20 dB\n", "0", Loud("level"), "loud"),
        (song, keys) =>
        {
            Measured();
            Assert.InRange(Press(keys), Most / 4, Most * 1.02f);
            TaskCompletionSource hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
            live!.BeforeEffects = () => hold.Task;
            try
            {
                song.RestoreText(song.Text.Replace("gain -20 dB", "gain 0 dB", StringComparison.Ordinal), "typed");
                WpfThread.PumpUntil(() => song.IsSettled && CurveTargets.Written(song.Parsed!.Blocks.FirstOrDefault(b => b.Name == "lead"), "gain") == "0 dB");
                live.ForSong(LiveTarget.Melody, song.Parsed, Spec, session!.ProjectRoot, "lead", 0, session, song.Path, song.Text);
                keys.NoteOn(1, 67, 100, Stopwatch.GetTimestamp());   // a new key has the new gain for sure, also where a held one keeps its own
                Assert.True(NeverLouder(200) > Most / 4, "the note stopped");
            }
            finally
            {
                live.BeforeEffects = null;
                hold.TrySetResult();
            }

            Settle();
            keys.NoteOff(1, 67, Stopwatch.GetTimestamp());
            Up(keys);
        });

    // the knob is back, and an echo before the normalize still has the loud sound in it
    [Fact]
    public void An_echo_of_a_knob_that_went_up_is_not_louder_than_the_measured_sound() => With(
        Text("  wave triangle\n  gain 0 dB\n", "-30 dB", "delay echo {\n  time 300 ms\n  feedback 60 %\n  mix 50 %\n  from level.audio -> audio\n}\n\n" + Loud("echo"), "loud"),
        (_, keys) =>
        {
            Measured();
            Press(keys);
            Move("level", "gain", "0 dB");
            NeverLouder(100);
            Settle();
            NeverLouder(100);
            KnobTape.Cancel("level", "gain");
            Settle();   // longer than the 40 ms after which the guard is let go
            keys.NoteOff(1, 60, Stopwatch.GetTimestamp());
            Assert.True(NeverLouder(150) > Most / 10, "no echo: this test proves nothing");
        });

    // let go and undone before the text was read again: there is nothing to check, and the keys play the song
    [Fact]
    public void A_write_that_is_undone_at_once_is_not_heard_on() => With(Text("  wave triangle\n  gain 0 dB\n"), (song, keys) =>
    {
        WpfThread.PumpUntilChecked(song);
        float full = Press(keys);
        string before = song.Text;
        Move("lead", "gain", "-20 dB");
        song.SetParameter("lead", "gain", "-20 dB");
        Settle();
        Assert.True(CurveTurns.Now.Any);
        song.Undo();
        Assert.Equal(before, song.Text);
        WpfThread.PumpUntil(() => !CurveTurns.Now.Any, what: "the end of a value that is not in the song");
        Settle();
        Assert.InRange(Db(Heard("the note stopped"), full), -1, 1);
        Up(keys);
    });

    // the packs can be on a slow disk: a step of a knob does not ask it which samples are missing, a new text does
    [Fact]
    public void The_steps_of_a_knob_do_not_look_for_samples_again() => With(Text("  wave triangle\n  gain 0 dB\n"), (song, keys) =>
    {
        int looks = 0;
        Func<BlockNode?, string, string> look = live!.Lack;
        live.Lack = (block, root) =>
        {
            Interlocked.Increment(ref looks);
            return look(block, root);
        };
        float full = Press(keys);
        for (int db = 2; db <= 20; db += 2)
        {
            Move("lead", "gain", $"-{db} dB");
            Settle();
        }

        Assert.InRange(Db(Heard("the note stopped at the turn"), full), -21, -19);   // the steps came to the keys
        Assert.Equal(0, looks);
        song.SetParameter("lead", "gain", "-20 dB");
        Given(song, "gain", "-20 dB");
        Assert.Equal(1, looks);
        Up(keys);
    });

    [Fact]
    public void A_movement_without_an_end_stops_with_the_song() => With(Text("  wave triangle\n  gain 0 dB\n"), (_, _) =>
    {
        Move("lead", "gain", "-20 dB");   // no write and no Esc
        Assert.True(CurveTurns.Now.Any);
        CurveTurns.Release();
        Assert.False(CurveTurns.Now.Any);
    });

    // a number that is typed while a knob is held: the song has it, and the curve does not come back at Stop
    [Fact]
    public void A_number_that_is_typed_while_a_knob_is_held_stays_after_a_release() => With(Text("  wave triangle\n  gain " + Even + "\n"), (song, keys) =>
    {
        float full = Press(keys);
        Move("lead", "gain", "-20 dB");
        song.SetParameter("lead", "gain", "-20 dB");
        Assert.Equal("-20 dB", CurveTurns.ValueOf("lead", "gain"));
        song.SetParameter("lead", "gain", "-10 dB");   // not heard first: typed
        Assert.Null(CurveTurns.ValueOf("lead", "gain"));
        CurveTurns.Release();
        Given(song, "gain", "-10 dB");
        Assert.InRange(Db(Heard("the note stopped"), full), -11, -9);
        Up(keys);
    });

    [Fact]
    public void A_song_that_is_closed_takes_its_knobs_along() => With(Text(Flat(Bright)), (song, _) =>
    {
        Move("lead", "cutoff", "100 Hz");
        song.SetParameter("lead", "cutoff", "100 Hz");
        CurveTurns.Closed("another song");
        Assert.True(CurveTurns.Now.Any);
        CurveTurns.Closed(song.Path);
        Assert.False(CurveTurns.Now.Any);
        Assert.Null(CurveTurns.ValueOf("lead", "cutoff"));
    });

    [Fact]
    public void Only_the_curve_that_was_turned_is_replaced()
    {
        AmpleDocument doc = session!.Parse(Text(Sections(Bright)));
        BlockNode lead = doc.Blocks.First(b => b.Name == "lead");
        HeardKnobs turned = new([new TurnedKnob("a", "lead", "filter1.cutoff", Bright, "100 Hz")]);
        Assert.Equal("100 Hz", CurveTargets.Written(turned.Over(doc, "a", lead, lead, Spec), "filter1.cutoff"));
        Assert.Equal(Bright, CurveTargets.Written(lead, "filter1.cutoff"));   // the song keeps its curve
        Assert.Same(lead, turned.Over(doc, "another song", lead, lead, Spec));
        BlockNode typed = session.Parse(Text(Sections("900"))).Blocks.First(b => b.Name == "lead");
        Assert.Same(typed, turned.Over(doc, "a", typed, typed, Spec));   // a number somebody typed meanwhile
    }

    [Fact]
    public void A_curve_that_is_written_anew_is_followed_in_the_place_of_the_knob() => With(Text(Flat(Bright)), (song, _) =>
    {
        Move("lead", "cutoff", "100 Hz");
        song.SetParameter("lead", "cutoff", "100 Hz");
        CurveTurns.Seen(song.Path, song.Parsed!, CurveTurns.Mark);   // nothing changed
        Assert.True(CurveTurns.Now.Any);
        song.RestoreText(Text(Flat("auto(1:300, 3:300)")), "an edit");
        WpfThread.PumpUntil(() => song.Parsed is { } now && CurveTargets.Written(now.Blocks.FirstOrDefault(b => b.Name == "lead"), "cutoff") == "auto(1:300, 3:300)");
        CurveTurns.Seen(song.Path, song.Parsed!, CurveTurns.Mark);
        Assert.False(CurveTurns.Now.Any);
        Assert.Null(CurveTurns.ValueOf("lead", "cutoff"));
    });
}
