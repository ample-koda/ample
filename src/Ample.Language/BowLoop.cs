namespace Ample.Language;

/// <summary>
/// The bowed part of the <c>modal</c> model of a modal block. It runs with every note, also with <c>bow 0</c>, and feeds itself back over a delay of whole samples. Up to ample 3 an unlucky pair
/// of pitch and geometry could give that loop a gain above 1: a tone near 10 kHz that never stopped. From ample 4 on the highest partials go round with less (<c>bow-loop steady</c>, the
/// default), so every note dies out. <c>bow-loop ample-legacy-v0.3.2</c> keeps the old loop. The browser twin is in <c>web/lib/modal-resonator.mjs</c>.
/// </summary>
public static class BowLoop
{
    /// <summary>The parameter.</summary>
    public const string Parameter = "bow-loop";

    /// <summary>The word for a loop that always dies out (the default from ample 4 on).</summary>
    public const string Steady = "steady";

    /// <summary>The word that keeps the loop of ample 3.</summary>
    public const string Legacy = "ample-legacy-v0.3.2";

    /// <summary>The version from which a block that says nothing has the steady loop.</summary>
    public const int SteadyFrom = 4;

    /// <summary>The rule.</summary>
    public static readonly SoundWord Word = new(Parameter, Steady, Legacy, SteadyFrom, new HashSet<string>(StringComparer.Ordinal) { "modal" }, IsModal);

    private static bool IsModal(BlockNode block)
    {
        string model = Comments.WithoutTrailing(block.Parameters.LastOrDefault(p => p.Name == "model")?.Value ?? string.Empty).Trim().Trim('"').Trim();
        return model is "" or "modal";
    }
}
