using System.Windows.Input;

namespace Ample.Serendipity.Tests;

/// <summary>Pointing Koda at a block or a line (owner, 2026-11-27, as the web's koda.js): which press on Koda is a look, and which adds to what Koda looks at.</summary>
public sealed class KodaAimTests
{
    [Theory]
    [InlineData(ModifierKeys.None, 1, false, false)]   // a plain press moves Koda
    [InlineData(ModifierKeys.Control, 1, true, false)]   // Ctrl and drag: a look
    [InlineData(ModifierKeys.Control | ModifierKeys.Shift, 1, true, true)]   // Ctrl+Shift and drag: one more thing to look at
    [InlineData(ModifierKeys.Shift, 1, false, false)]   // Shift alone is not Koda's
    [InlineData(ModifierKeys.None, 2, true, false)]   // a second quick tap and drag: a look (a touch screen, a remote desktop)
    [InlineData(ModifierKeys.None, 3, true, true)]   // a third quick tap and drag: adds
    public void A_press_on_Koda_aims_or_moves_as_on_the_web(ModifierKeys modifiers, int chain, bool aim, bool add) =>
        Assert.Equal((aim, add), KodaLayer.AimOf(modifiers, chain));
}
