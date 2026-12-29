using Ample.Audio.Streaming;

namespace Ample.Core.Tests;

/// <summary>
/// After sound and then silence the memories of a peq and a resonant filter ring down into subnormal numbers and stay there, and every step on one is many times
/// slower (the peq of Transcendence's sun_presence chain: 4.3 s, 1.1 s without them). In the 16-bit path such a memory is set to 0: after enough silence the twin
/// holds the state of a twin that heard only silence. That its samples stay the build's is <c>PeqTwinTests</c>.
/// </summary>
public sealed class SettledStateTests
{
    private const int Rate = 44100;
    private const int Channels = 2;

    [Theory]
    [InlineData("peq", "band1_type=lowcut;band1_hz=220;band2_hz=520;band2_gain=-2;band3_hz=3200;band3_gain=1")]
    [InlineData("filter", "type=lowpass;slope=24;resonance=16;cutoff=5200")]
    [InlineData("filter", "model=clean;type=lowpass;slope=24;resonance=16;cutoff=5200")]
    [InlineData("filter", "model=clean;type=comb+;resonance=50;cutoff=5200")]
    public void After_sound_and_silence_the_memory_is_the_one_of_silence(string type, string values)
    {
        IStatefulEffect heard = Twin(type, values), quiet = Twin(type, values);
        Random noise = new(5);
        int[] chunk = new int[512 * Channels];
        for (int at = 0; at < Rate * 5; at += 512)
        {
            bool sound = at < Rate;   // one second of noise, then four of silence
            for (int i = 0; i < chunk.Length; i++) chunk[i] = sound ? noise.Next(-12000, 12000) : 0;
            heard.Process(chunk, 512);
            Array.Clear(chunk);
            quiet.Process(chunk, 512);
        }

        Assert.Equal(quiet.SaveState(), heard.SaveState());
    }

    private static IStatefulEffect Twin(string type, string values) =>
        Assert.IsAssignableFrom<IStatefulEffect>(StreamingEffects.Create(type, RetuneTests.Text(values), Rate, Channels));
}
