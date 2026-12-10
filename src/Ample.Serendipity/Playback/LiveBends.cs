namespace Ample.Serendipity.Playback;

/// <summary>
/// The pitch wheel of the Studio, one value per MIDI channel (1 to 16; the on-screen keyboard plays on channel 1): a value set here bends the live notes of the
/// Fuse chain and of the open live instruments (the Delay Llama). The live instruments listen to every channel, so the channel that moved last is what they
/// bend by. Any thread.
/// </summary>
public static class LiveBends
{
    private static readonly long[] Values = new long[16];

    /// <summary>A bend moved (the screen's wheel or a MIDI keyboard's).</summary>
    public static event Action<int, double>? Moved;

    /// <summary>The bend of a channel in semitones.</summary>
    /// <param name="channel">1 to 16.</param>
    /// <returns>The semitones.</returns>
    public static double Of(int channel) => BitConverter.Int64BitsToDouble(Interlocked.Read(ref Values[Math.Clamp(channel, 1, 16) - 1]));

    /// <summary>Sets the bend of a channel and bends the live notes by it.</summary>
    /// <param name="channel">1 to 16.</param>
    /// <param name="semitones">Semitones, 0 for the middle.</param>
    public static void Set(int channel, double semitones)
    {
        double value = double.IsFinite(semitones) ? Math.Clamp(semitones, -24, 24) : 0;
        int at = Math.Clamp(channel, 1, 16);
        Interlocked.Exchange(ref Values[at - 1], BitConverter.DoubleToInt64Bits(value));
        FuseChainHost.Shared?.Bend(value);
        RealtimeInstruments.Bend(value);
        Moved?.Invoke(at, value);
    }

    /// <summary>The bend of a MIDI pitch wheel message in semitones: 8192 is the middle, <paramref name="range"/> semitones at either end (the web's <c>bendValue</c>).</summary>
    /// <param name="wheel">0 to 16383.</param>
    /// <param name="range">The semitones at the ends (2 by default).</param>
    /// <returns>The semitones.</returns>
    public static double FromWheel(int wheel, double range = 2) => Math.Clamp((Math.Clamp(wheel, 0, 16383) / 8192.0) - 1, -1, 1) * range;
}
