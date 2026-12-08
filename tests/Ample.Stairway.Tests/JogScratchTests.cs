using Ample.Stairway.Performance;

namespace Ample.Stairway.Tests;

/// <summary>PF12: the scratch is a platter that follows the wheel: continuous, backward when the wheel goes back, still when it is held, smooth back to speed when it is let go.</summary>
public sealed class JogScratchTests
{
    private const int Rate = 8000;      // a small rate keeps the tests quick; the follower and the motor scale with it
    private const int Block = 64;       // the audio buffers
    private const int UiEvery = 133;    // the wheel arrives about 60 times a second (8000 / 60)

    // the deck plays a ramp: the value of a frame is its number, so what the scratch reads says where in the sound it is, and a jump shows as a jump
    private sealed class Rig
    {
        public readonly JogScratch Jog = new(Rate, 1);
        public long Frame;
        public readonly List<int> Out = [];

        public void Play(int frames, Func<long, double?>? platterAt = null)
        {
            int[] buffer = new int[Block];
            for (int done = 0; done < frames; done += Block)
            {
                for (int i = 0; i < Block; i++) buffer[i] = (int)(Frame + i);
                if (platterAt is not null && platterAt(Frame) is { } turns) Jog.Platter(turns);
                Jog.Process(buffer, Block);
                Out.AddRange(buffer);
                Frame += Block;
            }
        }
    }

    [Fact]
    public void An_untouched_wheel_passes_the_sound_through_unchanged()
    {
        Rig rig = new();
        rig.Play(Block * 10);
        Assert.Equal(Enumerable.Range(0, Block * 10), rig.Out);
        Assert.False(rig.Jog.Touching);
        Assert.False(rig.Jog.Scratching);
    }

    [Fact]
    public void The_position_follows_the_wheel_without_jumps_when_the_wheel_arrives_in_steps()
    {
        Rig rig = new();
        rig.Play(Rate);   // a second of sound in the memory
        rig.Jog.Touch(true);
        // a hand: back and forth, a tenth of a turn each way, twice a second, delivered in steps of about 1/60 second as a screen does (each step is about a thousand frames of sound)
        List<double> places = [];
        int[] buffer = new int[Block];
        double turns = 0;
        for (long frame = Rate; frame < Rate * 3; frame += Block)
        {
            if (frame / UiEvery != (frame - Block) / UiEvery)
            {
                turns = 0.1 * Math.Sin(2 * Math.PI * 2 * (frame - Rate) / Rate);
                rig.Jog.Platter(turns);
            }

            for (int i = 0; i < Block; i++) buffer[i] = (int)(frame + i);
            rig.Jog.Process(buffer, Block);
            places.Add(rig.Jog.Position);
        }

        double biggest = 0, shift = 0;
        for (int n = 40; n < places.Count; n++)
        {
            biggest = Math.Max(biggest, Math.Abs(places[n] - places[n - 1]) / Block);   // frames of sound a sample: the speed of the platter
            shift = Math.Max(shift, Math.Abs(places[n] - (2 * places[n - 1]) + places[n - 2]) / Block);   // how fast the speed changes
        }

        // a hand turning a tenth of a turn twice a second goes at most 2.3 times normal speed; a step of the wheel without the follower would move the sound by a thousand frames in one buffer
        Assert.True(biggest < 3.2, $"the platter went {biggest} frames a sample");
        Assert.True(shift < 2.5, $"the speed of the platter changed by {shift} frames a sample in one buffer");
        Assert.True(places.Max() - places.Min() > 900, "the platter moved a good way");   // a tenth of a turn is 0.08 s of sound each way at the default sensitivity
    }

    [Fact]
    public void A_quarter_turn_of_the_wheel_moves_the_sound_a_fifth_of_a_second_the_size_of_a_baby_scratch()
    {
        Rig rig = new();
        rig.Play(Rate * 2);
        rig.Jog.Touch(true);
        rig.Play(Block);   // the platter takes the place of the sound that plays now
        double start = rig.Jog.Position;
        rig.Play(Rate * 2, _ => -0.25);   // a quarter turn back, held
        double moved = (start - rig.Jog.Position) / Rate;   // seconds of sound
        Assert.InRange(moved, 0.17, 0.23);
        rig.Jog.SecondsPerTurn = 0.4;   // the setting: a more gentle wheel
        Assert.Equal(0.4, rig.Jog.SecondsPerTurn);
        rig.Jog.SecondsPerTurn = double.NaN;
        Assert.Equal(0.4, rig.Jog.SecondsPerTurn);
    }

    [Fact]
    public void The_platter_never_goes_faster_than_three_times_normal_speed_and_never_changes_speed_in_a_jerk()
    {
        Rig rig = new();
        rig.Play(Rate * 3);
        rig.Jog.Touch(true);
        double fastest = 0, jerk = 0, before = 0;
        for (int n = 0; n < 200; n++)
        {
            // a hand that throws the wheel two turns back and forth every 40 ms: far more than a platter can follow
            double turns = (n / 5) % 2 == 0 ? -2 : 2;
            rig.Play(Block, _ => turns);
            double speed = rig.Jog.Rate;
            fastest = Math.Max(fastest, Math.Abs(speed));
            jerk = Math.Max(jerk, Math.Abs(speed - before));
            before = speed;
        }

        Assert.True(fastest <= JogScratch.MaxSpeed + 1e-6, $"the platter went {fastest} times normal speed");
        double most = JogScratch.MaxSpeed / (JogScratch.SpeedUpSeconds * Rate) * Block;   // the most the speed may change in one buffer
        Assert.True(jerk <= most + 1e-6, $"the speed changed by {jerk} in one buffer (most {most})");
        Assert.True(fastest > 2, "it did go fast: the cap is what holds it");
    }

    [Fact]
    public void A_wheel_that_goes_back_plays_the_sound_backwards_and_a_wheel_that_is_held_stops_it()
    {
        Rig rig = new();
        rig.Play(Rate * 2);
        rig.Jog.Touch(true);
        // the wheel goes back at the speed of normal playing (one turn is 1.8 s of sound) for half a second
        rig.Play(Rate / 2, frame => -(frame - Rate * 2) / (double)Rate / JogScratch.TurnSeconds);
        List<int> back = rig.Out.Skip(Rate * 2 + 1500).Take(1500).ToList();
        Assert.True(back[0] > back[^1], "it reads backward: the ramp falls");
        Assert.True(rig.Jog.Rate < -0.5, $"the platter turns backward ({rig.Jog.Rate})");

        double held = rig.Jog.Turns;
        rig.Play(Rate, _ => held);   // the hand stops
        Assert.InRange(rig.Jog.Rate, -0.02, 0.02);
        List<int> still = rig.Out.TakeLast(Rate / 10).ToList();
        Assert.True(still.All(v => Math.Abs(v) < 300), "a record that stands still makes no sound (and no long hold of a value)");
    }

    [Fact]
    public void A_wheel_pushed_past_the_live_sound_and_then_held_still_stops_the_sound()
    {
        // the demo found it: turning the wheel forward for a while put the platter at the live sound, and held still it kept playing at normal speed
        Rig rig = new();
        rig.Play(Rate);
        rig.Jog.Touch(true);
        rig.Play(Rate / 2, frame => (frame - Rate) / (double)Rate * 1.5);   // forward, faster than the sound plays
        double held = rig.Jog.Turns;
        rig.Play(Rate, _ => held);   // the hand stops
        Assert.InRange(rig.Jog.Rate, -0.05, 0.05);
        Assert.True(rig.Out.TakeLast(Rate / 10).All(v => Math.Abs(v) < 300), "held still it makes no sound");
    }

    [Fact]
    public void Letting_go_takes_the_platter_back_to_normal_speed_within_the_motor_time_and_then_passes_the_sound_through()
    {
        Rig rig = new();
        rig.Play(Rate * 2);
        rig.Jog.Touch(true);
        rig.Play(Rate / 2, frame => -(frame - Rate * 2) / (double)Rate / JogScratch.TurnSeconds);   // backward
        Assert.True(rig.Jog.Rate < 0);
        rig.Jog.Touch(false);
        int[] buffer = new int[Block];
        double at20 = double.NaN;
        long start = rig.Frame;
        while (rig.Frame - start < Rate * 2)
        {
            for (int i = 0; i < Block; i++) buffer[i] = (int)(rig.Frame + i);
            rig.Jog.Process(buffer, Block);
            rig.Frame += Block;
            if (double.IsNaN(at20) && rig.Frame - start >= Rate * 0.02) at20 = rig.Jog.Rate;
            if (rig.Frame - start >= Rate * 0.4 && rig.Jog.Scratching) Assert.InRange(rig.Jog.Rate, 0.9, 2.1);   // about 150 ms to speed, a little faster to catch up
        }

        Assert.True(at20 < 0.5, "the motor takes some time: at 20 ms it is still slow");
        Assert.False(rig.Jog.Scratching, "it has caught up with the live sound and passes it through");
        for (int i = 0; i < Block; i++) buffer[i] = (int)(rig.Frame + i);
        int[] copy = [.. buffer];
        rig.Jog.Process(buffer, Block);
        Assert.Equal(copy, buffer);
    }

    [Fact]
    public void The_cut_closes_and_opens_the_sound_in_a_moment()
    {
        Rig rig = new();
        rig.Play(Rate);
        rig.Jog.Cut(true);
        rig.Play(Block * 8);
        Assert.True(rig.Out.TakeLast(Block).All(v => Math.Abs(v) < 5), "closed");
        int closedValue = Math.Abs(rig.Out[^1]);
        rig.Jog.Cut(false);
        rig.Play(Block * 8);
        Assert.True(Math.Abs(rig.Out[^1]) > closedValue + 1000, "open again");
    }

    [Theory]
    [InlineData(0, -10, 0)]
    [InlineData(10, 0, 0.25)]
    [InlineData(0, 10, 0.5)]
    [InlineData(-10, 0, 0.75)]
    public void The_angle_of_a_point_around_the_wheel_is_in_turns_from_the_top(double x, double y, double expected) => Assert.Equal(expected, JogController.TurnsOf(x, y), 6);

    [Fact]
    public void A_step_over_the_top_is_a_small_one_and_a_relative_wheel_has_ticks()
    {
        Assert.Equal(0.1, JogController.Between(0.95, 0.05), 6);
        Assert.Equal(-0.1, JogController.Between(0.05, 0.95), 6);
        Assert.Equal(3, JogController.TicksOf(3));
        Assert.Equal(-2, JogController.TicksOf(126));
        Assert.Equal(0, JogController.TicksOf(64));
    }
}
