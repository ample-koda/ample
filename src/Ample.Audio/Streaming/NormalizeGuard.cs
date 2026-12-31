namespace Ample.Audio.Streaming;

/// <summary>
/// Whether the gain of a normalize is of another sound than the one it gets now (a knob of the instrument was turned under the keys, and the song is not measured again
/// yet). While it is, nothing comes out louder than the loudest sample of the measured take with its gain. When it is let go the normalize looks on for a few seconds: an echo
/// before it can still ring with the loud sound. Until it is held for the first time a normalize is the build, to the bit.
/// </summary>
public sealed class NormalizeGuard
{
    private volatile bool held, turned;

    /// <summary>Gets a value indicating whether the sound is another one than the measured one. Read by the audio thread.</summary>
    public bool Held => held || turned;

    /// <summary>Gets a value indicating whether a knob is at another value than the measured song has.</summary>
    public bool Turned => turned;

    /// <summary>From here on the sound is another one; a new measurement has a guard of its own.</summary>
    public void Hold() => held = true;

    /// <summary>A knob is at another value than the song that is measured has, or no more. It is a reason of its own: letting it go leaves <see cref="Hold"/> as it is.</summary>
    /// <param name="on">Whether it is.</param>
    public void Turn(bool on) => turned = on;

    /// <summary>The sound did not change after all.</summary>
    public void Release() => held = false;
}
