using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Documents;

namespace Ample.Serendipity;

/// <summary>One line of a part of a dialog.</summary>
/// <param name="Text">What it says.</param>
/// <param name="Aside">A word in a second column (what happens to the file), or null: then the line has a bullet.</param>
public sealed record DialogLine(string Text, string? Aside = null);

/// <summary>A part of a dialog: a heading and its lines.</summary>
/// <param name="Heading">The heading.</param>
/// <param name="Lines">The lines.</param>
/// <param name="Note">A few words after the heading, or null.</param>
/// <param name="Warns">Whether the heading has the warning colour. The words must say it too.</param>
public sealed record DialogSection(string Heading, IReadOnlyList<DialogLine> Lines, string? Note = null, bool Warns = false)
{
    /// <summary>Makes a part of lines with a bullet.</summary>
    /// <param name="heading">The heading.</param>
    /// <param name="lines">The lines.</param>
    /// <param name="note">A few words after the heading, or null.</param>
    /// <param name="warns">Whether the heading has the warning colour.</param>
    /// <returns>The part.</returns>
    public static DialogSection Of(string heading, IEnumerable<string> lines, string? note = null, bool warns = false) => new(heading, [.. lines.Select(l => new DialogLine(l))], note, warns);
}

/// <summary>Draws the parts of a dialog in one way: a bold heading with room above it and its lines below it.</summary>
internal static class DialogSections
{
    private const double PathWidth = 380, MostHeight = 380;

    /// <summary>A heading.</summary>
    /// <param name="text">What it says.</param>
    /// <param name="note">A few words after it, or null.</param>
    /// <param name="warns">Whether it has the warning colour.</param>
    /// <returns>The heading.</returns>
    public static TextBlock Heading(string text, string? note = null, bool warns = false)
    {
        Run head = new(text) { FontWeight = FontWeights.SemiBold };
        if (warns) head.SetResourceReference(TextElement.ForegroundProperty, "Warning");
        TextBlock block = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 12, 0, 4) };
        block.Inlines.Add(head);
        if (note is not null)
        {
            Run more = new(" " + note);
            more.SetResourceReference(TextElement.ForegroundProperty, "Muted");
            block.Inlines.Add(more);
        }

        AutomationProperties.SetName(block, note is null ? text : $"{text} {note}");
        AutomationProperties.SetHeadingLevel(block, AutomationHeadingLevel.Level2);
        return block;
    }

    /// <summary>The lines below a heading. A bullet stands beside its line, so a second row of text starts under the text; words in the second column stand below each other.</summary>
    /// <param name="name">The name of the list, for a screen reader.</param>
    /// <param name="lines">The lines.</param>
    /// <returns>The list.</returns>
    public static FrameworkElement List(string name, IReadOnlyList<DialogLine> lines)
    {
        NamedList list = new();
        AutomationProperties.SetName(list, name);
        bool columns = lines.Any(l => l.Aside is not null);
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        list.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        foreach (DialogLine line in lines)
        {
            int row = list.RowDefinitions.Count;
            list.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock text = new() { Text = line.Text, Margin = new Thickness(0, 0, 0, 3) };
            TextBlock other = new() { Text = columns ? line.Aside ?? string.Empty : "•", Margin = columns ? new Thickness(16, 0, 0, 3) : new Thickness(2, 0, 8, 3) };
            if (columns)
            {
                (text.MaxWidth, text.TextTrimming, text.ToolTip) = (PathWidth, TextTrimming.CharacterEllipsis, line.Text);
                other.SetResourceReference(TextBlock.ForegroundProperty, "Muted");
            }
            else
            {
                text.TextWrapping = TextWrapping.Wrap;
            }

            Grid.SetColumn(columns ? other : text, 1);
            Grid.SetRow(text, row);
            Grid.SetRow(other, row);
            list.Children.Add(columns ? text : other);   // in reading order
            list.Children.Add(columns ? other : text);
        }

        return list;
    }

    /// <summary>All parts below each other. A long list scrolls, also with the keyboard, and what stands below it stays in sight.</summary>
    /// <param name="sections">The parts; one without lines is left out.</param>
    /// <returns>The parts.</returns>
    public static ScrollViewer All(IEnumerable<DialogSection> sections)
    {
        StackPanel body = new();
        foreach (DialogSection section in sections.Where(s => s.Lines.Count > 0))
        {
            body.Children.Add(Heading(section.Heading, section.Note, section.Warns));
            body.Children.Add(List(section.Heading, section.Lines));
        }

        return Scrolling(body, "Details", MostHeight);
    }

    /// <summary>Lets a part scroll above a height.</summary>
    /// <param name="content">The part.</param>
    /// <param name="name">Its name, for a screen reader.</param>
    /// <param name="height">The height.</param>
    /// <returns>The part in its scroller.</returns>
    public static ScrollViewer Scrolling(UIElement content, string name, double height)
    {
        ScrollViewer scroll = new() { Content = content, MaxHeight = height, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        scroll.ScrollChanged += (_, _) => scroll.Focusable = scroll.ScrollableHeight > 0;   // Tab stops here only when the arrows do something
        AutomationProperties.SetName(scroll, name);
        return scroll;
    }

    // a panel has no place of its own in UI Automation: this one is a list with a name
    private sealed class NamedList : Grid
    {
        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        private sealed class Peer(NamedList owner) : FrameworkElementAutomationPeer(owner)
        {
            protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;

            protected override string GetClassNameCore() => "List";

            protected override bool IsContentElementCore() => true;

            protected override bool IsControlElementCore() => true;
        }
    }
}
