namespace Ample.Audio.Voice;

/// <summary>
/// The one ring mod rule (plan instrument-depth ID02, from NT8): a sound times <c>1 - mix + mix * carrier</c>. The <c>ringmod</c> block and the ring and amplitude
/// interactions of the oscillators call it. JavaScript twin: <c>ringGain</c> in web/lib/clientside-ringmod.mjs.
/// </summary>
public static class RingMod
{
    /// <summary>The gain a sound is multiplied by.</summary>
    /// <param name="carrier">The carrier, -1..1.</param>
    /// <param name="mix">How much of the ring modulated sound, 0..1.</param>
    /// <returns>The gain.</returns>
    public static double Gain(double carrier, double mix) => 1 - mix + (mix * carrier);
}
