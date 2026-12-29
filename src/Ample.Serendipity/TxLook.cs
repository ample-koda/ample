using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity;

/// <summary>The parts the .ampletx windows are made of, in the look of the web Studio's package dialog: headings, options with a line under them, tiles, a diff and a table.</summary>
internal static class TxLook
{
    /// <summary>The font of paths, song lines and hashes.</summary>
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    /// <summary>A section heading in small capitals.</summary>
    /// <param name="text">The heading.</param>
    /// <returns>The heading.</returns>
    public static TextBlock Heading(string text)
    {
        TextBlock heading = new() { Text = text.ToUpperInvariant(), FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 16, 0, 6) };
        heading.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return heading;
    }

    /// <summary>A muted line of explanation.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The line.</returns>
    public static TextBlock Hint(string text)
    {
        TextBlock hint = new() { Text = text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6), LineHeight = 17 };
        hint.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        return hint;
    }

    /// <summary>Gives a radio button or a check box a bold title with a muted line under it.</summary>
    /// <param name="button">The button.</param>
    /// <param name="title">The title.</param>
    /// <param name="text">The line under it.</param>
    /// <returns>The button.</returns>
    public static T Option<T>(T button, string title, string text)
        where T : ToggleButton
    {
        StackPanel content = new();
        content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 13 });
        TextBlock under = new() { Text = text, FontSize = 11, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 1, 0, 0) };
        under.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        content.Children.Add(under);
        button.Content = content;
        button.Margin = new Thickness(0, 3, 0, 5);
        button.VerticalContentAlignment = VerticalAlignment.Top;
        System.Windows.Automation.AutomationProperties.SetName(button, title);
        return button;
    }

    /// <summary>A tile with a label, a big value and a line under it.</summary>
    /// <param name="label">The label.</param>
    /// <param name="value">The value.</param>
    /// <param name="under">The line under it.</param>
    /// <returns>The tile.</returns>
    public static Border Tile(string label, string value, string under)
    {
        StackPanel inside = new();
        TextBlock top = new() { Text = label.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        top.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        TextBlock big = new() { Text = value, FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 0, 1), LineHeight = 26 };
        TextBlock small = new() { Text = under, FontSize = 11, TextWrapping = TextWrapping.Wrap };
        small.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        inside.Children.Add(top);
        inside.Children.Add(big);
        inside.Children.Add(small);
        Border tile = new() { Child = inside, CornerRadius = new CornerRadius(4), Padding = new Thickness(12, 8, 12, 9), Margin = new Thickness(0, 0, 8, 0) };
        tile.SetResourceReference(Border.BackgroundProperty, "Panel");
        System.Windows.Automation.AutomationProperties.SetName(tile, $"{label}: {value}");
        return tile;
    }

    /// <summary>A small coloured label (error, warning, note).</summary>
    /// <param name="severity">The severity.</param>
    /// <returns>The chip.</returns>
    public static Border Chip(string severity)
    {
        string key = severity switch { "error" => "Error", "warning" => "Warning", _ => "Accent" };
        TextBlock text = new() { Text = severity, FontSize = 10.5, FontWeight = FontWeights.SemiBold };
        text.SetResourceReference(TextBlock.ForegroundProperty, key);
        Border chip = new()
        {
            Child = text,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(7, 0, 7, 1),
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Top,
        };
        chip.SetResourceReference(Border.BorderBrushProperty, key);
        return chip;
    }

    /// <summary>One changed line of the song: its number, the old text struck through and the new text.</summary>
    /// <param name="line">The line number.</param>
    /// <param name="before">The old text.</param>
    /// <param name="after">The new text.</param>
    /// <returns>The rows.</returns>
    public static Grid Changed(string line, string before, string after)
    {
        Grid grid = new() { Margin = new Thickness(0, 2, 0, 4) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(40) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition());
        TextBlock number = new() { Text = line, FontFamily = Mono, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
        number.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
        TextBlock old = new() { Text = "- " + before, FontFamily = Mono, TextDecorations = TextDecorations.Strikethrough, TextWrapping = TextWrapping.Wrap };
        old.SetResourceReference(TextBlock.ForegroundProperty, "Error");
        TextBlock now = new() { Text = "+ " + after, FontFamily = Mono, TextWrapping = TextWrapping.Wrap };
        now.SetResourceReference(TextBlock.ForegroundProperty, "StatusGood");
        Grid.SetColumn(old, 1);
        Grid.SetColumn(now, 1);
        Grid.SetRow(now, 1);
        grid.Children.Add(number);
        grid.Children.Add(old);
        grid.Children.Add(now);
        return grid;
    }

    /// <summary>A table with a header row and a line under every row.</summary>
    /// <param name="columns">The headers and widths.</param>
    /// <param name="rows">The cells of each row.</param>
    /// <returns>The table.</returns>
    public static Grid Table(IReadOnlyList<(string Header, GridLength Width)> columns, IReadOnlyList<FrameworkElement[]> rows)
    {
        Grid grid = new();
        foreach ((string _, GridLength width) in columns) grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        for (int r = 0; r <= rows.Count; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Border line = new() { BorderThickness = new Thickness(0, 0, 0, 1) };
            line.SetResourceReference(Border.BorderBrushProperty, "Line");
            Grid.SetRow(line, r);
            Grid.SetColumnSpan(line, columns.Count);
            grid.Children.Add(line);
        }

        for (int c = 0; c < columns.Count; c++)
        {
            TextBlock header = new() { Text = columns[c].Header, FontSize = 11, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 10, 5) };
            header.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            Grid.SetColumn(header, c);
            grid.Children.Add(header);
        }

        for (int r = 0; r < rows.Count; r++)
        {
            for (int c = 0; c < columns.Count && c < rows[r].Length; c++)
            {
                FrameworkElement cell = rows[r][c];
                cell.Margin = new Thickness(0, 5, 10, 5);
                cell.VerticalAlignment = VerticalAlignment.Center;
                Grid.SetRow(cell, r + 1);
                Grid.SetColumn(cell, c);
                grid.Children.Add(cell);
            }
        }

        return grid;
    }

    /// <summary>A cell of text that ends in an ellipsis when it is too long, with the whole text as its tooltip.</summary>
    /// <param name="text">The text.</param>
    /// <param name="mono">Whether it is a path or a hash.</param>
    /// <param name="tip">The tooltip, when it is not the text itself.</param>
    /// <returns>The cell.</returns>
    public static TextBlock Cell(string text, bool mono = false, string? tip = null)
    {
        TextBlock cell = new() { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, ToolTip = tip ?? text, Padding = new Thickness(0, 1, 0, 2) };
        if (mono) cell.FontFamily = Mono;
        return cell;
    }
}
