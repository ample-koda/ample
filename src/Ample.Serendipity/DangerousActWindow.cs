using System.ComponentModel;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The one window of every dangerous act: what the dry run says it changes, the backup, the text to type, the reason, and "Do it" that stays off until both are
/// right. Escape and closing change nothing; while the act runs the window stays. Nothing is filled in for the person.
/// </summary>
public sealed class DangerousActWindow : Window
{
    private readonly DangerousActModel model;
    private readonly CancellationTokenSource stop = new();
    private readonly StackPanel impact = new();
    private readonly TextBlock advice = Line("Backup advice"), auto = Line("Automatic backup"), instruction = Line("What to type"), missing = Line("Missing"), status = Line("Status");
    private readonly TextBox typed = Box("Type the text exactly", "DangerTyped"), reason = Box("Reason", "DangerReason");
    private readonly Button backUp = Make("Make a backup now"), doIt = Make("Do it"), cancel = Make("Cancel");
    private DangerPlan? shown;

    /// <summary>Initializes a new instance of the <see cref="DangerousActWindow"/> class.</summary>
    /// <param name="model">The act, with its dry run already worked out.</param>
    internal DangerousActWindow(DangerousActModel model)
    {
        this.model = model;
        Width = 600;
        MinWidth = 420;
        MaxHeight = 760;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        missing.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        AutomationProperties.SetName(impact, "What this changes");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);

        StackPanel body = new();
        body.Children.Add(Head("What this changes"));
        body.Children.Add(new ScrollViewer { Content = impact, MaxHeight = 260, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        body.Children.Add(Head("Backup"));
        body.Children.Add(advice);
        body.Children.Add(auto);
        backUp.HorizontalAlignment = HorizontalAlignment.Left;
        backUp.Margin = new Thickness(0, 6, 0, 0);
        body.Children.Add(backUp);
        body.Children.Add(Head("Accept"));
        body.Children.Add(instruction);
        body.Children.Add(typed);
        TextBlock why = Line("Reason label");
        why.Text = "Why? The reason is kept in AMPLE Redux.";
        why.Margin = new Thickness(0, 8, 0, 0);
        body.Children.Add(why);
        body.Children.Add(reason);

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(doIt);
        buttons.Children.Add(cancel);
        body.Children.Add(missing);
        body.Children.Add(status);
        body.Children.Add(buttons);
        Content = new Border { Child = body, Padding = new Thickness(16) };

        typed.TextChanged += (_, _) => model.Answer(typed.Text, reason.Text);
        reason.TextChanged += (_, _) => model.Answer(typed.Text, reason.Text);
        backUp.Click += async (_, _) => await model.BackUpAsync(stop.Token);
        doIt.Click += async (_, _) =>
        {
            if (await model.RunAsync(CancellationToken.None) && IsVisible) DialogResult = true;
        };
        model.Changed += Render;
        Closed += (_, _) => model.Changed -= Render;
        Loaded += (_, _) => typed.Focus();
        Render();
    }

    /// <summary>Works out the dry run, shows the window and runs the act when the person accepts it. An act that is not possible throws before a window opens.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="model">The act.</param>
    /// <returns>True when the act was done.</returns>
    public static async Task<bool> AskAsync(Window owner, DangerousActModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        await model.PlanAsync();
        DangerousActWindow window = new(model) { Owner = owner };
        window.ShowDialog();
        return model.Done;
    }

    /// <inheritdoc/>
    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnClosing(e);
        if (model.Running) e.Cancel = true;   // the act cannot be stopped halfway, and its end must be seen
        else stop.Cancel();                   // a backup that is being made ends with the window
    }

    private static TextBlock Head(string text) => new() { Text = text, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 4) };

    private static TextBlock Line(string name)
    {
        TextBlock line = new() { TextWrapping = TextWrapping.Wrap };
        AutomationProperties.SetName(line, name);
        return line;
    }

    private static TextBox Box(string name, string id)
    {
        TextBox box = new() { Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(4) };
        AutomationProperties.SetName(box, name);
        AutomationProperties.SetAutomationId(box, id);
        return box;
    }

    private static Button Make(string text)
    {
        Button button = new() { Content = text, Padding = new Thickness(14, 4, 14, 4) };
        AutomationProperties.SetName(button, text);
        return button;
    }

    private void Render()
    {
        if (model.Plan is { } plan && !ReferenceEquals(plan, shown))
        {
            shown = plan;
            Title = plan.Title;
            AutomationProperties.SetName(this, plan.Title);
            impact.Children.Clear();
            foreach (string line in plan.Impact) impact.Children.Add(new TextBlock { Text = "• " + line, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 2) });
            if (plan.Impact.Count == 0) impact.Children.Add(new TextBlock { Text = "No impact was listed." });
            instruction.Text = "Type exactly: " + plan.Acceptance;
        }

        if (typed.Text != model.Typed) typed.Text = model.Typed;   // a plan that changed must be accepted again
        if (shown is { } now)
        {
            string age = model.Backup.Age;
            advice.Text = now.BackupSuggestion + (age.Length == 0 ? string.Empty : $" {char.ToUpperInvariant(age[0])}{age[1..]}.");
        }

        auto.Text = model.Backup.AutoLine ?? string.Empty;
        auto.Visibility = model.Backup.AutoLine is null ? Visibility.Collapsed : Visibility.Visible;
        backUp.Visibility = model.Backup.Folder is null ? Visibility.Collapsed : Visibility.Visible;
        backUp.ToolTip = model.Backup.Folder is { } folder ? "Into " + folder : null;
        backUp.IsEnabled = model.CanBackUp;
        typed.IsEnabled = reason.IsEnabled = !model.Busy;
        cancel.IsEnabled = !model.Running;
        doIt.IsEnabled = model.CanRun;
        missing.Text = model.Busy || model.Done ? string.Empty : model.Missing ?? string.Empty;
        status.Text = model.Status;
    }
}
