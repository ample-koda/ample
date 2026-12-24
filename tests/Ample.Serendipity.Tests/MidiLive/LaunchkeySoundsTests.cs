using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Screens;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>The encoders that choose the own sound of the keys, on a device that is not there; what they show and write is in spec-tests/twins/launchkey-pages.json.</summary>
public sealed class LaunchkeySoundsTests
{
    private int program = 2;   // Electric Grand Piano
    private string? own = "Electric Grand Piano";

    private (LaunchkeySurface Surface, List<string> Sent) Desk(Func<long> now)
    {
        LaunchkeyStudio studio = new(() => null, () => null, _ => { }, () => 0) { OwnSound = () => own, OwnProgram = () => program, UseOwnProgram = p => program = p };
        List<string> sent = [];
        LaunchkeySurface surface = new(bytes => sent.Add(System.Text.Encoding.ASCII.GetString(bytes)), now, true, studio, new FakeLaunchkeyStudio()) { Display = DisplayMode.Text };
        surface.Connect();
        return (surface, sent);
    }

    [Fact]
    public void The_first_encoder_goes_through_the_families_and_the_second_through_the_sounds()
    {
        long clock = 0;
        (LaunchkeySurface surface, List<string> sent) = Desk(() => clock);
        sent.Clear();
        surface.Handle(new(LaunchkeyEventKind.Knob, 0, 65));
        Assert.Equal(10, program);   // the third of the next family, before the encoder rests
        Assert.Contains(sent, m => m.Contains("Music Box", StringComparison.Ordinal));
        Assert.Contains(sent, m => m.Contains("Chromatic", StringComparison.Ordinal));
        surface.Handle(new(LaunchkeyEventKind.Knob, 1, 100));   // as far as it goes at once: one step
        Assert.Equal(11, program);
        clock = 5000;
        surface.Poll();   // after a pause the encoder stands in the middle again
        surface.Handle(new(LaunchkeyEventKind.Knob, 1, 63));
        Assert.Equal(10, program);
        for (int i = 0; i < 9; i++) surface.Handle(new(LaunchkeyEventKind.Knob, 1, 62 - i));
        Assert.Equal(8, program);   // the first of the family is the end
    }

    [Fact]
    public void While_the_keys_do_not_play_the_own_sound_the_encoders_choose_none()
    {
        own = null;
        (LaunchkeySurface surface, _) = Desk(() => 0);
        surface.Handle(new(LaunchkeyEventKind.Knob, 0, 65));
        Assert.Equal(2, program);
    }
}
