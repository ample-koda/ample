using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Engine.Engine;

namespace Ample.Serendipity;

/// <summary>
/// The sound check (O3): a window that lists what the engine's <see cref="SoundAnalysis"/> found in the built takes of the active song (silent, very quiet, clipping,
/// not heard, not built, values that are cut) and the level of the master. A block name is a button that shows the block on the board. Nothing is measured here.
/// </summary>
public sealed class SoundCheckWindow : Window
{
    private readonly StackPanel body = new();
    private readonly Action<string> showBlock;
    private readonly Func<string, string, string?>? applyFix;

    /// <summary>Makes the window; <see cref="ShowResult"/> fills it.</summary>
    /// <param name="song">The name of the song, for the title.</param>
    /// <param name="showBlock">Shows a block on the board.</param>
    /// <param name="applyFix">Puts a suggested fix into the song (block, fix) as one change that Undo takes back; gives null when it was put in, else why not. Null: no fix buttons.</param>
    public SoundCheckWindow(string song, Action<string> showBlock, Func<string, string, string?>? applyFix = null)
    {
        this.showBlock = showBlock;
        this.applyFix = applyFix;
        Title = "Sound check: " + song;
        // sized to what it says (Z22), within a bound: a long list scrolls
        SizeToContent = SizeToContent.WidthAndHeight;
        MinWidth = 420;
        MaxWidth = 820;
        MaxHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 12;
        System.Windows.Automation.AutomationProperties.SetName(this, "Sound check");
        Button close = new()
        {
            Content = "Close",
            IsCancel = true,
            IsDefault = true,
            Padding = new Thickness(18, 3, 18, 3),
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 10, 0, 0)
        };
        DockPanel.SetDock(close, Dock.Bottom);
        DockPanel root = new() { Margin = new Thickness(14) };
        root.Children.Add(close);
        root.Children.Add(new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = body });
        Content = root;
        Text("Looking at the built takes…", null);
    }

    /// <summary>Shows what the check found.</summary>
    /// <param name="result">The result.</param>
    public void ShowResult(SoundCheckResult result)
    {
        body.Children.Clear();
        if (!result.Ok)
        {
            Text(result.Message, null);
            return;
        }

        if (result.Master is { } master)
        {
            string lufs = master.Lufs is { } l ? l.ToString("0.0", CultureInfo.InvariantCulture) + " LUFS" : "n/a";
            Text($"Master: peak {master.PeakDbfs.ToString("0.0", CultureInfo.InvariantCulture)} dBFS, "
                + $"true peak {(double.IsFinite(master.TruePeakDb) ? master.TruePeakDb.ToString("0.0", CultureInfo.InvariantCulture) + " dBTP" : "silent")}, "
                + $"rms {master.RmsDbfs.ToString("0.0", CultureInfo.InvariantCulture)} dBFS, loudness {lufs}", null);
        }

        if (result.Findings.Count == 0) Text("Nothing to report in the built takes.", null);
        foreach (SoundFinding f in result.Findings) body.Children.Add(Row(f));
        if (result.NotBuilt > 0) Text(SoundFixes.NotBuilt(result.NotBuilt), null);
    }

    private UIElement Row(SoundFinding f)
    {
        Brush brush = new SolidColorBrush(f.Severity == "error" ? StudioTheme.Rgb(0xF4, 0x87, 0x71) : f.Severity == "warning" ? StudioTheme.Rgb(0xCC, 0xA7, 0x00) : StudioTheme.Rgb(0x75, 0xBE, 0xFF));
        DockPanel row = new() { Margin = new Thickness(0, 3, 0, 3) };
        TextBlock severity = new() { Text = f.Severity, Foreground = brush, Width = 64, VerticalAlignment = VerticalAlignment.Center };
        Button block = new() { Content = f.Block, Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(0, 0, 10, 0), ToolTip = "Show this block", VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(block, "Show block " + f.Block);
        block.IsEnabled = !f.Block.StartsWith("line ", StringComparison.Ordinal);
        block.Click += (_, _) =>
        {
            showBlock(f.Block);
            Close();
        };
        // the suggestion in plain words next to its button (Z22), never the song's own syntax
        TextBlock message = new()
        {
            Text = f.Message + (f.Fix is null ? string.Empty : "  " + SoundFixes.Plain(f.Fix)),
            TextWrapping = TextWrapping.Wrap,
            VerticalAlignment = VerticalAlignment.Center,
            MaxWidth = 460
        };
        row.Children.Add(severity);
        row.Children.Add(block);
        if (f.Fix is { } fix && applyFix is not null && !f.Block.StartsWith("line ", StringComparison.Ordinal))
        {
            Button apply = new()
            {
                Content = SoundFixes.Label(fix),
                Padding = new Thickness(8, 1, 8, 1),
                Margin = new Thickness(10, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = "Put an effect after this block (Undo takes it away again)"
            };
            System.Windows.Automation.AutomationProperties.SetName(apply, SoundFixes.Label(fix) + " after " + f.Block);
            apply.Click += (_, _) =>
            {
                string? said = applyFix(f.Block, fix);
                apply.IsEnabled = false;   // one fix per finding; the check shows the new state after the next build
                apply.Content = said is null ? "Added" : "Not added";
                if (said is not null) apply.ToolTip = said;
            };
            DockPanel.SetDock(apply, Dock.Right);
            row.Children.Add(apply);
        }

        row.Children.Add(message);
        System.Windows.Automation.AutomationProperties.SetName(row, $"{f.Severity} {f.Block}: {f.Message}");
        return row;
    }

    private void Text(string text, Brush? brush)
    {
        body.Children.Add(new TextBlock { Text = text, Foreground = brush ?? (Brush)FindResource("Text"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
    }
}
