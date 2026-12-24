using Ample.Audio.Live;
using Ample.Plugins.Standard;

namespace Ample.Plugins.Tests;

/// <summary>M25: the keys on a plugin instrument, through the same live twin as every block.</summary>
public sealed class PluginLiveKeysTests
{
    private const int Rate = 44100;

    [Fact]
    public void A_key_reaches_the_plugin_once_sounds_and_its_delay_is_told()
    {
        FakePluginInstrumentBlocks fake = new(auxCount: 0);
        PluginLiveInstrument? made = null;
        using LiveTwin keys = new(() => made = PluginLiveInstrument.Over("fake", _ => fake, [], 1 << 22, deviceBufferFrames: 256), Rate, ownThread: false, ticksPerSecond: Rate);
        Assert.Equal(0, keys.DelayFrames);
        float[] sound = new float[960];
        long time = 0;
        bool heard = false;
        void Buffer()
        {
            keys.MakeNotes(time);
            time += 480;
            keys.Render(sound, 480, 2, time);
            heard |= sound.Any(s => s != 0);
        }

        keys.NoteOn(1, 60, 100, 0);
        Assert.True(
            SpinWait.SpinUntil(
                () =>
                {
                    Buffer();
                    return fake.NoteOns > 0 && heard;
                },
                TimeSpan.FromSeconds(20)),
            "the plugin did not get the note");
        Assert.Equal((1, 1), (fake.NoteOns, keys.Held));
        Assert.Equal(made!.NoteLatencyFrames, keys.DelayFrames);
        keys.NoteOff(1, 60, time);
        Buffer();
        Buffer();
        Assert.Equal(0, keys.Held);
    }

    [Fact]
    public void The_copy_of_the_keys_does_not_take_the_running_plugin_of_the_song()
    {
        string project = Path.Combine(Path.GetTempPath(), "ample-keys-" + Guid.NewGuid().ToString("N"));
        Assert.NotNull(PluginLiveInstrument.SessionsFor("lead", project));
        Assert.Null(PluginLiveInstrument.SessionsFor(PluginLiveInstrument.OwnCopy + "keys-1-lead", project));
    }
}
