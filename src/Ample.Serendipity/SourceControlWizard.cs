using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>
/// The wizard that turns source control on for a project, in the steps of Visual Studio's "Create a Git repository": what it is, this project, preferences,
/// summary. Every way to close it while it works (Cancel, Esc, the X) stops the work first; then source control is off.
/// </summary>
public sealed class SourceControlWizard : Window
{
    private static readonly string[] Titles = ["What it does", "This project", "Preferences", "Summary"];

    private readonly SourceControlWizardModel model;
    private readonly StackPanel steps = new() { Width = 130, Margin = new Thickness(0, 0, 18, 0) };
    private readonly StackPanel body = new();
    private readonly TextBlock heading = Line(string.Empty, 16);
    private readonly TextBlock status = Line(string.Empty);
    private readonly ProgressBar bar = new() { Height = 4, IsIndeterminate = true, Margin = new Thickness(0, 6, 0, 0) };
    private readonly Button back, next, turnOn, cancel;
    private SourceControlStep? shown;
    private ISourceControlProvider? shownFor;
    private SourceControlPreferencesPanel? preferences;
    private bool closeAfter;

    internal SourceControlWizard(SourceControlWizardModel model)
    {
        this.model = model;
        Title = "Turn on source control";
        Width = 720;
        Height = 600;
        MinWidth = 520;
        MinHeight = 380;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResize;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(this, Title);
        back = Make("Back", (_, _) => Go(model.Back));
        next = Make("Next", async (_, _) => await GoAsync(model.NextAsync));
        turnOn = Make("Turn on", async (_, _) => await GoAsync(model.TurnOnAsync));
        cancel = Make("Cancel", (_, _) => Close());
        cancel.IsCancel = true;

        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        foreach (Button button in new[] { back, next, turnOn, cancel }) buttons.Children.Add(button);
        AutomationProperties.SetName(status, "Wizard status");
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        AutomationProperties.SetName(bar, "Busy");
        StackPanel bottom = new();
        bottom.Children.Add(bar);
        bottom.Children.Add(status);
        bottom.Children.Add(buttons);
        DockPanel all = new() { Margin = new Thickness(18) };
        DockPanel.SetDock(bottom, Dock.Bottom);
        DockPanel.SetDock(steps, Dock.Left);
        DockPanel.SetDock(heading, Dock.Top);
        heading.FontWeight = FontWeights.SemiBold;
        all.Children.Add(bottom);
        all.Children.Add(steps);
        all.Children.Add(heading);
        all.Children.Add(new ScrollViewer { Content = body, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = all;
        model.Changed += OnChanged;
        Closing += (_, e) =>
        {
            if (!model.Busy) return;
            e.Cancel = true;   // the work stops first; the window closes when it did
            closeAfter = true;
            model.Cancel();
        };
        Closed += (_, _) => model.Changed -= OnChanged;
        Render();
    }

    /// <summary>Shows the wizard.</summary>
    /// <param name="owner">The window it belongs to.</param>
    /// <param name="model">The wizard.</param>
    /// <returns>True when source control was turned on.</returns>
    internal static Task<bool> AskAsync(Window owner, SourceControlWizardModel model)
    {
        SourceControlWizard wizard = new(model) { Owner = owner };
        wizard.ShowDialog();
        return Task.FromResult(model.Done);
    }

    // the reports of the work come from any thread
    private void OnChanged()
    {
        if (Dispatcher.CheckAccess()) Render();
        else Dispatcher.BeginInvoke(Render);
    }

    private void Go(Action act)
    {
        Take();
        act();
    }

    private async Task GoAsync(Func<Task> act)
    {
        Take();
        await act();
        if (model.Done || closeAfter) Close();
    }

    // what is in the fields goes into the model before a step ends, also a value that is still being typed
    private void Take()
    {
        if (preferences is not null) model.Preferences = preferences.Read();
    }

    private void Render()
    {
        back.IsEnabled = !model.Busy && model.Step != SourceControlStep.System;
        next.IsEnabled = !model.Busy;
        turnOn.IsEnabled = !model.Busy && !model.Done;
        bool last = model.Step == SourceControlStep.Summary;
        next.Visibility = last ? Visibility.Collapsed : Visibility.Visible;
        turnOn.Visibility = last ? Visibility.Visible : Visibility.Collapsed;
        next.IsDefault = !last;
        turnOn.IsDefault = last;
        body.IsEnabled = !model.Busy;
        bar.Visibility = model.Busy ? Visibility.Visible : Visibility.Hidden;
        status.Text = model.Progress ?? model.Problem ?? string.Empty;
        status.SetResourceReference(TextBlock.ForegroundProperty, model.Busy ? "Text" : "Error");
        if (shown == model.Step && ReferenceEquals(shownFor, model.Provider)) return;   // the fields keep the keyboard while only the status changes
        (shown, shownFor) = (model.Step, model.Provider);
        Steps();
        heading.Text = Titles[(int)model.Step];
        body.Children.Clear();
        preferences = null;
        switch (model.Step)
        {
            case SourceControlStep.System: ShowSystem(); break;
            case SourceControlStep.Project: ShowProject(); break;
            case SourceControlStep.Preferences:
                preferences = new SourceControlPreferencesPanel(model.Preferences);
                body.Children.Add(preferences);
                break;
            default:
                foreach (string line in model.Summary()) body.Children.Add(Bullet(line));
                break;
        }
    }

    private void Steps()
    {
        steps.Children.Clear();
        for (int i = 0; i < Titles.Length; i++)
        {
            bool here = i == (int)model.Step;
            TextBlock line = Line($"{i + 1}. {Titles[i]}");
            line.FontWeight = here ? FontWeights.SemiBold : FontWeights.Normal;
            line.Opacity = here ? 1 : 0.7;
            if (here) AutomationProperties.SetName(line, $"Step {i + 1} of {Titles.Length}: {Titles[i]}");
            steps.Children.Add(line);
        }
    }

    private void ShowSystem()
    {
        body.Children.Add(Line("Source control keeps the versions of your songs. A checkpoint is a version you can always go back to, compare with, or start a branch from: "
            + "a second version of the project to try things in, while the first one stays as it was."));
        body.Children.Add(Line("It is off until you turn it on, for each project apart. Undo and AMPLE Redux work with and without it. Nothing changes before the last step."));
        if (model.Systems.Count == 1)
        {
            body.Children.Add(Bold("System: " + model.Provider.Name));
            body.Children.Add(Line(model.Provider.Description));
            return;
        }

        body.Children.Add(Bold("System"));
        foreach (ISourceControlProvider system in model.Systems)
        {
            RadioButton choice = new() { Content = system.Name, IsChecked = ReferenceEquals(system, model.Provider), Margin = new Thickness(0, 6, 0, 0), GroupName = "system" };
            choice.SetResourceReference(ForegroundProperty, "Text");
            AutomationProperties.SetName(choice, system.Name);
            choice.Checked += (_, _) => model.Provider = system;
            body.Children.Add(choice);
            TextBlock about = Line(system.Description);
            about.Margin = new Thickness(20, 2, 0, 0);
            body.Children.Add(about);
        }
    }

    private void ShowProject()
    {
        if (model.Planned is not { } plan) return;
        body.Children.Add(Line("Folder: " + UserFolderText.Shown(model.Root)));
        body.Children.Add(Line(model.AboutHistory()));
        if (!plan.HasHistory)
        {
            body.Children.Add(Bold("Name of the first checkpoint"));
            TextBox name = new() { Text = model.FirstCheckpoint, Padding = new Thickness(4), Margin = new Thickness(0, 4, 0, 0) };
            AutomationProperties.SetName(name, "Name of the first checkpoint");
            name.TextChanged += (_, _) => model.FirstCheckpoint = name.Text;
            body.Children.Add(name);
        }

        body.Children.Add(Bold($"Kept ({plan.Files.Count})"));
        ListBox files = new() { MaxHeight = 110, ItemsSource = plan.Files, Margin = new Thickness(0, 4, 0, 0) };
        files.SetResourceReference(BackgroundProperty, "Chrome");
        files.SetResourceReference(ForegroundProperty, "Text");
        AutomationProperties.SetName(files, "Files that are kept");
        body.Children.Add(files);
        body.Children.Add(Bold("Not kept"));
        foreach (string line in plan.NotKept) body.Children.Add(Bullet(line));
    }

    private static Button Make(string text, RoutedEventHandler click)
    {
        Button button = new() { Content = text, Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(button, text);
        button.Click += click;
        return button;
    }

    // a point of a list: what does not fit on one line goes on under the text, not under the dot
    private static DockPanel Bullet(string text)
    {
        TextBlock dot = Line("•");
        dot.Width = 10;
        DockPanel.SetDock(dot, Dock.Left);
        DockPanel point = new();
        point.Children.Add(dot);
        point.Children.Add(Line(text));
        return point;
    }

    private static TextBlock Bold(string text)
    {
        TextBlock line = Line(text);
        line.FontWeight = FontWeights.SemiBold;
        line.Margin = new Thickness(0, 12, 0, 0);
        return line;
    }

    private static TextBlock Line(string text, double size = 12) => new() { Text = text, TextWrapping = TextWrapping.Wrap, FontSize = size, Margin = new Thickness(0, 4, 0, 4) };
}

/// <summary>The fields of <see cref="SourceControlPreferences"/>, in the wizard and in the project settings.</summary>
public sealed class SourceControlPreferencesPanel : StackPanel
{
    private readonly CheckBox saveAll, newProjects;
    private readonly TextBox folder;

    internal SourceControlPreferencesPanel(SourceControlPreferences now)
    {
        saveAll = Check("Make a checkpoint on Save all", now.CheckpointOnSaveAll);
        newProjects = Check("Also turn source control on for projects I make from now on", now.NewProjects);
        folder = new TextBox { Text = UserFolderText.Shown(now.BackupFolder), Padding = new Thickness(4) };
        AutomationProperties.SetName(folder, "Backup folder");
        Button browse = new() { Content = "Browse…", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(8, 0, 0, 0) };
        AutomationProperties.SetName(browse, "Browse for the backup folder");
        browse.Click += (_, _) =>
        {
            Microsoft.Win32.OpenFolderDialog dialog = new() { Title = "Choose the folder that holds the backups" };
            if (dialog.ShowDialog(Window.GetWindow(this)) == true) folder.Text = UserFolderText.Shown(dialog.FolderName);
        };
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(browse, Dock.Right);
        row.Children.Add(browse);
        row.Children.Add(folder);
        Children.Add(saveAll);
        Children.Add(new TextBlock { Text = "Backup folder (may stay empty; a backup also keeps the samples)", Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap });
        Children.Add(row);
        Children.Add(newProjects);
    }

    /// <summary>Gets what the fields say now.</summary>
    /// <returns>The preferences.</returns>
    internal SourceControlPreferences Read() => new(saveAll.IsChecked == true, string.IsNullOrWhiteSpace(folder.Text) ? null : UserFolderText.Real(folder.Text), newProjects.IsChecked == true);

    private static CheckBox Check(string text, bool on)
    {
        CheckBox box = new() { Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap }, IsChecked = on, Margin = new Thickness(0, 10, 0, 0) };
        box.SetResourceReference(Control.ForegroundProperty, "Text");
        AutomationProperties.SetName(box, text);
        return box;
    }
}
