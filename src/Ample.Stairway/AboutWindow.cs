using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Ample.Stairway;

/// <summary>
/// What the About dialog shows (the web's About, web/app/about.js): the version, when this Studio was built and started, the runtime, the system and the
/// language spec. Pure, so it is tested without a window; the text of Copy details is made from the same rows.
/// </summary>
public static class AboutInfo
{
    /// <summary>The person who made AMPLE and where to find her (the web's AUTHOR).</summary>
    public const string Author = "Tinne", AuthorSite = "https://www.youtube.com/@EuphoriaRises", AuthorLabel = "@EuphoriaRises";

    /// <summary>The project page (the web's PROJECT).</summary>
    public const string ProjectSite = "https://github.com/ample-koda/ample", ProjectLabel = "github.com/ample-koda/ample";

    /// <summary>The rows of the dialog, in the order the web shows them.</summary>
    /// <param name="specVersion">The language spec of the open session, or null when none is open.</param>
    /// <returns>The label and the value of every row.</returns>
    public static IReadOnlyList<(string Label, string Value)> Rows(string? specVersion) => Rows(specVersion, Product.Version, Product.AmpleVersion);

    /// <summary>The rows of the dialog for given versions (the two lines run apart: Stairway's own, and the AMPLE version of the installer that carries it).</summary>
    /// <param name="specVersion">The language spec of the open session, or null when none is open.</param>
    /// <param name="stairwayVersion">The version of Stairway.</param>
    /// <param name="ampleVersion">The version of AMPLE this build belongs to.</param>
    /// <returns>The label and the value of every row.</returns>
    public static IReadOnlyList<(string Label, string Value)> Rows(string? specVersion, string stairwayVersion, string ampleVersion)
    {
        Assembly studio = typeof(AboutInfo).Assembly;
        string dll = studio.Location;
        DateTime? built = !string.IsNullOrEmpty(dll) && File.Exists(dll) ? File.GetLastWriteTime(dll) : null;
        DateTime? started = null;
        try
        {
            using Process self = Process.GetCurrentProcess();
            started = self.StartTime;
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or System.ComponentModel.Win32Exception)
        {
            // the start time cannot be read: the row says so
        }

        return
        [
            ("Version", $"{Product.Name} {stairwayVersion} (AMPLE {ampleVersion})"),   // Stairway has its own version line (plan/native-studio-experimental.md)
            ("Built", When(built)),
            ("Studio started", When(started)),
            ("Runtime", RuntimeInformation.FrameworkDescription),
            ("System", RuntimeInformation.OSDescription),
            ("Language spec", string.IsNullOrEmpty(specVersion) ? "no project open" : specVersion),
            ("This Studio", "native (Windows)"),
        ];
    }

    /// <summary>The text Copy details puts on the clipboard (handy in a bug report).</summary>
    /// <param name="rows">The rows.</param>
    /// <returns>One line per row.</returns>
    public static string CopyText(IReadOnlyList<(string Label, string Value)> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return string.Join(Environment.NewLine, rows.Select(r => $"{r.Label}: {r.Value}"));
    }

    private static string When(DateTime? at) => at is { } t ? t.ToString("d MMM yyyy, HH:mm", CultureInfo.CurrentCulture) : "unknown";
}

/// <summary>The About dialog (the web's About, in the Neon look): the AMPLE logo, the tagline, the facts, who made it, Copy details and Close.</summary>
public sealed class AboutWindow : Window
{
    private static readonly Brush Back = Frozen(Color.FromRgb(0x1A, 0x10, 0x30));
    private static readonly Brush Line = Frozen(Color.FromRgb(0x3D, 0x28, 0x67));
    private static readonly Brush Text = Frozen(Color.FromRgb(0xF4, 0xEC, 0xFF));
    private static readonly Brush Muted = Frozen(Color.FromRgb(0xAB, 0x9D, 0xCF));
    private static readonly Brush LinkBrush = Frozen(Color.FromRgb(0x2D, 0xE2, 0xFF));

    /// <summary>Initializes a new instance of the <see cref="AboutWindow"/> class.</summary>
    /// <param name="specVersion">The language spec of the open session, or null.</param>
    public AboutWindow(string? specVersion)
    {
        Title = "About " + Product.Title;
        Width = 520;
        SizeToContent = SizeToContent.Height;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Back;
        IReadOnlyList<(string Label, string Value)> rows = AboutInfo.Rows(specVersion);

        StackPanel root = new() { Margin = new Thickness(28, 22, 28, 22) };
        root.Children.Add(Logo());
        root.Children.Add(new TextBlock
        {
            Text = "ASSISTED MUSIC PROGRAMMING LANGUAGE EXPERIENCE",
            Foreground = Muted,
            FontSize = 12,
            HorizontalAlignment = HorizontalAlignment.Center,
            TextAlignment = TextAlignment.Center,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 16),
        });
        root.Children.Add(Facts(rows));
        root.Children.Add(Author());
        root.Children.Add(Centered(Hyperlinked(AboutInfo.ProjectLabel, AboutInfo.ProjectSite)));

        Button copy = new() { Content = "Copy details", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        copy.Click += (_, _) =>
        {
            try
            {
                Clipboard.SetText(AboutInfo.CopyText(rows));
                copy.Content = "Copied";
            }
            catch (System.Runtime.InteropServices.ExternalException)
            {
                copy.Content = "Could not copy";
            }
        };
        Button close = new() { Content = "Close", Padding = new Thickness(12, 4, 12, 4), IsDefault = true, IsCancel = true };
        close.Click += (_, _) => Close();
        StackPanel actions = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 16, 0, 0) };
        actions.Children.Add(copy);
        actions.Children.Add(close);
        root.Children.Add(actions);
        System.Windows.Automation.AutomationProperties.SetName(copy, "Copy details");
        System.Windows.Automation.AutomationProperties.SetName(close, "Close");
        Content = root;
    }

    private static UIElement Logo()
    {
        LinearGradientBrush neon = new(Color.FromRgb(0x2D, 0xE2, 0xFF), Color.FromRgb(0xFF, 0x4F, 0xB8), 0);
        neon.Freeze();
        return new TextBlock
        {
            Text = "AMPLE",
            FontSize = 54,
            FontWeight = FontWeights.Black,
            Foreground = neon,
            HorizontalAlignment = HorizontalAlignment.Center,
            Effect = new DropShadowEffect { Color = Color.FromRgb(0xFF, 0x4F, 0xB8), BlurRadius = 22, ShadowDepth = 0, Opacity = 0.7 },
        };
    }

    private static Border Facts(IReadOnlyList<(string Label, string Value)> rows)
    {
        Grid grid = new();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int i = 0; i < rows.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock label = new() { Text = rows[i].Label, Foreground = Muted, Margin = new Thickness(0, 3, 8, 3) };
            TextBlock value = new() { Text = rows[i].Value, Foreground = Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 3) };
            Grid.SetRow(label, i);
            Grid.SetRow(value, i);
            Grid.SetColumn(value, 1);
            grid.Children.Add(label);
            grid.Children.Add(value);
        }

        return new Border
        {
            BorderBrush = Line,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(16, 10, 16, 10),
            Child = grid,
        };
    }

    private static UIElement Author()
    {
        TextBlock made = new() { Foreground = Muted, Margin = new Thickness(0, 16, 0, 6), HorizontalAlignment = HorizontalAlignment.Center };
        made.Inlines.Add(new Run("Made by "));
        made.Inlines.Add(new Bold(new Run(AboutInfo.Author)) { Foreground = Text });
        made.Inlines.Add(new Run(" ("));
        made.Inlines.Add(Link(AboutInfo.AuthorLabel, AboutInfo.AuthorSite));
        made.Inlines.Add(new Run(") and the AMPLE contributors"));
        return made;
    }

    private static TextBlock Hyperlinked(string label, string url)
    {
        TextBlock block = new();
        block.Inlines.Add(Link(label, url));
        return block;
    }

    private static UIElement Centered(TextBlock block)
    {
        block.HorizontalAlignment = HorizontalAlignment.Center;
        return block;
    }

    private static Hyperlink Link(string label, string url)
    {
        Hyperlink link = new(new Run(label)) { Foreground = LinkBrush };
        link.Click += (_, _) => Open(url);
        return link;
    }

    // only the two fixed addresses of this file are ever opened
    private static void Open(string url)
    {
        if (url is not (AboutInfo.AuthorSite or AboutInfo.ProjectSite)) return;
        try
        {
            // security-ok: UseShellExecute opens one of the two https addresses written in this file, never text from a project
            using Process? started = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // no browser: nothing to do
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}
