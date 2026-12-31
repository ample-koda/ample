using System.Diagnostics;
using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>
/// A key that is down while a value of its block changes: the note goes on, and it ends when the key is up. A synth without sections takes the value in the note that
/// sounds, and so does one with sections for its levels, its filters and its pan. A change its notes
/// cannot go on in (here: from without sections to with) leaves the note on the sound it began on. The output has no device.
/// </summary>
public sealed class HeldKeyTests : IAsyncLifetime
{
    private const int Rate = 44100;
    private const float Nothing = 1e-4f;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-held-key-" + Guid.NewGuid().ToString("N"));
    private readonly byte[] buffer = new byte[441 * 8];
    private readonly StudioAudioOutput output = StudioAudioOutput.ForTests();
    private StudioSession? session;
    private LiveInstruments? live;
    private IWaveProvider? device;

    private string Root => Path.Combine(folder, "project");

    public async Task InitializeAsync()
    {
        session = await StudioSession.OpenAsync(Root, global::Ample.Testing.RepoRoot.Folder);
        output.LiveLatency = LiveLatencyChoices.Safe;
        device = output.AttachForTests(new AudioMix(Rate, 2));
        live = Keys(output);
        live.UseSettings(new PlaybackSettings { LiveLatency = LiveLatencyChoices.Safe, LiveEffects = LiveEffectChoices.All });
    }

    // DisposeAsync lets go of it: made here, because the analyzer knows no IAsyncLifetime (CA1001)
    private static LiveInstruments Keys(StudioAudioOutput output) => new(output, Spec) { Playhead = () => 0 };

    public async Task DisposeAsync()
    {
        await MadeAsync();
        live!.Dispose();
        output.Dispose();
        session!.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private static string Text(string synth, string volume = "0") =>
        "composition \"held\" { ample 4  tempo 120  master-seed 7 }\n\nmidi-clip tune at 1 for 1 {\n  notes 1:0:1:60:100\n}\n\n"
        + "synth lead at 1 for 1 {\n" + synth + "  from tune.notes -> notes\n}\n\nsynth other at 1 for 1 {\n  gain -9\n  from tune.notes -> notes\n}\n\n"
        + "volume level {\n  gain " + volume + "\n  from lead.audio -> audio\n}\n\nmixer mix {\n  from level.audio -> audio1\n  from other.audio -> audio2\n}\n\n"
        + "master out {\n  tail off\n  from mix.audio -> audio\n}\n";

    private static string Plain(int gain) => "  gain " + gain + "\n";

    // each odd step has sections: no voice of one kind goes on in the other
    private static string Kind(int step) => step % 2 == 0 ? Plain(-6) : "  osc 1 {\n    wave triangle\n  }\n";

    private async Task<ILiveInstrument> Choose(string text, string block = "lead")
    {
        string path = Path.Combine(Root, "held.amplet");
        ILiveInstrument keys = live!.ForSong(LiveTarget.Melody, session!.Parse(text), Spec, Root, block, 0, session, path, text)!;
        Assert.Equal(block, live.SoundOf(LiveTarget.Melody));
        await MadeAsync();
        return keys;
    }

    private async Task MadeAsync()
    {
        Task seen;
        do
        {
            seen = live!.Effects;
            await seen.WaitAsync(TimeSpan.FromSeconds(30));
        }
        while (!ReferenceEquals(seen, live.Effects));
    }

    // a sine of 20 seconds, for a sampler
    private Task Tone()
    {
        short[] tone = [.. Enumerable.Range(0, Rate * 20).Select(i => (short)Math.Round(12000 * Math.Sin(2 * Math.PI * 262 * i / Rate)))];
        return File.WriteAllBytesAsync(Path.Combine(Root, "tone.wav"), global::Ample.Audio.Engine.Wav.Encode(tone, Rate));
    }

    private static long Now => Stopwatch.GetTimestamp();

    private float Pull()
    {
        device!.Read(buffer, 0, buffer.Length);
        return output.Peak;
    }

    // a wave of a middle C fits in a buffer, so a note that sounds has a peak in every one
    private (float Least, float Last) For(int buffers)
    {
        (float least, float last) = (float.MaxValue, 0);
        for (int i = 0; i < buffers; i++) least = Math.Min(least, last = Pull());
        return (least, last);
    }

    private void Until(Func<float, bool> heard, string otherwise)
    {
        Stopwatch limit = Stopwatch.StartNew();
        while (!heard(Pull())) Assert.True(limit.Elapsed < TimeSpan.FromSeconds(30), otherwise);   // test-pattern-ok: a limit for a note that never comes or never ends, no budget
    }

    private float Press(ILiveInstrument keys, int pitch = 60)
    {
        keys.NoteOn(1, pitch, 100, Now);
        Until(p => p > 0.01f, "the key is not heard");   // the thread of the synth makes the note
        return For(60).Last;   // past its attack and its decay
    }

    private void Ends(string otherwise) => Until(p => p < Nothing, otherwise);

    [Fact]
    public async Task A_note_that_sounds_goes_on_and_takes_the_gain_of_a_synth_without_sections()
    {
        ILiveInstrument keys = await Choose(Text(Plain(0)));
        float first = Press(keys), last = first;
        foreach (int gain in new[] { -6, -12, -20 })
        {
            Assert.Same(keys, await Choose(Text(Plain(gain))));
            (float least, last) = For(40);
            Assert.True(least > first / 20, $"the note stopped at gain {gain}: {least} after {first}");
        }

        Assert.InRange(20 * Math.Log10(last / first), -21, -19);
        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");
        Assert.InRange(20 * Math.Log10(Press(keys) / first), -21, -19);   // and so has the next key
        keys.NoteOff(1, 60, Now);
        Ends("the second note hangs");
    }

    [Theory]
    [InlineData("  gain -6\n", "  gain -26\n", "")]
    [InlineData("", "", "  amp {\n    volume 10\n  }\n")]
    public async Task A_note_that_sounds_takes_the_level_of_a_synth_with_sections(string gain, string turned, string amp)
    {
        const string Wave = "  osc 1 {\n    wave triangle\n  }\n";
        ILiveInstrument keys = await Choose(Text(gain + Wave));
        float first = Press(keys);
        await Choose(Text(turned + Wave + amp));
        (float least, float last) = For(40);
        Assert.True(least > first / 20, $"the note stopped: {least} after {first}");
        Assert.InRange(20 * Math.Log10(last / first), -20.5, -19.5);
        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");
    }

    // the second one has sections, so each key plays a take of its own
    [Theory]
    [InlineData("")]
    [InlineData("  amp {\n    attack 5 ms\n  }\n")]
    public async Task A_note_that_sounds_takes_the_gain_of_a_sampler(string sections)
    {
        await Tone();
        string Of(int gain) => Text(Plain(-6)).Replace(
            "synth lead at 1 for 1 {\n  gain -6\n", $"sampler lead at 1 for 1 {{\n  file tone.wav\n  mode hold\n  gain {gain} dB\n{sections}", StringComparison.Ordinal);
        ILiveInstrument keys = await Choose(Of(0));
        float first = Press(keys), last = first;
        foreach (int gain in new[] { -6, -12, -20 })
        {
            Assert.Same(keys, await Choose(Of(gain)));
            (float least, last) = For(40);
            Assert.True(least > first / 20, $"the note stopped at gain {gain}: {least} after {first}");
        }

        Assert.InRange(20 * Math.Log10(last / first), -20.5, -19.5);
        Assert.InRange(20 * Math.Log10(Press(keys, 64) / first), -20, -12);   // the next key has it too: with the one that is held, 6 dB more at most
        keys.NoteOff(1, 60, Now);
        keys.NoteOff(1, 64, Now);
        Ends("a note hangs");
    }

    [Theory]
    [InlineData("sampler", "file tone.wav\n  gain")]
    [InlineData("bass", "gain")]
    [InlineData("piano", "gain")]
    [InlineData("mda-epiano", "gain")]
    [InlineData("modal", "gain")]
    [InlineData("opl", "gain")]
    [InlineData("macro", "gain")]
    public async Task A_note_of_every_kind_of_instrument_goes_on_and_ends_with_its_key(string type, string parameter)
    {
        string Of(int value) => Text(Plain(-6)).Replace(
            "synth lead at 1 for 1 {\n  gain -6\n", type + " lead at 1 for 1 {\n  " + parameter + " " + value + "\n", StringComparison.Ordinal);
        await Tone();
        ILiveInstrument keys = await Choose(Of(-3));
        keys.NoteOn(1, 60, 100, Now);
        Until(p => p > 0.01f, "the key is not heard");
        foreach (int value in new[] { -4, -5, -6 })
        {
            await Choose(Of(value));
            Assert.True(For(4).Least > 0.0005f, $"the note stopped at {value}");
        }

        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");
    }

    [Fact]
    public async Task A_note_that_cannot_go_on_in_the_new_sound_stays_on_the_old_one_until_its_key_is_up()
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        float first = Press(keys);
        for (int step = 1; step <= 3; step++)
        {
            await Choose(Text(Kind(step)));
            Assert.True(For(40).Least > first / 2, $"the note stopped at change {step}");
        }

        keys.NoteOff(1, 60, Now);
        Ends("the note hangs after three changes");
        Press(keys);
        keys.NoteOff(1, 60, Now);
        Ends("the note of the new sound hangs");
    }

    [Fact]
    public async Task The_same_key_again_ends_the_note_of_before_and_All_notes_off_ends_both_sounds()
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        Press(keys);
        await Choose(Text(Kind(1)));
        Press(keys);   // without a key up: the one of the old sound ends
        keys.NoteOff(1, 60, Now);
        Ends("the note of the old sound hangs");

        Press(keys);
        await Choose(Text(Kind(2)));
        Press(keys, 64);
        live!.AllNotesOff();
        Ends("a note hangs after All notes off");
        keys.NoteOff(1, 60, Now);
        keys.NoteOff(1, 64, Now);
        Assert.True(For(20).Last < Nothing);

        Press(keys);
        await Choose(Text(Kind(3)));
        keys.AllSoundOff();
        Assert.True(For(4).Last < Nothing, "it still rings after silence at once");
    }

    [Fact]
    public async Task Of_many_changes_under_held_keys_only_the_last_sounds_keep_theirs()
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        for (int step = 0; step < 6; step++)
        {
            Press(keys, 50 + step);
            await Choose(Text(Kind(step + 1)));
        }

        Assert.True(For(100).Last > 0.01f, "the last two sounds have no notes: this test proves nothing");   // the release of a synth is 250 ms
        keys.NoteOff(1, 54, Now);
        keys.NoteOff(1, 55, Now);
        Ends("a sound older than the last two still has its note");
        for (int step = 0; step < 4; step++) keys.NoteOff(1, 50 + step, Now);
        Assert.True(For(20).Last < Nothing);
    }

    // Another block (true) guards the line of Leave that ends every older sound: without it the note hangs. Another device (false) does not: the older sounds are in the
    // output of the device that went away, which nobody reads any more. Those rows say that the new device has no note of before, and that its keys play and end
    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    [InlineData(true, 1)]   // the note is on a sound that was replaced already
    public async Task Another_block_or_another_device_ends_the_note(bool other, int changes)
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        Press(keys);
        for (int step = 1; step <= changes; step++) await Choose(Text(Kind(step)));
        Assert.True(For(4).Last > 0.01f, "the note does not sound: this test proves nothing");
        if (other)
        {
            await Choose(Text(Kind(changes)), "other");
        }
        else
        {
            device = output.AttachForTests(new AudioMix(48000, 2));   // the device went away and another one came
            await Choose(Text(Kind(changes)));
        }

        Ends("the note hangs");
        keys.NoteOff(1, 60, Now);   // its key comes up later
        Press(keys);
        keys.NoteOff(1, 60, Now);
        Ends("the note of the new sound hangs");
    }

    // each device that went away took a sound with a key on it: none of them is kept, and their keys come up later without harm
    [Fact]
    public async Task Changes_of_device_with_a_key_held_leave_no_sounds_behind()
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        for (int change = 0; change < 3; change++)
        {
            Press(keys, 60 + change);
            device = output.AttachForTests(new AudioMix(change % 2 == 0 ? 48000 : Rate, 2));
            await Choose(Text(Kind(0)));
            Assert.Equal(0, live!.LeavingCount);
        }

        keys.Bend(1, 1);
        keys.Control(1, 1, 64);
        for (int change = 0; change < 3; change++) keys.NoteOff(1, 60 + change, Now);
        Assert.True(For(20).Last < Nothing, "a key of a device that went away sounds");

        // on the device of now a sound with a key on it stays until the key is up, and is let go after it
        Press(keys);
        await Choose(Text(Kind(1)));
        live!.Sweep();
        Assert.Equal(1, live.LeavingCount);
        Assert.True(For(20).Last > 0.01f, "the note of the sound before stopped");
        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");
        Until(_ =>
        {
            live.Sweep();
            return live.LeavingCount == 0;
        }, "the sound that rang out is not let go");
    }

    // a sound that rang out on a device that went away is let go without closing the new device, on which nothing plays yet
    [Fact]
    public async Task A_sound_that_ended_on_a_device_that_went_away_does_not_close_the_new_one()
    {
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        Press(keys);
        await Choose(Text(Kind(1)));
        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");   // the timer of a second can let it go here: then this says nothing
        device = output.AttachForTests(new AudioMix(48000, 2));
        live!.Sweep();
        Assert.NotNull(output.Current);
        await Choose(Text(Kind(1)));
        Press(keys);
        keys.NoteOff(1, 60, Now);
        Ends("the note of the new sound hangs");
    }

    [Fact]
    public async Task The_pedal_holds_a_note_over_a_change_and_ends_it_when_it_is_up()
    {
        InputRouter router = new();
        ILiveInstrument keys = await Choose(Text(Kind(0)));
        router.SetSounds(keys, "lead", null, null);
        router.Hear(PortsFakes.Of("Keys", 0xB0, 64, 127, Now));
        router.Hear(PortsFakes.Of("Keys", 0x90, 60, 100, Now));
        Until(p => p > 0.01f, "the key is not heard");
        float first = For(60).Last;
        router.Hear(PortsFakes.Of("Keys", 0x80, 60, 0, Now));
        await Choose(Text(Kind(1)));
        router.SetSounds(keys, "lead", null, null);
        Assert.True(For(60).Least > first / 2, "the pedal does not hold the note over the change");
        router.Hear(PortsFakes.Of("Keys", 0xB0, 64, 0, Now));
        Ends("the note hangs after the pedal");
    }

    // the other way to a gain: a block after the instrument. The instrument stays, another chain comes after it
    [Fact]
    public async Task A_note_goes_on_while_the_gain_of_a_volume_block_after_it_changes()
    {
        ILiveInstrument keys = await Choose(Text(Plain(-6), "0"));
        float first = Press(keys), last = first;
        foreach (string gain in new[] { "-6", "-12", "-20" })
        {
            await Choose(Text(Plain(-6), gain));
            (float least, last) = For(60);
            Assert.True(least > first / 20, $"the note stopped at gain {gain}: {least} after {first}");
        }

        Assert.InRange(20 * Math.Log10(last / first), -21, -19);
        keys.NoteOff(1, 60, Now);
        Ends("the note hangs");
    }
}
