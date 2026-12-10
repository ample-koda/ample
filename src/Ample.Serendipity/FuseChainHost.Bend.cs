using Ample.Audio.Streaming;

namespace Ample.Serendipity;

/// <summary>The pitch wheel of the live notes of the chain (the on-screen keyboard, a MIDI keyboard): every live instrument under the chain bends its live notes.</summary>
public sealed partial class FuseChainHost
{
    /// <summary>Bends the live notes of every instrument under the chain (any thread; smoothed on the audio thread). The notes of the takes do not bend.</summary>
    /// <param name="semitones">Semitones, 0 for the middle.</param>
    /// <returns>False when nothing plays live under the chain.</returns>
    public bool Bend(double semitones)
    {
        if (voice is not { } v) return false;
        bool any = false;
        foreach (IStreamingInstrument i in v.Instruments())
        {
            i.Bend(semitones);
            any = true;
        }

        return any;
    }
}
