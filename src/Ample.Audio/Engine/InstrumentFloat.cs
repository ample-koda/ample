namespace Ample.Audio.Engine;

/// <summary>
/// The float output stage of the instruments whose core already computes in float or double (ample 3, plan/float-ample4 step 7): the sample times the output gain,
/// divided by 32768, as a float take, with no clip and no rounding to 16 bits. JavaScript twin: <c>web/lib/instrument-float.mjs</c>.
/// </summary>
internal static class InstrumentFloat
{
    /// <summary>One output sample as a float: <c>(float)(x * gain / 32768.0)</c>.</summary>
    /// <param name="x">The sample of the core (full scale is 32768 after the gain).</param>
    /// <param name="gain">The output gain.</param>
    /// <returns>The float sample.</returns>
    internal static float Sample(double x, double gain) => (float)(x * gain / 32768.0);

    /// <summary>Gives the audio output of an instrument as a float take.</summary>
    /// <param name="left">The left channel of the core.</param>
    /// <param name="right">The right channel, or null for the same as the left.</param>
    /// <param name="gain">The output gain.</param>
    /// <param name="rate">The sample rate.</param>
    /// <returns>The outputs.</returns>
    internal static IReadOnlyList<RenderOutput> Out(float[] left, float[]? right, double gain, int rate)
    {
        float[] l = Scale(left, gain);
        return [new RenderOutput("audio", FloatTake.Encode(l, right is null ? l : Scale(right, gain), rate))];
    }

    private static float[] Scale(float[] x, double gain)
    {
        float[] y = new float[x.Length];
        for (int i = 0; i < x.Length; i++) y[i] = Sample(x[i], gain);
        return y;
    }
}
