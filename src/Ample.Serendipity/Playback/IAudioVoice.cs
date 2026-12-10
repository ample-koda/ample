namespace Ample.Serendipity.Playback;

/// <summary>
/// One sound that plays through the <see cref="StudioAudioOutput"/>: a take, a file preview, a live chain, an instrument. <see cref="Render"/> runs on the audio
/// thread with the output's rate and channels (plan/native-studio-fuse.md 6.1): it adds into the buffer, never overwrites it, and must not allocate, lock with
/// the UI, log or touch the disk.
/// </summary>
public interface IAudioVoice
{
    /// <summary>Gets a short name for diagnostics.</summary>
    string Name { get; }

    /// <summary>Adds the next frames of this voice into the mix.</summary>
    /// <param name="interleaved">The mix buffer (frames times the output's channels), to add into.</param>
    /// <param name="frames">How many frames.</param>
    /// <returns>False when the voice has ended and may be taken out of the mix.</returns>
    bool Render(Span<float> interleaved, int frames);
}

/// <summary>
/// A voice that is played: notes and parameters come from the UI or a MIDI thread and are queued to the audio thread by the instrument itself (for example
/// with <see cref="RealtimeQueue{T}"/>). The streaming Delay Llama voice of S3 implements it. A frame offset counts from the start of the next buffer.
/// </summary>
public interface IRealtimeInstrument : IAudioVoice
{
    /// <summary>Starts a note.</summary>
    /// <param name="pitch">The MIDI pitch (0-127).</param>
    /// <param name="velocity">How loud (1-127).</param>
    /// <param name="frameOffset">Frames into the next buffer.</param>
    void NoteOn(int pitch, int velocity, int frameOffset);

    /// <summary>Ends a note.</summary>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="frameOffset">Frames into the next buffer.</param>
    void NoteOff(int pitch, int frameOffset);

    /// <summary>Sets a parameter of the instrument (its name in the song, a value in the block's own unit).</summary>
    /// <param name="name">The parameter.</param>
    /// <param name="value">The value.</param>
    void SetParameter(string name, double value);

    /// <summary>Ends every note.</summary>
    void AllNotesOff();

    /// <summary>Bends the notes that sound (the pitch wheel), smoothed by the instrument. Default: no bend.</summary>
    /// <param name="semitones">Semitones, 0 for the middle.</param>
    void Bend(double semitones)
    {
    }
}
