
namespace Ample.Serendipity.Tests;

/// <summary>The write a knob owes when a take ends while it moves (issue 68).</summary>
public sealed class LateWritesTests
{
    private const string Knob = "pad.cutoff";

    private static LateWrites Ended()
    {
        LateWrites late = new();
        late.Ended([new(Knob, "900 Hz")]);
        return late;
    }

    [Fact]
    public void ATurnAfterTheTakeIsWritten()
    {
        LateWrites late = Ended();
        late.Moved(Knob);   // a new turn is heard before it writes
        Assert.False(late.Drops(Knob, "1200 Hz"));
        Assert.False(late.Drops(Knob, "900 Hz"));
    }

    [Fact]
    public void TheMovementThatWentOnIsDroppedOnce()
    {
        LateWrites late = Ended();
        Assert.True(late.Drops(Knob, "900 Hz"));
        Assert.False(late.Drops(Knob, "900 Hz"));
    }

    [Fact]
    public void AnotherValueIsSomebodysOwn()
    {
        LateWrites late = Ended();
        Assert.False(late.Drops(Knob, "0 Hz"));
        Assert.False(late.Drops(Knob, "900 Hz"));
    }
}
