namespace Ample.Audio.Streaming;

/// <summary>
/// An instrument that begins at a place by itself, without what came before it: the notes that sound there start again, and what rang before is not there. For one that cannot
/// give the frames of the take there (<see cref="ISeekableInstrument"/>) and that is slow to play up to it, as a plugin in a program of its own.
/// </summary>
public interface IPlacedInstrument : IStreamingInstrument
{
    /// <summary>Goes to a frame. It does not wait: the sound comes when it is made.</summary>
    /// <param name="frame">The frame of the take.</param>
    /// <returns>False when it cannot (a wrapper around another instrument): it is then played from its start.</returns>
    bool BeginAt(long frame);
}
