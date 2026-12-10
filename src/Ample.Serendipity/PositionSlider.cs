using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The position slider: a value set by UI Automation (RangeValue) raises <see cref="UiaSeek"/>; no other change of the value does.</summary>
public sealed class PositionSlider : Slider
{
    /// <summary>Raised when UI Automation sets the value.</summary>
    public event Action<double>? UiaSeek;

    internal void RaiseUiaSeek(double seconds) => UiaSeek?.Invoke(seconds);

    protected override AutomationPeer OnCreateAutomationPeer() => new PositionSliderPeer(this);

    private sealed class PositionSliderPeer(PositionSlider owner) : SliderAutomationPeer(owner), IRangeValueProvider
    {
        public override object? GetPattern(PatternInterface patternInterface) =>
            patternInterface == PatternInterface.RangeValue ? this : base.GetPattern(patternInterface);

        bool IRangeValueProvider.IsReadOnly => !owner.IsEnabled;

        double IRangeValueProvider.LargeChange => owner.LargeChange;

        double IRangeValueProvider.Maximum => owner.Maximum;

        double IRangeValueProvider.Minimum => owner.Minimum;

        double IRangeValueProvider.SmallChange => owner.SmallChange;

        double IRangeValueProvider.Value => owner.Value;

        void IRangeValueProvider.SetValue(double value)
        {
            if (!owner.IsEnabled) throw new System.Windows.Automation.ElementNotEnabledException();
            if (value < owner.Minimum || value > owner.Maximum) throw new ArgumentOutOfRangeException(nameof(value));
            owner.Value = value;
            owner.RaiseUiaSeek(value);
        }
    }
}
