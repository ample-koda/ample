namespace Ample.Audio.Voice;

/// <summary>
/// The 32 connection schemes of the six operators of a DX7 (plan instrument-depth M7), as facts: which operators are heard, which modulates which, and where
/// the feedback goes from and to. Operators are numbered 1 to 6 as on the instrument; every modulation goes from a higher number to a lower one.
/// </summary>
/// <param name="Number">1 to 32.</param>
/// <param name="Carriers">The operators that are heard.</param>
/// <param name="Links">The phase modulations: from, to (1-based).</param>
/// <param name="FeedbackFrom">The operator whose output feeds back.</param>
/// <param name="FeedbackTo">The operator that is modulated by it (the same operator is plain self feedback).</param>
public sealed record DxAlgorithm(int Number, IReadOnlyList<int> Carriers, IReadOnlyList<(int From, int To)> Links, int FeedbackFrom, int FeedbackTo)
{
    /// <summary>The number of operators of every algorithm.</summary>
    public const int Operators = 6;

    /// <summary>The algorithms 1 to 32.</summary>
    public static IReadOnlyList<DxAlgorithm> All { get; } =
    [
        new(1, [1, 3], [(6, 5), (5, 4), (4, 3), (2, 1)], 6, 6),
        new(2, [1, 3], [(6, 5), (5, 4), (4, 3), (2, 1)], 2, 2),
        new(3, [1, 4], [(6, 5), (5, 4), (3, 2), (2, 1)], 6, 6),
        new(4, [1, 4], [(6, 5), (5, 4), (3, 2), (2, 1)], 4, 6),
        new(5, [1, 3, 5], [(6, 5), (4, 3), (2, 1)], 6, 6),
        new(6, [1, 3, 5], [(6, 5), (4, 3), (2, 1)], 5, 6),
        new(7, [1, 3], [(6, 5), (5, 3), (4, 3), (2, 1)], 6, 6),
        new(8, [1, 3], [(6, 5), (5, 3), (4, 3), (2, 1)], 4, 4),
        new(9, [1, 3], [(6, 5), (5, 3), (4, 3), (2, 1)], 2, 2),
        new(10, [1, 4], [(6, 4), (5, 4), (3, 2), (2, 1)], 3, 3),
        new(11, [1, 4], [(6, 4), (5, 4), (3, 2), (2, 1)], 6, 6),
        new(12, [1, 3], [(6, 3), (5, 3), (4, 3), (2, 1)], 2, 2),
        new(13, [1, 3], [(6, 3), (5, 3), (4, 3), (2, 1)], 6, 6),
        new(14, [1, 3], [(6, 4), (5, 4), (4, 3), (2, 1)], 6, 6),
        new(15, [1, 3], [(6, 4), (5, 4), (4, 3), (2, 1)], 2, 2),
        new(16, [1], [(6, 5), (4, 3), (5, 1), (3, 1), (2, 1)], 6, 6),
        new(17, [1], [(6, 5), (4, 3), (5, 1), (3, 1), (2, 1)], 2, 2),
        new(18, [1], [(6, 5), (5, 4), (4, 1), (3, 1), (2, 1)], 3, 3),
        new(19, [1, 4, 5], [(6, 5), (6, 4), (3, 2), (2, 1)], 6, 6),
        new(20, [1, 2, 4], [(6, 4), (5, 4), (3, 2), (3, 1)], 3, 3),
        new(21, [1, 2, 4, 5], [(6, 5), (6, 4), (3, 2), (3, 1)], 3, 3),
        new(22, [1, 3, 4, 5], [(6, 5), (6, 4), (6, 3), (2, 1)], 6, 6),
        new(23, [1, 2, 4, 5], [(6, 5), (6, 4), (3, 2)], 6, 6),
        new(24, [1, 2, 3, 4, 5], [(6, 5), (6, 4), (6, 3)], 6, 6),
        new(25, [1, 2, 3, 4, 5], [(6, 5), (6, 4)], 6, 6),
        new(26, [1, 2, 4], [(6, 4), (5, 4), (3, 2)], 6, 6),
        new(27, [1, 2, 4], [(6, 4), (5, 4), (3, 2)], 3, 3),
        new(28, [1, 3, 6], [(5, 4), (4, 3), (2, 1)], 5, 5),
        new(29, [1, 2, 3, 5], [(6, 5), (4, 3)], 6, 6),
        new(30, [1, 2, 3, 6], [(5, 4), (4, 3)], 5, 5),
        new(31, [1, 2, 3, 4, 5], [(6, 5)], 6, 6),
        new(32, [1, 2, 3, 4, 5, 6], [], 6, 6),
    ];
}
