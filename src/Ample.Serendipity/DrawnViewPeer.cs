using System.Windows;
using System.Windows.Automation.Peers;

namespace Ample.Serendipity;

/// <summary>
/// The UI Automation face of a view that draws itself (the board, the arrangement, the mixer): it is found by its name, it can take the keyboard focus, and it tells
/// what is selected through its item status (a screen reader reads it, a UI test checks it).
/// </summary>
/// <param name="owner">The view.</param>
/// <param name="className">The class name UI Automation reports.</param>
internal sealed class DrawnViewPeer(FrameworkElement owner, string className) : FrameworkElementAutomationPeer(owner)
{
    /// <inheritdoc/>
    protected override string GetClassNameCore() => className;

    /// <inheritdoc/>
    protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Pane;

    /// <inheritdoc/>
    protected override bool IsKeyboardFocusableCore() => true;
}
