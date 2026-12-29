namespace Ample.Audio.Engine;

/// <summary>
/// The end of a filter that rings down: a number that is as good as nothing becomes 0. After a sound ends, the memory of a filter falls for ever, into numbers so small
/// (under 2.2e-308) that a processor works them out many times slower: silence took up to 15 times the time of sound (#3448).
/// No sample changes its value: the limit is some thirty powers of ten under the smallest number a float take can hold, and it does nothing to an ordinary
/// number that is added to it. In a silent stretch only the sign of a zero can differ. The limit is as high as this so that a square, or a product of two, is still an ordinary number.
/// </summary>
internal static class Vanishing
{
    /// <summary>The size under which a number is nothing.</summary>
    internal const double Limit = 1e-75;

    /// <summary>The number, or 0 when it is as good as nothing.</summary>
    /// <param name="value">The number a filter keeps.</param>
    /// <returns>The number to keep.</returns>
    internal static double Settled(double value) => Math.Abs(value) < Limit ? 0 : value;
}
