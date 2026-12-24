using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Finds what a layout cuts, by measuring: a text that has less room than its letters need, and a text, a button or a box that sticks out of the panel or of what clips it. What is scrolled
/// away whole is no fault; what is half in view is.
/// </summary>
internal static class CutText
{
    private const double Slack = 0.75;   // of a unit: rounding to the pixels of the screen

    /// <summary>Lists the faults of a layout.</summary>
    /// <param name="root">The panel, arranged on the screen.</param>
    /// <returns>A line for each fault.</returns>
    public static IReadOnlyList<string> Of(FrameworkElement root)
    {
        List<string> faults = [];
        Walk(root, root, new Rect(root.RenderSize), null, faults);
        return faults;
    }

    private static void Walk(DependencyObject at, FrameworkElement root, Rect clip, Rect? view, List<string> faults)
    {
        if (at is UIElement { Visibility: not Visibility.Visible } or ScrollBar) return;
        if (at is FrameworkElement one && one.ActualWidth > 0 && one.ActualHeight > 0)
        {
            GeneralTransform place = one.TransformToAncestor(root);
            Rect box = place.TransformBounds(new Rect(one.RenderSize));
            bool text = one is TextBlock { Text.Length: > 0 };
            if ((text || one is ButtonBase or ComboBox or TextBoxBase) && view is { } seen && (box.Bottom <= seen.Top + Slack || box.Top >= seen.Bottom - Slack)) return;
            if (LayoutInformation.GetLayoutClip(one) is { } layout) clip = Rect.Intersect(clip, place.TransformBounds(layout.Bounds));
            if (one.Clip is { } own) clip = Rect.Intersect(clip, place.TransformBounds(own.Bounds));
            if (one is ScrollContentPresenter)
            {
                view = view is { } outer ? Rect.Intersect(outer, box) : box;
                clip = Rect.Intersect(clip, box);
            }
            else if (one.ClipToBounds)
            {
                clip = Rect.Intersect(clip, box);
            }

            if (text || one is ButtonBase or ComboBox or TextBoxBase)
            {
                if (Outside(box, clip) is { } sides) faults.Add($"{NameOf(one)} is cut off: {sides}");
            }

            if (text) Need((TextBlock)one, faults);
            if (one is TextBoxBase field && (field.ExtentHeight > field.ViewportHeight + Slack || field.ExtentWidth > field.ViewportWidth + Slack))
            {
                faults.Add($"{NameOf(one)}: the text needs {N(field.ExtentWidth)} x {N(field.ExtentHeight)}, there is {N(field.ViewportWidth)} x {N(field.ViewportHeight)}");
            }

            if (one is KeysSurface keys) Letters(keys, faults);
            if (text) return;
        }

        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(at); i++) Walk(VisualTreeHelper.GetChild(at, i), root, clip, view, faults);
    }

    // the same words in a text of their own, with all the room they want
    private static void Need(TextBlock text, List<string> faults)
    {
        TextBlock free = new()
        {
            Text = text.Text,
            FontFamily = text.FontFamily,
            FontSize = text.FontSize,
            FontWeight = text.FontWeight,
            FontStyle = text.FontStyle,
            FontStretch = text.FontStretch,
            Padding = text.Padding,
            LineHeight = text.LineHeight,
            LineStackingStrategy = text.LineStackingStrategy,
            TextWrapping = text.TextWrapping,
        };
        TextOptions.SetTextFormattingMode(free, TextOptions.GetTextFormattingMode(text));
        bool wraps = text.TextWrapping != TextWrapping.NoWrap;
        free.Measure(new Size(wraps ? text.ActualWidth + 0.01 : double.PositiveInfinity, double.PositiveInfinity));
        // three dots are fine when the whole text can be read in a tooltip
        bool told = text.TextTrimming != TextTrimming.None && HasTip(text);
        if (free.DesiredSize.Width > text.ActualWidth + Slack && !told) faults.Add($"{NameOf(text)} needs {N(free.DesiredSize.Width)} wide, there is {N(text.ActualWidth)}");
        double line = text.FontFamily.LineSpacing * text.FontSize, high = Math.Max(free.DesiredSize.Height, line + text.Padding.Top + text.Padding.Bottom);
        if (high > text.ActualHeight + Slack) faults.Add($"{NameOf(text)} needs {N(high)} high, there is {N(text.ActualHeight)}");
    }

    // the letters and names on the keys are drawn, no texts of their own: one without room is left out by the drawing
    private static void Letters(KeysSurface keys, List<string> faults)
    {
        (VirtualKey[] white, VirtualKey[] black, int whites) = keys.Ink.KeysOf(keys.First, keys.Last);
        double dpi = VisualTreeHelper.GetDpi(keys).PixelsPerDip, wide = keys.ActualWidth / Math.Max(1, whites), high = keys.ActualHeight;
        foreach ((VirtualKey key, bool isBlack) in white.Select(k => (k, false)).Concat(black.Select(k => (k, true))))
        {
            FormattedText? name = !isBlack && key.Pitch % 12 == 0 ? keys.Ink.NameOf(key.Pitch, dpi) : null;
            if (name is not null && name.Width > wide + Slack) faults.Add($"{name.Text} on its key needs {N(name.Width)} wide, there is {N(wide)}");
            if (!keys.Caps.TryGetValue(key.Pitch, out KeyCap cap)) continue;
            FormattedText letter = keys.Ink.CapOf(cap, isBlack, dpi);
            (double room, double tall, double under) = isBlack ? (wide * 0.6, high * 0.62, 5.0) : (wide, high, 20.0);
            if (letter.Width > room || letter.Height + under > tall) faults.Add($"the letter {cap.Letter} has no room on its key: {N(letter.Width)} x {N(letter.Height)}");
            if (name is not null && name.Height + 4 > under + Slack) faults.Add($"the letter {cap.Letter} stands on the name {name.Text}");
        }
    }

    private static string? Outside(Rect box, Rect clip)
    {
        if (clip.IsEmpty) return "nothing is seen";
        (string Side, double By)[] sides = [("left", clip.Left - box.Left), ("top", clip.Top - box.Top), ("right", box.Right - clip.Right), ("bottom", box.Bottom - clip.Bottom)];
        string[] cut = [.. sides.Where(s => s.By > Slack).Select(s => $"{s.Side} {N(s.By)}")];
        return cut.Length == 0 ? null : string.Join(", ", cut);
    }

    private static bool HasTip(DependencyObject? at)
    {
        for (; at is not null; at = VisualTreeHelper.GetParent(at)) if (at is FrameworkElement { ToolTip: not null }) return true;
        return false;
    }

    private static string NameOf(FrameworkElement one) => one is TextBlock text ? $"\"{text.Text}\""
        : one.GetType().Name + " \"" + (System.Windows.Automation.AutomationProperties.GetName(one) is { Length: > 0 } name ? name : one.Name) + "\"";

    private static string N(double value) => value.ToString("0.#", CultureInfo.InvariantCulture);
}
