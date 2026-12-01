using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>The list of what the person allowed the assistant for good, each with Revoke (R2).</summary>
public sealed class AssistantGrantsWindow : Window
{
    private readonly StackPanel rows = new();
    private readonly Func<IReadOnlyList<AssistantGrant>> list;
    private readonly Action<AssistantGrant> revoke;

    /// <summary>Makes the window.</summary>
    /// <param name="list">The permissions as they are now.</param>
    /// <param name="revoke">Takes one back.</param>
    public AssistantGrantsWindow(Func<IReadOnlyList<AssistantGrant>> list, Action<AssistantGrant> revoke)
    {
        this.list = list;
        this.revoke = revoke;
        Title = "Assistant permissions";
        Width = 720;
        Height = 360;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        Content = new ScrollViewer { Content = rows, Margin = new Thickness(16), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Fill();
    }

    private void Fill()
    {
        rows.Children.Clear();
        IReadOnlyList<AssistantGrant> grants = list();
        rows.Children.Add(new TextBlock
        {
            Text = grants.Count == 0
                ? "Nothing is allowed for good. A permission appears here after you answer \"Always for this project\" to a question of the assistant."
                : "The assistant may write in these folders without asking again.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });
        foreach (AssistantGrant grant in grants)
        {
            DockPanel row = new() { Margin = new Thickness(0, 0, 0, 6) };
            Button button = new() { Content = "Revoke", Padding = new Thickness(12, 2, 12, 2), Margin = new Thickness(8, 0, 0, 0) };
            System.Windows.Automation.AutomationProperties.SetName(button, "Revoke " + grant.Folder);
            button.Click += (_, _) =>
            {
                revoke(grant);
                Fill();
            };
            DockPanel.SetDock(button, Dock.Right);
            row.Children.Add(button);
            row.Children.Add(new TextBlock { Text = grant.Folder + "   (project " + grant.Project + ")", TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center });
            rows.Children.Add(row);
        }
    }
}
