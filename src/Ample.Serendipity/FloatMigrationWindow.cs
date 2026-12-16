using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Ample.Audio.Engine;

namespace Ample.Serendipity;

/// <summary>
/// What the migration to ample 3 dialog shows (plan/float-ample4): one line per block type of the song with what ample 3 does with it, and the difference between the
/// render of the old song and the render of the migrated one as peak and RMS. Pure, so it is tested without a window.
/// </summary>
public static class FloatMigrationInfo
{
    /// <summary>The lines of the table, one per block type.</summary>
    /// <param name="blockTypes">The type of every block of the song.</param>
    /// <returns>The type, the count and the verdict of every row.</returns>
    public static IReadOnlyList<(string Type, string Count, string Verdict)> Rows(IEnumerable<string> blockTypes) =>
    [
        .. FloatMigrationReport.Table(blockTypes).Select(r => (r.Type, r.Count.ToString(CultureInfo.InvariantCulture), r.MakesFloat ? "float" : "16 bit: " + r.Reason)),
    ];

    /// <summary>The text of the A/B difference line.</summary>
    /// <param name="difference">The difference, or null when no render was compared.</param>
    /// <returns>Peak and RMS in dBFS, or "No comparison".</returns>
    public static string DifferenceText(FloatMigrationReport.Difference? difference) =>
        difference is null
            ? "No comparison"
            : $"Peak {Db(difference.PeakDb)} dBFS, RMS {Db(difference.RmsDb)} dBFS over {difference.Frames.ToString(CultureInfo.InvariantCulture)} frames";

    private static string Db(double value) => double.IsNegativeInfinity(value) ? "-inf" : value.ToString("0.0", CultureInfo.InvariantCulture);
}

/// <summary>The migration to ample 3 dialog: the table of <see cref="FloatMigrationReport.Table"/> and the A/B difference of the old and the new render.</summary>
public sealed class FloatMigrationWindow : Window
{
    private static readonly Brush Back = Frozen(Color.FromRgb(0x1A, 0x10, 0x30));
    private static readonly Brush Text = Frozen(Color.FromRgb(0xF4, 0xEC, 0xFF));
    private static readonly Brush Muted = Frozen(Color.FromRgb(0xAB, 0x9D, 0xCF));

    /// <summary>Initializes a new instance of the <see cref="FloatMigrationWindow"/> class.</summary>
    /// <param name="blockTypes">The type of every block of the song.</param>
    /// <param name="oldWav">The render of the song before the migration, or null.</param>
    /// <param name="newWav">The render of the migrated song, or null.</param>
    public FloatMigrationWindow(IEnumerable<string> blockTypes, byte[]? oldWav, byte[]? newWav)
    {
        ArgumentNullException.ThrowIfNull(blockTypes);
        Title = "Migrate to ample 3";
        Width = 560;
        MinHeight = 240;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Back;
        StackPanel root = new() { Margin = new Thickness(20) };
        Grid table = new();
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(60) });
        table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        int row = 0;
        foreach ((string type, string count, string verdict) in FloatMigrationInfo.Rows(blockTypes))
        {
            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            AddCell(table, row, 0, type, Text);
            AddCell(table, row, 1, count, Muted);
            AddCell(table, row, 2, verdict, verdict == "float" ? Text : Muted);
            row++;
        }

        root.Children.Add(new ScrollViewer { Content = table, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto });
        FloatMigrationReport.Difference? difference = oldWav is not null && newWav is not null ? FloatMigrationReport.CompareWav(oldWav, newWav) : null;
        root.Children.Add(new TextBlock
        {
            Text = FloatMigrationInfo.DifferenceText(difference),
            Foreground = Text,
            Margin = new Thickness(0, 14, 0, 0),
            TextWrapping = TextWrapping.Wrap,
        });
        Button close = new()
        {
            Content = "Close",
            Padding = new Thickness(12, 4, 12, 4),
            IsDefault = true,
            IsCancel = true,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 14, 0, 0),
        };
        close.Click += (_, _) => Close();
        System.Windows.Automation.AutomationProperties.SetName(close, "Close");
        root.Children.Add(close);
        Content = root;
    }

    private static void AddCell(Grid grid, int row, int column, string text, Brush brush)
    {
        TextBlock cell = new() { Text = text, Foreground = brush, Padding = new Thickness(0, 2, 8, 2), TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    private static Brush Frozen(Color color)
    {
        SolidColorBrush brush = new(color);
        brush.Freeze();
        return brush;
    }
}
