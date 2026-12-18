namespace Ample.Audio.Streaming;

/// <summary>
/// An effect twin that wants to know where in the take it starts after a seek (a plugin that syncs to the song position). The chain calls
/// <see cref="SetPlace"/> just before <see cref="IStreamingEffect.Reset"/> when it moves to another place.
/// </summary>
public interface IPlaceAwareEffect
{
    /// <summary>Tells the effect the take frame its next frame is made for.</summary>
    /// <param name="takeFrame">The take frame the chain plays from after the jump.</param>
    void SetPlace(long takeFrame);

    /// <summary>
    /// Tells the effect that the take looped: the frames that come next are those from <paramref name="takeFrame"/> on, and the effect is not reset (it rings on into
    /// the next lap). Called on the audio thread: no allocation, no lock.
    /// </summary>
    /// <param name="takeFrame">The take frame the next lap starts at.</param>
    void Wrapped(long takeFrame);
}
