using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Ample.Stairway;

/// <summary>How a check of the Doctor ended.</summary>
public enum DoctorState
{
    /// <summary>Fine.</summary>
    Ok,

    /// <summary>Works, but something is worth knowing.</summary>
    Warn,

    /// <summary>Missing or broken.</summary>
    Missing,
}

/// <summary>One line of the Doctor: what was looked at, how it is, and what to do about it.</summary>
/// <param name="Name">What was checked.</param>
/// <param name="State">The state.</param>
/// <param name="Detail">What was found.</param>
/// <param name="Hint">What to do when it is not fine (empty when fine).</param>
public sealed record DoctorCheck(string Name, DoctorState State, string Detail, string Hint);

/// <summary>M9: the checks of the Doctor (no window): what this machine has for the Studio, and how to get what is missing. The facts are given, so the rules are testable.</summary>
public static class DoctorChecks
{
    /// <summary>Makes the checks that need no project.</summary>
    /// <param name="engines">The MP3 engines (<see cref="ExportEngines.Statuses"/>).</param>
    /// <param name="ffmpegPath">The path of ffmpeg, or null.</param>
    /// <param name="codexFound">Whether Codex was found.</param>
    /// <param name="outputDevices">The names of the audio outputs.</param>
    /// <returns>The checks.</returns>
    public static IReadOnlyList<DoctorCheck> Machine(IReadOnlyList<EngineStatus> engines, string? ffmpegPath, bool codexFound, IReadOnlyList<string> outputDevices)
    {
        List<DoctorCheck> checks = [];
        checks.Add(outputDevices.Count > 0
            ? new DoctorCheck("Audio output", DoctorState.Ok, outputDevices.Count + " device(s); the first is " + outputDevices[0], string.Empty)
            : new DoctorCheck("Audio output", DoctorState.Missing, "no audio output device was found", "Connect or enable a sound device; building still works, playing does not."));
        checks.Add(ffmpegPath is not null
            ? new DoctorCheck("ffmpeg", DoctorState.Ok, ffmpegPath, string.Empty)
            : new DoctorCheck("ffmpeg", DoctorState.Warn, "not found on the PATH",
            "Needed for FLAC export and to read some audio formats. Install ffmpeg (for example: winget install Gyan.FFmpeg) and start the Studio again."));
        foreach (EngineStatus e in engines)
        {
            string name = "MP3 engine: " + ExportEngines.NameOf(e.Engine);
            bool anyOther = engines.Any(o => o.Engine != e.Engine && o.Available);
            checks.Add(e.Available
                ? new DoctorCheck(name, DoctorState.Ok, "available", string.Empty)
                : new DoctorCheck(name, anyOther ? DoctorState.Warn : DoctorState.Missing, e.Why,
                    e.Engine == Mp3Engine.Lame ? "Reinstall the Studio: libmp3lame.64.dll belongs next to the program." : "Another engine can be chosen in the export window."));
        }

        checks.Add(codexFound
            ? new DoctorCheck("Codex (the assistant)", DoctorState.Ok, "found", string.Empty)
            : new DoctorCheck("Codex (the assistant)", DoctorState.Warn, "not found", "The assistant panel needs Codex: install it (npm install -g @openai/codex) or set its path in the settings."));
        return checks;
    }

    /// <summary>Turns the findings of the project doctor into checks.</summary>
    /// <param name="findings">Code, severity, message and repair of each finding.</param>
    /// <returns>The checks (one "Project" line that is fine when there are none).</returns>
    public static IReadOnlyList<DoctorCheck> Project(IReadOnlyList<(string Code, string Severity, string Message, string? Repair)> findings)
    {
        if (findings.Count == 0) return [new DoctorCheck("Project", DoctorState.Ok, "no problems found", string.Empty)];
        return [.. findings.Select(f => new DoctorCheck(
            "Project " + f.Code,
            f.Severity.Equals("error", StringComparison.OrdinalIgnoreCase) ? DoctorState.Missing : DoctorState.Warn,
            f.Message,
            f.Repair ?? string.Empty))];
    }

    /// <summary>Writes the checks as text for the clipboard.</summary>
    /// <param name="checks">The checks.</param>
    /// <returns>The report.</returns>
    public static string Report(IEnumerable<DoctorCheck> checks)
    {
        StringBuilder text = new();
        foreach (DoctorCheck c in checks)
        {
            text.AppendLine($"{c.State,-7} {c.Name}: {c.Detail}");
            if (c.Hint.Length > 0) text.AppendLine("        -> " + c.Hint);
        }

        return text.ToString();
    }
}

/// <summary>M9: the Doctor window (Help &gt; Doctor): one row per check, a Check again and a Copy report.</summary>
public sealed class DoctorWindow : Window
{
    private readonly StackPanel list = new() { Margin = new Thickness(12) };
    private readonly Func<Task<IReadOnlyList<DoctorCheck>>> run;
    private IReadOnlyList<DoctorCheck> shown = [];

    internal DoctorWindow(Func<Task<IReadOnlyList<DoctorCheck>>> run)
    {
        this.run = run;
        Title = "Doctor";
        Width = 640;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        DockPanel root = new();
        StackPanel bar = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 10, 12, 0) };
        Button again = new() { Content = "Check again", Padding = new Thickness(12, 3, 12, 3), Margin = new Thickness(0, 0, 8, 0) };
        Button copy = new() { Content = "Copy report", Padding = new Thickness(12, 3, 12, 3) };
        again.Click += async (_, _) => await RefreshAsync();
        copy.Click += (_, _) =>
        {
            try { Clipboard.SetText(DoctorChecks.Report(shown)); }
            catch (System.Runtime.InteropServices.COMException) { /* the clipboard is held by another program */ }
        };
        bar.Children.Add(again);
        bar.Children.Add(copy);
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar);
        root.Children.Add(new ScrollViewer { Content = list, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        Content = root;
        System.Windows.Automation.AutomationProperties.SetName(this, "Doctor");
        Loaded += async (_, _) => await RefreshAsync();
    }

    /// <summary>Gets the number of rows shown.</summary>
    public int Rows => list.Children.Count;

    internal async Task RefreshAsync()
    {
        list.Children.Clear();
        list.Children.Add(new TextBlock { Text = "Checking...", Margin = new Thickness(0, 4, 0, 4) });
        Fill(await run());
    }

    internal void Fill(IReadOnlyList<DoctorCheck> checks)
    {
        shown = checks;
        list.Children.Clear();
        foreach (DoctorCheck c in checks) list.Children.Add(Row(c));
    }

    private static FrameworkElement Row(DoctorCheck c)
    {
        (string glyph, Color color) = c.State switch
        {
            DoctorState.Ok => ("✔", Color.FromRgb(0x5F, 0xD0, 0x7A)),
            DoctorState.Warn => ("⚠", Color.FromRgb(0xF0, 0xC8, 0x69)),
            _ => ("✖", Color.FromRgb(0xF0, 0x65, 0x4D)),
        };
        StackPanel row = new() { Margin = new Thickness(0, 0, 0, 10) };
        TextBlock head = new() { FontWeight = FontWeights.SemiBold };
        head.Inlines.Add(new System.Windows.Documents.Run(glyph + "  ") { Foreground = new SolidColorBrush(color) });
        head.Inlines.Add(new System.Windows.Documents.Run(c.Name));
        row.Children.Add(head);
        row.Children.Add(new TextBlock { Text = c.Detail, Margin = new Thickness(22, 1, 0, 0), TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
        if (c.Hint.Length > 0) row.Children.Add(new TextBlock { Text = c.Hint, Margin = new Thickness(22, 1, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = new SolidColorBrush(color) });
        System.Windows.Automation.AutomationProperties.SetName(row, c.Name + ": " + c.Detail);
        return row;
    }
}
