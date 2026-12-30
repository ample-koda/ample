namespace Ample.Audio.Engine;

/// <summary>
/// A gain that Build puts on the finished sound of a block, frame by frame and without a memory: the levels of a clip (<see cref="ClipLevelCurve"/>) and the curve on the gain of
/// an instrument (<see cref="GainCurveLevels"/>). The live twin does the same step with the same numbers. An instance belongs to one reader; reading a frame allocates nothing.
/// </summary>
internal interface ITakeLevels
{
    /// <summary>Gets a text that is equal only when two of them sound the same.</summary>
    string Key { get; }

    /// <summary>Gets a value indicating whether it has a pan (a mono sound then becomes stereo).</summary>
    bool HasPan { get; }

    /// <summary>The same levels for another reader.</summary>
    /// <returns>The copy.</returns>
    ITakeLevels ForAnotherReader();

    /// <summary>One frame of a 16-bit take, as the build makes it.</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    /// <param name="left">The left side (the sound itself when it is mono).</param>
    /// <param name="right">The right side.</param>
    /// <param name="stereo">Whether the sound is stereo.</param>
    void Step(long frame, ref int left, ref int right, bool stereo);

    /// <summary>One frame of a float take, as the build makes it.</summary>
    /// <param name="frame">The frame, counted from bar 1.</param>
    /// <param name="left">The left side (the sound itself when it is mono).</param>
    /// <param name="right">The right side.</param>
    /// <param name="stereo">Whether the sound is stereo.</param>
    void Step(long frame, ref float left, ref float right, bool stereo);
}
