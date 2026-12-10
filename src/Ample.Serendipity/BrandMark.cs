using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Ample.Serendipity;

/// <summary>
/// The name in two sizes, as the title bar, the project chip and the About window show it: a small "AMPLE" in front of a large "Serendipity",
/// and the stage, small, behind it. Two runs of text, never one string, so the sizes cannot drift apart.
/// </summary>
public static class BrandMark
{
    /// <summary>The size of the brand word and the stage against the size of the name.</summary>
    public const double SmallScale = 0.6;

    /// <summary>Puts the name in two sizes into a text block (what was in it is replaced).</summary>
    /// <param name="target">The text block.</param>
    /// <param name="nameSize">The font size of the name; the brand word and the stage get <see cref="SmallScale"/> of it.</param>
    /// <param name="withStage">Whether the stage ("beta") follows the name.</param>
    public static void Fill(TextBlock target, double nameSize, bool withStage = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        double small = Math.Round(nameSize * SmallScale, 1);
        target.Inlines.Clear();
        target.Inlines.Add(new Run(Product.Brand + " ") { FontSize = small, FontWeight = FontWeights.SemiBold });
        target.Inlines.Add(new Run(Product.Name) { FontSize = nameSize, FontWeight = FontWeights.Bold });
        if (withStage) target.Inlines.Add(new Run($" ({Product.Stage})") { FontSize = small, FontWeight = FontWeights.Normal });
    }
}
