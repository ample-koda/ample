namespace Ample.Serendipity.Tests;

/// <summary>S3: which notes of the clip the live llama holds.</summary>
public sealed class LlamaClipLiveTests
{
    [Fact]
    public void A_note_sounds_from_its_start_up_to_its_end()
    {
        SungNote[] notes = [new(0, 1, 60, 90), new(1, 2, 62, 80), new(0.5, 3, 60, 70)];
        Assert.Equal([60], LlamaWindow.SoundingAt(notes, 0).Keys);
        Assert.Equal(70, LlamaWindow.SoundingAt(notes, 0.75)[60]);
        Assert.Equal([60, 62], LlamaWindow.SoundingAt(notes, 1).Keys.Order());
        Assert.Empty(LlamaWindow.SoundingAt(notes, 3));
    }
}
