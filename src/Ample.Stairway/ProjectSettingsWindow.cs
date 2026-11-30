using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using Ample.Storage.Projects;

namespace Ample.Stairway;

/// <summary>M2: what the project settings window asks (text as typed).</summary>
/// <param name="BudgetGb">The AMPLE Redux budget in GiB.</param>
/// <param name="FullDetailDays">Days of full detail.</param>
/// <param name="ThinnedDays">Days until the history is thinned.</param>
/// <param name="ArchivedLeafDays">Days after which archived lines are removed automatically; empty is "only on request".</param>
/// <param name="DefaultEngine">The default engine or plugin id; empty clears it.</param>
public sealed record ProjectSettingsForm(string BudgetGb, string FullDetailDays, string ThinnedDays, string ArchivedLeafDays, string DefaultEngine);

/// <summary>M2: the rules of the project settings (no window): the same limits as the server (<c>POST /api/project/settings</c>).</summary>
public static class ProjectSettingsRules
{
    private const double Gib = 1024d * 1024 * 1024;

    /// <summary>Writes the settings as the form shows them.</summary>
    /// <param name="settings">The settings.</param>
    /// <returns>The form.</returns>
    public static ProjectSettingsForm ToForm(ProjectSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new ProjectSettingsForm(
            (settings.BlackBox.BudgetBytes / Gib).ToString("0.##", CultureInfo.InvariantCulture),
            settings.BlackBox.FullDetailDays.ToString(CultureInfo.InvariantCulture),
            settings.BlackBox.ThinnedDays.ToString(CultureInfo.InvariantCulture),
            settings.Cleanup.ArchivedLeafDays?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            settings.DefaultEngine ?? string.Empty);
    }

    /// <summary>Reads the form into the settings; everything the form does not ask (Faer routes, mounts, assistant, capabilities ...) stays as it was.</summary>
    /// <param name="old">The settings now.</param>
    /// <param name="form">What was typed.</param>
    /// <returns>The new settings, or null and what is wrong.</returns>
    public static (ProjectSettings? Settings, string? Error) Apply(ProjectSettings old, ProjectSettingsForm form)
    {
        ArgumentNullException.ThrowIfNull(old);
        ArgumentNullException.ThrowIfNull(form);
        if (!double.TryParse(form.BudgetGb.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double gb) || double.IsNaN(gb) || gb > 100_000)
            return (null, "The AMPLE Redux budget is a number of GB.");
        long bytes = (long)(gb * Gib);
        if (bytes < 1024 * 1024) return (null, "The AMPLE Redux budget must be at least 1 MiB (0.001 GB).");
        if (!int.TryParse(form.FullDetailDays, NumberStyles.None, CultureInfo.InvariantCulture, out int full) || full < 1 || full > 36_500)
            return (null, "Full detail is a number of days, at least 1.");
        if (!int.TryParse(form.ThinnedDays, NumberStyles.None, CultureInfo.InvariantCulture, out int thinned) || thinned > 36_500) return (null, "The thinned period is a number of days.");
        if (thinned < full) return (null, "The thinned period must be at least as long as the full detail period.");
        int? leaf = null;
        if (form.ArchivedLeafDays.Trim().Length > 0)
        {
            if (!int.TryParse(form.ArchivedLeafDays.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int days) || days < 1 || days > 36_500)
                return (null, "The age of archived lines is a number of days, at least 1, or empty.");
            leaf = days;
        }

        string engine = form.DefaultEngine.Trim();
        if (engine.Length > 100 || engine.Any(c => !(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' or ':' or '/'))) return (null, "That is not an engine or plugin id.");
        return (old with { BlackBox = new BlackBoxSettings(bytes, full, thinned), Cleanup = new CleanupSettings(leaf), DefaultEngine = engine.Length == 0 ? null : engine }, null);
    }
}

/// <summary>
/// M2: Project &gt; Project settings: the AMPLE Redux budget and retention, the automatic clean-up
/// and the default engine. Saved through the project's command path, like the server does.
/// </summary>
public sealed class ProjectSettingsWindow : Window
{
    private readonly StudioSession session;
    private readonly TextBox budget = new() { MinWidth = 120 };
    private readonly TextBox full = new() { MinWidth = 120 };
    private readonly TextBox thinned = new() { MinWidth = 120 };
    private readonly TextBox leaf = new() { MinWidth = 120 };
    private readonly TextBox engine = new() { MinWidth = 200 };
    private readonly TextBlock problem = new() { Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap, MaxWidth = 460 };
    private ProjectSettings? current;

    internal ProjectSettingsWindow(StudioSession session)
    {
        this.session = session;
        Title = "Project settings";
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        problem.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        FontSize = 12;
        StackPanel root = new() { Margin = new Thickness(16) };
        Row(root, "AMPLE Redux budget (GB)", budget);
        Row(root, "Full detail (days)", full);
        Row(root, "Thinned until (days)", thinned);
        Row(root, "Remove archived lines after (days, empty: only on request)", leaf);
        Row(root, "Default engine or plugin (empty: none)", engine);
        root.Children.Add(problem);
        StackPanel buttons = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        Button save = new() { Content = "Save", Padding = new Thickness(14, 4, 14, 4), IsDefault = true };
        Button cancel = new() { Content = "Cancel", Padding = new Thickness(14, 4, 14, 4), Margin = new Thickness(8, 0, 0, 0), IsCancel = true };
        save.Click += async (_, _) => await SaveAsync();
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        root.Children.Add(buttons);
        Content = root;
        Loaded += async (_, _) => await LoadAsync();
    }

    private static void Row(StackPanel root, string label, TextBox box)
    {
        DockPanel row = new() { Margin = new Thickness(0, 4, 0, 4) };
        box.Width = 200;
        DockPanel.SetDock(box, Dock.Right);
        row.Children.Add(box);
        row.Children.Add(new TextBlock { Text = label, Width = 330, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        System.Windows.Automation.AutomationProperties.SetName(box, label);
        root.Children.Add(row);
    }

    internal void Show(ProjectSettings settings)
    {
        current = settings;
        ProjectSettingsForm form = ProjectSettingsRules.ToForm(settings);
        budget.Text = form.BudgetGb;
        full.Text = form.FullDetailDays;
        thinned.Text = form.ThinnedDays;
        leaf.Text = form.ArchivedLeafDays;
        engine.Text = form.DefaultEngine;
    }

    private async Task LoadAsync()
    {
        try { Show(await session.ReadProjectSettingsAsync()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException
                or Ample.Core.Abstractions.AmpleException) { problem.Text = "The settings could not be read: " + ex.Message; }
    }

    private async Task SaveAsync()
    {
        if (current is null) return;
        (ProjectSettings? next, string? error) = ProjectSettingsRules.Apply(current, new ProjectSettingsForm(budget.Text, full.Text, thinned.Text, leaf.Text, engine.Text));
        if (next is null) { problem.Text = error ?? "That cannot be saved."; return; }
        try
        {
            await session.SaveProjectSettingsAsync(next, current);
            DialogResult = true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or Ample.Core.Abstractions.AmpleException)
        {
            problem.Text = "Could not save: " + ex.Message;
        }
    }
}
