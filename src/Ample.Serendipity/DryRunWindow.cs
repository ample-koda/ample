using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The one preview window of a dangerous action (todo M12): "this will happen", every item with its size, the totals, the notes, and the answers of the plan
/// with Cancel last. Escape and the close button mean Cancel. Nothing is done here: the caller acts on the answer, from the same plan.
/// </summary>
public sealed class DryRunWindow : Window
{
    private int chosen = -1;

    /// <summary>Initializes a new instance of the <see cref="DryRunWindow"/> class.</summary>
    /// <param name="plan">The dry run.</param>
    public DryRunWindow(DryRunPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        Plan = plan;
        Title = plan.Title;
        Width = 760;
        Height = plan.HasWork ? 520 : 260;
        MinWidth = 420;
        MinHeight = 220;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, plan.Title);

        DockPanel root = new() { Margin = new Thickness(16) };
        StackPanel top = new();
        top.Children.Add(new TextBlock { Text = "This will happen:", FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        top.Children.Add(new TextBlock { Text = plan.Summary, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        TextBlock totals = new() { Text = "In all: " + plan.TotalLine, Margin = new Thickness(0, 0, 0, 8) };
        System.Windows.Automation.AutomationProperties.SetName(totals, "Dry run totals");
        top.Children.Add(totals);
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);

        StackPanel bottom = new();
        foreach (string note in plan.Notes) bottom.Children.Add(new TextBlock { Text = note, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0), Opacity = 0.85 });
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        List<string> answers = plan.HasWork ? [.. plan.Choices, "Cancel"] : ["Close"];
        for (int i = 0; i < answers.Count; i++)
        {
            int index = i;
            bool cancel = i == answers.Count - 1;
            Button button = new() { Content = answers[i], Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = cancel };
            button.IsDefault = cancel ? !plan.HasWork : i == 0;   // Enter confirms only the first answer; with nothing to do it closes
            System.Windows.Automation.AutomationProperties.SetName(button, answers[i]);
            button.Click += (_, _) =>
            {
                chosen = cancel ? -1 : index;
                DialogResult = !cancel;
            };
            buttons.Children.Add(button);
        }

        bottom.Children.Add(buttons);
        DockPanel.SetDock(bottom, Dock.Bottom);
        root.Children.Add(bottom);

        if (plan.HasWork)
        {
            ListView list = new() { ItemsSource = plan.Items.Take(DryRunPlan.ShownItems).ToList() };
            System.Windows.Automation.AutomationProperties.SetName(list, "What changes");
            GridView view = new();
            view.Columns.Add(new GridViewColumn { Header = "What", DisplayMemberBinding = new Binding(nameof(DryRunItem.Action)), Width = 200 });
            view.Columns.Add(new GridViewColumn { Header = "Path", DisplayMemberBinding = new Binding(nameof(DryRunItem.Path)), Width = 380 });
            view.Columns.Add(new GridViewColumn { Header = "Size", DisplayMemberBinding = new Binding(nameof(DryRunItem.SizeText)), Width = 90 });
            list.View = view;
            if (plan.Count > DryRunPlan.ShownItems)
            {
                TextBlock more = new() { Text = $"… and {plan.Count - DryRunPlan.ShownItems} more (counted in the totals).", Margin = new Thickness(0, 4, 0, 0) };
                DockPanel.SetDock(more, Dock.Bottom);
                root.Children.Add(more);
            }

            root.Children.Add(list);
        }

        Content = root;
    }

    /// <summary>Gets the plan the window shows.</summary>
    public DryRunPlan Plan { get; }

    /// <summary>Shows the dry run and gives the index of the chosen answer of <see cref="DryRunPlan.Choices"/>, or -1 for Cancel (also Escape and closing).</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="plan">The dry run.</param>
    /// <returns>The index, or -1.</returns>
    public static int Ask(Window owner, DryRunPlan plan)
    {
        DryRunWindow window = new(plan) { Owner = owner };
        window.ShowDialog();
        return plan.HasWork ? window.chosen : -1;
    }

    /// <summary>Shows the dry run and tells whether the person confirmed its first answer.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="plan">The dry run.</param>
    /// <returns>True on the confirm.</returns>
    public static bool Confirm(Window owner, DryRunPlan plan) => Ask(owner, plan) == 0;
}
