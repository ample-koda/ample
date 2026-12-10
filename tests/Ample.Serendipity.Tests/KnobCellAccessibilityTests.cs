using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>The knob cell of an option (issue 1824): the knob has its own automation name, and a refused entry shows its reason inline.</summary>
public sealed class KnobCellAccessibilityTests
{
    private static SectionRow Cutoff() => new("cutoff", "filter1.cutoff", "800 Hz", true, null, string.Empty, "Hz", 20, 20000, "1000 Hz");

    [Fact]
    public void The_knob_has_its_own_automation_name_and_a_peer()
    {
        WpfThread.Run(() =>
        {
            FrameworkElement cell = OptionCard.Cell(Cutoff(), (_, _) => { }, (_, _) => { }, false, Colors.Orange);
            KnobControl knob = FindAll(cell).OfType<KnobControl>().Single();
            AutomationPeer peer = UIElementAutomationPeer.CreatePeerForElement(knob);
            Assert.NotNull(peer);
            Assert.Equal("cutoff of filter1 knob", peer.GetName());
            Assert.Equal(AutomationControlType.Slider, peer.GetAutomationControlType());
        });
    }

    [Fact]
    public void A_rejected_entry_shows_its_reason_inline_and_writes_nothing()
    {
        WpfThread.Run(() =>
        {
            List<string> written = [];
            FrameworkElement cell = OptionCard.Cell(Cutoff(), (p, t) => written.Add(p + "=" + t), (_, _) => { }, false, Colors.Orange);
            AutomationValueBox lcd = FindAll(cell).OfType<AutomationValueBox>().Single();
            TextBlock error = FindAll(cell).OfType<TextBlock>().Single(t => t.Foreground is SolidColorBrush b && b.Color == Color.FromRgb(0xF4, 0x47, 0x47));
            Assert.Equal(Visibility.Collapsed, error.Visibility);
            ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(lcd).GetPattern(PatternInterface.Value)!).SetValue("banana");
            Assert.Empty(written);
            Assert.Equal(Visibility.Visible, error.Visibility);
            Assert.False(string.IsNullOrWhiteSpace(error.Text));
            ((IValueProvider)UIElementAutomationPeer.CreatePeerForElement(lcd).GetPattern(PatternInterface.Value)!).SetValue("900");
            Assert.Equal(["filter1.cutoff=900 Hz"], written);
            Assert.Equal(Visibility.Collapsed, error.Visibility);
        });
    }

    private static IEnumerable<DependencyObject> FindAll(DependencyObject root)
    {
        yield return root;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
            if (child is DependencyObject d)
                foreach (DependencyObject x in FindAll(d)) yield return x;
    }
}
