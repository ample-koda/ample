using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Ample.Serendipity.Tracker;

/// <summary>The values of one thing (the song, an instrument, a sample, a slot), drawn from the command table. The boxes stay while the values change, so a refresh never takes
/// a box away that a person holds; each box writes to the thing it was made for.</summary>
public sealed class TrackerFieldPanel : Grid
{
    private readonly TrackerController controller;
    private readonly TrackerPanelInfo info;
    private readonly HashSet<string> only;
    private readonly List<TrackerFieldBox> boxes = [];
    private int number = int.MinValue;

    /// <summary>Initializes a new instance of the <see cref="TrackerFieldPanel"/> class.</summary>
    /// <param name="controller">The editor.</param>
    /// <param name="place">The kind of thing.</param>
    /// <param name="fields">The fields that are shown, or null for all.</param>
    public TrackerFieldPanel(TrackerController controller, string place, IEnumerable<string>? fields = null)
    {
        this.controller = controller ?? throw new ArgumentNullException(nameof(controller));
        info = TrackerCommandTable.Panel(place);
        only = [.. fields ?? info.Fields.Select(f => f.Name)];
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Auto) });
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 80 });
        Margin = new Thickness(0, 0, 0, 8);
    }

    /// <summary>Shows a thing.</summary>
    /// <param name="next">Its number; -1 for nothing.</param>
    public void Show(int next)
    {
        if (controller.Module is not { } module) next = -1;
        else if (next == number)
        {
            IReadOnlyDictionary<string, string> now = TrackerPanelValues.Of(module, info.Place, next);
            foreach (TrackerFieldBox box in boxes) box.Show(now.GetValueOrDefault(box.Field.Name, box.Field.Default));
            foreach (TrackerFieldBox box in boxes) box.IsEnabled = controller.Editable;
            return;
        }

        // another thing: a box that is still being typed in writes to the old one when it goes, because its target is its own
        number = next;
        Children.Clear();
        RowDefinitions.Clear();
        boxes.Clear();
        if (controller.Module is not { } there || next < 0) return;
        IReadOnlyDictionary<string, string> values = TrackerPanelValues.Of(there, info.Place, next);
        if (values.Count == 0) return;
        int row = 0;
        foreach (TrackerField field in info.Fields.Where(f => only.Contains(f.Name)))
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            TextBlock label = new() { Text = field.Title, TextWrapping = TextWrapping.Wrap, MaxWidth = 150, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 8, 2) };
            label.SetResourceReference(TextBlock.ForegroundProperty, "Text");
            int target = next;
            TrackerFieldBox box = new(field, field.Title, values.GetValueOrDefault(field.Name, field.Default), text => Write(target, field.Name, text))
            {
                Margin = new Thickness(0, 2, 0, 2),
                IsEnabled = controller.Editable,
            };
            AutomationProperties.SetLabeledBy(box, label);
            SetRow(label, row);
            SetRow(box, row++);
            SetColumn(box, 1);
            Children.Add(label);
            Children.Add(box);
            boxes.Add(box);
        }
    }

    /// <summary>The box of a field, for a test.</summary>
    /// <param name="name">The field.</param>
    /// <returns>The box, or null.</returns>
    public TrackerFieldBox? BoxOf(string name) => boxes.FirstOrDefault(b => b.Field.Name == name);

    // the box shows what was typed until the text is read again; a refusal puts the song's value back
    private async void Write(int target, string field, string text)
    {
        bool done = false;
        try
        {
            done = await controller.Run((_, module) => (TrackerCommands.SetValue(module, info.Place, target, field, text, out string? problem), problem),
                $"{TitleOf(info.Place)}: {info.Fields.First(f => f.Name == field).Title.ToLowerInvariant()}");
        }
        finally
        {
            if (!done && target == number) Show(number);
        }
    }

    private static string TitleOf(string place) => char.ToUpperInvariant(place[0]) + place[1..];
}
