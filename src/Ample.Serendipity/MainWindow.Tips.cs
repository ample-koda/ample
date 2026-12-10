using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>
/// Q3: tips on gestures. The moment a gesture becomes possible (a block is chosen, Koda is moved, a view of the song shows) asks <see cref="GestureTips"/> for a
/// tip; it shows in a small box at the bottom of the window with "Got it" (never again) and "No more tips" (all off), and goes by itself after a while (it then
/// counts as shown once). What the person chose is kept in the Studio's own settings. The picture mode and the UI tests never see a tip.
/// </summary>
public partial class MainWindow
{
    private static readonly TimeSpan TipLifetime = TimeSpan.FromSeconds(9);
    private readonly HashSet<string> tipsThisSession = new(StringComparer.Ordinal);
    private Popup? tipPopup;
    private DispatcherTimer? tipTimer;

    // the moments of a song: a block chosen on the board and a view that shows
    private void WireTips(SongDocument doc)
    {
        doc.SelectionChanged += block => { if (block is not null && ReferenceEquals(doc, ActiveDocument)) OfferTip("block-chosen"); };
        doc.ViewShown += view => { if (GestureTips.MomentOfView(view) is { } moment && ReferenceEquals(doc, ActiveDocument)) OfferTip(moment); };
    }

    /// <summary>Shows the next tip of a moment, if there is one the person has not seen enough or dismissed.</summary>
    /// <param name="moment">The moment.</param>
    private void OfferTip(string moment)
    {
        if (PictureRun || Environment.GetEnvironmentVariable("AMPLE_STUDIO_SETTINGS") is { Length: > 0 }) return;   // the picture mode and the UI tests (their own settings file)
        if (tipPopup is { IsOpen: true }) return;   // one tip at a time
        if (GestureTips.Next(settings.Tips, moment, tipsThisSession) is not { } tip) return;
        tipsThisSession.Add(tip.Id);
        GestureTips.MarkShown(settings.Tips, tip);
        _ = settings.Save(StudioSettings.DefaultPath);
        ShowTip(tip);
    }

    private void ShowTip(GestureTip tip)
    {
        CloseTip();
        TextBlock text = new() { Text = tip.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Margin = new Thickness(0, 0, 0, 8) };
        text.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        Button gotIt = new() { Content = "Got it", Padding = new Thickness(10, 2, 10, 2), Margin = new Thickness(0, 0, 6, 0) };
        Button off = new() { Content = "No more tips", Padding = new Thickness(10, 2, 10, 2) };
        System.Windows.Automation.AutomationProperties.SetName(gotIt, "Got it");
        System.Windows.Automation.AutomationProperties.SetName(off, "No more tips");
        gotIt.Click += (_, _) =>
        {
            GestureTips.Dismiss(settings.Tips, tip);
            _ = settings.Save(StudioSettings.DefaultPath);
            CloseTip();
        };
        off.Click += (_, _) =>
        {
            settings.Tips.On = false;
            _ = settings.Save(StudioSettings.DefaultPath);
            CloseTip();
            Status.Text = "Tips are off. Help > Show the tips again turns them back on.";
        };
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Children = { gotIt, off } };
        Border box = new()
        {
            Padding = new Thickness(12, 10, 12, 10),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            Child = new StackPanel { Children = { text, buttons } },
        };
        box.SetResourceReference(Border.BackgroundProperty, "Chrome");
        box.SetResourceReference(Border.BorderBrushProperty, "Accent");
        System.Windows.Automation.AutomationProperties.SetName(box, "Tip");
        tipPopup = new Popup
        {
            Child = box,
            PlacementTarget = this,
            Placement = PlacementMode.Relative,
            HorizontalOffset = Math.Max(0, ActualWidth - 480),
            VerticalOffset = Math.Max(0, ActualHeight - 150),
            AllowsTransparency = true,
            StaysOpen = true,
            IsOpen = true,
        };
        tipTimer = new DispatcherTimer { Interval = TipLifetime };
        tipTimer.Tick += (_, _) => CloseTip();
        tipTimer.Start();
    }

    private void CloseTip()
    {
        tipTimer?.Stop();
        tipTimer = null;
        if (tipPopup is not null) tipPopup.IsOpen = false;
        tipPopup = null;
    }

    // Help > Show the tips again
    private void ResetTipsClick(object sender, RoutedEventArgs e)
    {
        GestureTips.Reset(settings.Tips);
        tipsThisSession.Clear();
        if (!PictureRun) _ = settings.Save(StudioSettings.DefaultPath);
        Status.Text = "The tips show again the next times a gesture can be used.";
    }
}
