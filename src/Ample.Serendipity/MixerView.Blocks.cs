using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>Copy and paste of an input of the mixer: the blocks behind it (plan/block-clipboard/PLAN.md, section 2).</summary>
public sealed partial class MixerView
{
    /// <summary>Raised to copy the source, the effects and the sends of an input: the mixer or bus, and the input (0 for audio1).</summary>
    public event Action<string, int>? LaneCopyRequested;

    /// <summary>Raised to paste copied blocks; true opens the window Paste special.</summary>
    public event Action<bool>? BlocksPasteRequested;

    /// <summary>
    /// The lines about blocks in the menu of a strip (MixerView.Menu.cs).
    /// </summary>
    /// <param name="mixerBlock">The mixer or bus.</param>
    /// <param name="lane">The input, or -1 for a strip that is no input.</param>
    /// <returns>The lines.</returns>
    internal IReadOnlyList<MenuItem> BlockItems(string mixerBlock, int lane)
    {
        MenuItem Item(string header, bool enabled, Action run)
        {
            MenuItem item = new() { Header = header, IsEnabled = enabled };
            item.Click += (_, _) => run();
            return item;
        }

        return
        [
            Item("Copy the blocks of this input", lane >= 0, () => LaneCopyRequested?.Invoke(mixerBlock, lane)),
            Item("Paste blocks", true, () => BlocksPasteRequested?.Invoke(false)),
            Item("Paste special…", true, () => BlocksPasteRequested?.Invoke(true)),
        ];
    }
}
