using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>
/// M10: the analysis of the master of the last build (tempo, key, loudness, spectrum, pitch, melody): choose an
/// analyser, run it, read the result. Results are kept next to the project and reused for the same audio.
/// </summary>
public sealed class AnalysisWindow : Window
{
    private readonly ComboBox kinds = new() { MinWidth = 160, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock about = new() { Margin = new Thickness(12, 6, 12, 0), TextWrapping = TextWrapping.Wrap, Opacity = 0.8 };
    private readonly TextBox result = new() { IsReadOnly = true, FontFamily = new FontFamily("Consolas"), TextWrapping = TextWrapping.NoWrap,
        HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(12) };
    private readonly Func<string, Task<(string Json, bool FromCache)>> run;
    private readonly TextBlock status = new() { Margin = new Thickness(12, 0, 12, 8) };

    internal AnalysisWindow(Func<string, Task<(string Json, bool FromCache)>> run)
    {
        this.run = run;
        Title = "Analyse the master";
        Width = 640;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        result.SetResourceReference(BackgroundProperty, "Back");
        result.SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        foreach ((string id, _) in StudioSession.Analysers) kinds.Items.Add(id);
        kinds.SelectedIndex = 0;
        kinds.SelectionChanged += (_, _) => ShowAbout();
        Button go = new() { Content = "Analyse", Padding = new Thickness(14, 3, 14, 3), IsDefault = true };
        go.Click += async (_, _) => await AnalyseAsync();
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 0) };
        bar.Children.Add(kinds);
        bar.Children.Add(go);
        DockPanel root = new();
        DockPanel.SetDock(bar, Dock.Top);
        DockPanel.SetDock(about, Dock.Top);
        DockPanel.SetDock(status, Dock.Bottom);
        root.Children.Add(bar);
        root.Children.Add(about);
        root.Children.Add(status);
        root.Children.Add(result);
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(kinds, "Analyser");
        System.Windows.Automation.AutomationProperties.SetName(result, "Result");
        ShowAbout();
    }

    private void ShowAbout() => about.Text = StudioSession.Analysers.FirstOrDefault(a => a.Id == (string?)kinds.SelectedItem).Description ?? string.Empty;

    /// <summary>Writes a JSON result on several lines (the text itself when it is not JSON).</summary>
    /// <param name="json">The result.</param>
    /// <returns>The readable text.</returns>
    public static string Pretty(string json)
    {
        try
        {
            using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(json);
            return System.Text.Json.JsonSerializer.Serialize(doc.RootElement, new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
        }
        catch (System.Text.Json.JsonException)
        {
            return json;
        }
    }

    internal void Show(string json, bool fromCache)
    {
        result.Text = Pretty(json);
        status.Text = fromCache ? "From the stored result of this audio." : "Computed now and stored next to the project.";
    }

    internal async Task AnalyseAsync(string? kind = null)
    {
        if (kind is not null) kinds.SelectedItem = kind;
        status.Text = "Analysing...";
        result.Text = string.Empty;
        try
        {
            (string json, bool fromCache) = await run((string)kinds.SelectedItem);
            Show(json, fromCache);
        }
        catch (Ample.Core.Abstractions.AmpleException ex)
        {
            status.Text = ex.Message;
        }
    }
}
