namespace Ample.Tracker.Foundations;

/// <summary>What a sample cursor runs through: the length, a loop, and a loop while the key is held. An End of 0 is no loop.</summary>
public readonly record struct LoopSpec(
    int Length, int LoopStart = 0, int LoopEnd = 0, bool LoopPingPong = false, int HoldStart = 0, int HoldEnd = 0, bool HoldPingPong = false);

/// <summary>A place in a sample that runs through two loops, one while the key is held and one after. Whole frames and a 32-bit
/// fraction, so nothing drifts.</summary>
public partial struct DualLoopCursor
{
    /// <summary>Starts at a frame, with the key held.</summary>
    /// <param name="spec">The sample.</param>
    /// <param name="start">The first frame.</param>
    public partial void Start(in LoopSpec spec, int start);

    /// <summary>Releases the key: the hold loop ends.</summary>
    public partial void Release();

    /// <summary>Moves on.</summary>
    /// <param name="whole">Whole frames of the step.</param>
    /// <param name="fraction">The rest of the step, in 1/2^32.</param>
    /// <param name="steps">How many steps, 1 or more; any number takes the same time.</param>
    public partial void Advance(int whole, uint fraction, long steps);

    /// <summary>The frame now, inside the sample; the length when it is over.</summary>
    public partial int Position { get; }

    /// <summary>The rest of the place, in 1/2^32.</summary>
    public partial uint Fraction { get; }

    /// <summary>Whether it runs backwards now.</summary>
    public partial bool Backward { get; }

    /// <summary>Whether the sample is over.</summary>
    public partial bool Ended { get; }

    /// <summary>The frame that the ear gets after a frame, some frames on (or back when negative), through the loop: for
    /// interpolation.</summary>
    /// <param name="offset">How far, -8 to 8.</param>
    /// <returns>A frame, or -1 for silence.</returns>
    public partial int Neighbour(int offset);
}
