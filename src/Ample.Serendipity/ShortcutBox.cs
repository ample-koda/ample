using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>
/// The field of a shortcut in Settings: a person presses the keys in it; a screen reader or UI Automation can also write them as text ("Ctrl+Alt+J", empty for none) through
/// the value pattern, which a read-only text box refuses. The text goes through <see cref="Typed"/>, which reads it as the keys pressed would be read.
/// </summary>
public sealed class ShortcutBox : TextBox
{
    /// <summary>Gets or sets what happens with keys written as text (the settings window checks and keeps them).</summary>
    public Action<string>? Typed { get; set; }

    /// <inheritdoc/>
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed class Peer(ShortcutBox owner) : TextBoxAutomationPeer(owner), IValueProvider
    {
        bool IValueProvider.IsReadOnly => false;

        string IValueProvider.Value => owner.Text;

        void IValueProvider.SetValue(string value)
        {
            if (!owner.IsEnabled) throw new ElementNotEnabledException();
            owner.Typed?.Invoke(value ?? string.Empty);
        }

        public override object GetPattern(PatternInterface patternInterface) => patternInterface == PatternInterface.Value ? this : base.GetPattern(patternInterface);
    }
}
