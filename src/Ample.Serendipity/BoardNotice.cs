using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Threading;

namespace Ample.Serendipity;

/// <summary>A few words beside a new card, with Undo, that go away by themselves. It takes no focus and no click that is not on its own Undo.</summary>
internal sealed class BoardNotice
{
    private readonly Popup popup;
    private readonly TextBlock words;
    private readonly Hyperlink undo;
    private readonly DispatcherTimer timer;
    private Action? run;

    /// <summary>Initializes a new instance of the <see cref="BoardNotice"/> class.</summary>
    /// <param name="owner">The view it stands over.</param>
    public BoardNotice(FrameworkElement owner)
    {
        undo = new Hyperlink(new Run("Undo"));
        undo.Click += (_, _) =>
        {
            Action? now = run;
            Hide();
            now?.Invoke();
        };
        words = new TextBlock { FontSize = 12, Margin = new Thickness(8, 5, 8, 5) };
        Border box = new() { Child = words, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(4) };
        box.SetResourceReference(Border.BackgroundProperty, "Panel");
        box.SetResourceReference(Border.BorderBrushProperty, "Accent");
        words.SetResourceReference(TextBlock.ForegroundProperty, "Text");
        AutomationProperties.SetAutomationId(words, "BoardNotice");
        AutomationProperties.SetLiveSetting(words, AutomationLiveSetting.Polite);
        popup = new Popup { PlacementTarget = owner, Placement = PlacementMode.Relative, AllowsTransparency = true, StaysOpen = true, Focusable = false, Child = box };
        timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(6) };
        timer.Tick += (_, _) => Hide();
        owner.Unloaded += (_, _) => Hide();
        owner.IsVisibleChanged += (_, e) => { if (e.NewValue is false) Hide(); };
    }

    /// <summary>Shows the words at a place of the view for six seconds.</summary>
    /// <param name="text">The words.</param>
    /// <param name="at">The place in the view.</param>
    /// <param name="takeBack">What Undo does.</param>
    public void Show(string text, Point at, Action takeBack)
    {
        run = takeBack;
        words.Inlines.Clear();
        words.Inlines.Add(new Run(text + "  "));
        words.Inlines.Add(undo);
        popup.HorizontalOffset = at.X;
        popup.VerticalOffset = at.Y;
        popup.IsOpen = true;
        timer.Stop();
        timer.Start();
    }

    /// <summary>Takes it away.</summary>
    public void Hide()
    {
        timer.Stop();
        popup.IsOpen = false;
        run = null;
    }
}
