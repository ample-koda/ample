using Ample.Audio.Engine;
using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>
/// Curves step 9: the time and feedback of the delay and the size and decay of the reverb follow curves. Their state cannot jump: the delay and the combs of the room
/// read their past through a moving pointer between two samples, so a moving time bends the pitch a little (as a tape echo does) and never clicks.
/// </summary>
public sealed class RoomCurveTests
{
    private const int Rate = 16000;

    // a tone of 440 Hz that stops after half a bar, then silence: two bars of a second each
    private static short[] Burst(int frequency = 440, int length = Rate / 2) =>
        [.. Enumerable.Range(0, 2 * Rate).Select(i => i < length ? (short)Math.Round(8000 * Math.Sin(2 * Math.PI * frequency * i / Rate)) : (short)0)];

    // a long steady tone: the echoes overlap it, so a moving time is heard as a pitch
    private static short[] Steady(int frequency = 440) => [.. Enumerable.Range(0, 2 * Rate).Select(i => (short)Math.Round(8000 * Math.Sin(2 * Math.PI * frequency * i / Rate)))];

    internal static async Task<short[]> Render(string type, string settings, short[]? input = null)
    {
        BlockNode block = new() { Type = type, Name = "e" };
        foreach (string[] pair in settings.Split(';', StringSplitOptions.RemoveEmptyEntries).Select(s => s.Split('='))) block.Parameters.Add(new Parameter(pair[0], pair[1], 0));
        RenderRequest request = new(block, EngineRig.Spec.Templates[type], Rate, Rate, 1, 2, new HashSet<int> { 1, 2 },
            new Dictionary<string, byte[]> { ["in"] = Wav.Encode(input ?? Burst(), Rate) }, 7, Path.GetTempPath());
        IReadOnlyList<RenderOutput> outputs = await AudioEffects.All.Single(r => r.BlockType == type).RenderAsync(request, CancellationToken.None);
        byte[] data = outputs.Single(o => o.Role == "out").Data;
        return type == "reverb" ? StereoWav.Decode(data).Buffer.Left : Wav.Decode(data).Samples;
    }

    private static int LargestStep(short[] y) => Enumerable.Range(1, y.Length - 1).Max(i => Math.Abs(y[i] - y[i - 1]));

    [Theory]
    [InlineData("delay", "time", "250 ms", "250")]
    [InlineData("delay", "feedback", "60%", "60")]
    [InlineData("reverb", "size", "70", "70")]
    [InlineData("reverb", "decay", "80", "80")]
    public async Task A_constant_curve_is_the_fixed_value_sample_for_sample(string type, string name, string value, string number) =>
        Assert.Equal(await Render(type, $"{name}={value};mix=50"), await Render(type, $"{name}=auto(1:{number}, 3:{number});mix=50"));

    [Theory]
    [InlineData("delay", "time=auto(1:150, 3:450);feedback=50", "time=150 ms;feedback=50")]
    [InlineData("delay", "feedback=auto(1:0, 3:90);time=100 ms", "feedback=0;time=100 ms")]
    [InlineData("reverb", "size=auto(1:10, 3:100);decay=80", "size=10;decay=80")]
    [InlineData("reverb", "decay=auto(1:0, 3:95)", "decay=0")]
    public async Task A_moving_value_follows_its_curve_without_a_click(string type, string moving, string start)
    {
        short[] y = await Render(type, moving + ";mix=60"), still = await Render(type, start + ";mix=60");
        Assert.NotEqual(still.Skip(Rate).ToArray(), y.Skip(Rate).ToArray());
        // the tone of 8000 at 440 Hz moves at most about 1400 between two samples; the echoes and the room add their own, and a jump of the state would add far more
        int step = LargestStep(y), stillStep = LargestStep(still);
        Assert.True(step < Math.Max(stillStep, 2000) * 1.5, $"a step of {step} against {stillStep} without the curve");
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_delay_time_that_moves_bends_the_pitch_of_the_echo_as_a_tape_does()
    {
        // the time grows by 100 ms in a bar (16000 samples): the read pointer moves 1600 samples slower, so the echo sounds 10 % lower (440 -> 396 Hz)
        short[] wet = await Render("delay", "time=auto(1:200, 2:300, 3:300);feedback=0;mix=100", Steady());
        short[] dry = await Render("delay", "time=200 ms;feedback=0;mix=100", Steady());
        double[] echo = [.. Enumerable.Range(0, Rate / 2).Select(i => (double)(wet[(Rate / 4) + i] - Steady()[(Rate / 4) + i]))];
        double Pitch(double[] s)
        {
            // zero crossings over half a second
            int crossings = Enumerable.Range(1, s.Length - 1).Count(i => (s[i - 1] < 0) != (s[i] < 0));
            return crossings / 2.0 / (s.Length / (double)Rate);
        }

        Assert.InRange(Pitch(echo), 390, 402);
        double[] fixedEcho = [.. Enumerable.Range(0, Rate / 2).Select(i => (double)(dry[(Rate / 4) + i] - Steady()[(Rate / 4) + i]))];
        Assert.InRange(Pitch(fixedEcho), 436, 444);
        // once the time stops moving (bar 2), the echo is back at the pitch of the tone
        double[] after = [.. Enumerable.Range(0, Rate / 2).Select(i => (double)(wet[Rate + (Rate / 4) + i] - Steady()[Rate + (Rate / 4) + i]))];
        Assert.InRange(Pitch(after), 436, 444);
    }
}
