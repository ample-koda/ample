using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>A text box that says when a value was set through UI Automation (the Value pattern), so the owner can commit it whether or not the box has the keyboard focus.</summary>
public sealed class AutomationValueBox : TextBox
{
    /// <summary>A value was set through UI Automation.</summary>
    public event Action? ValueSetByAutomation;

    internal void RaiseValueSet() => ValueSetByAutomation?.Invoke();

    /// <inheritdoc />
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(AutomationValueBox box) : TextBoxAutomationPeer(box), IValueProvider
    {
        string IValueProvider.Value => box.Text;

        bool IValueProvider.IsReadOnly => box.IsReadOnly;

        void IValueProvider.SetValue(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            if (!box.IsEnabled) throw new System.Windows.Automation.ElementNotEnabledException();
            if (box.IsReadOnly) throw new InvalidOperationException("The box is read-only.");
            box.Text = value;
            box.RaiseValueSet();
        }

        public override object? GetPattern(PatternInterface pattern) => pattern == PatternInterface.Value ? this : base.GetPattern(pattern);
    }
}
