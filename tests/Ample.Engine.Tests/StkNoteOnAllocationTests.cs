using Ample.Audio.Stk;

namespace Ample.Core.Tests;

/// <summary>A note on retunes the strings of an STK instrument (its loop filter's phase delay was two arrays per string): no allocation at all (the audio thread of the live twin must not make garbage).</summary>
public sealed class StkNoteOnAllocationTests
{
    [Fact]
    public void A_mandolin_note_on_allocates_nothing()
    {
        StkMandolin mandolin = new(44100);
        mandolin.NoteOn(220, 0.8);
        long before = GC.GetAllocatedBytesForCurrentThread();
        mandolin.NoteOn(330, 0.8);
        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
    }
}
