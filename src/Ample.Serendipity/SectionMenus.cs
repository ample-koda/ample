using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the menu of a section of the song needs from the view it opens in.</summary>
/// <param name="Sections">The sections.</param>
/// <param name="Loop">The loop, or null.</param>
/// <param name="Locked">Whether the song cannot be changed.</param>
/// <param name="Edit">Changes the text of the song.</param>
/// <param name="SetLoop">Sets the loop or takes it away.</param>
/// <param name="Play">Plays the song from a bar.</param>
/// <param name="Ask">Asks for a name: the title and the name that is offered.</param>
internal sealed record SectionPlace(
    IReadOnlyList<SongSection> Sections,
    LoopRange? Loop,
    bool Locked,
    Action<Func<string, SongEditResult>> Edit,
    Action<LoopRange?> SetLoop,
    Action<double> Play,
    Func<string, string, string?> Ask);

/// <summary>The menu of the sections of the song, the same in the lines and the tracks of the Playlist.</summary>
internal static class SectionMenus
{
    /// <summary>The bars of a new section when nothing else says how long it is.</summary>
    internal const int Usual = 8;

    /// <summary>The items of the menu at a bar.</summary>
    /// <param name="place">The view.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The items; a null is a line between them.</returns>
    public static IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> Items(SectionPlace place, int bar)
    {
        List<(string Header, string Keys, bool Enabled, Action Run)?> items = [];
        bool open = !place.Locked;
        int index = SongSections.At(place.Sections, bar);
        if (index >= 0)
        {
            SongSection s = place.Sections[index];
            items.Add(("Rename section...", "Double-click", open, () => Rename(place, index)));
            items.Add(("Play this section", string.Empty, true, () => place.Play(s.At)));
            items.Add(("Loop this section", "Click", true, () => place.SetLoop(LoopRange.Of(s.At, s.Last))));
            items.Add(null);
            items.Add((Text($"Split at bar {bar}..."), string.Empty, open && bar > s.At, () => Split(place, index, bar)));
            if (place.Loop is { } r && (r.Start != s.At || r.End != s.Last))
            {
                items.Add((Text($"Set to bars {r.Start} to {r.End}"), string.Empty, open, () => place.Edit(t => ViewEdits.SectionChange(t, index, null, r.Start, r.End - r.Start + 1))));
            }

            items.Add(("Remove section", string.Empty, open, () => place.Edit(t => ViewEdits.SectionRemove(t, index))));
        }
        else
        {
            if (place.Loop is { } loop) items.Add(New(place, loop.Start, loop.End - loop.Start + 1));
            if (place.Loop is not { } own || own.Start != bar) items.Add(New(place, bar, Room(place.Sections, bar)));
        }

        if (place.Loop is not null)
        {
            items.Add(null);
            items.Add(("Loop off", string.Empty, true, () => place.SetLoop(null)));
        }

        return items;
    }

    /// <summary>The menu of the ruler: the sections, and a new marker at the bar.</summary>
    /// <param name="items">The items of the sections.</param>
    /// <param name="markers">The markers of the song, or null.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The items.</returns>
    public static IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> WithMarker(
        IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> items, MarkerPlace? markers, int bar) =>
        markers is null ? items : [.. items, null, MarkerMenus.New(markers, bar)];

    /// <summary>Asks for another name of a section.</summary>
    /// <param name="place">The view.</param>
    /// <param name="index">The section.</param>
    public static void Rename(SectionPlace place, int index)
    {
        if (place.Locked || index < 0 || index >= place.Sections.Count) return;
        string now = place.Sections[index].Name;
        if (place.Ask("Rename section", now) is { Length: > 0 } name && name != now) place.Edit(t => ViewEdits.SectionChange(t, index, name, null, null));
    }

    /// <summary>Opens the menu at the mouse.</summary>
    /// <param name="target">The view.</param>
    /// <param name="items">The items.</param>
    /// <param name="plan">The plan of the menu.</param>
    public static void Open(UIElement target, IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> items, string plan = "sections")
    {
        ContextMenu menu = new() { PlacementTarget = target, Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint };
        foreach ((string Header, string Keys, bool Enabled, Action Run)? one in items)
        {
            if (one is not { } made)
            {
                menu.Items.Add(new Separator());
                continue;
            }

            MenuItem item = new() { Header = made.Header, InputGestureText = made.Keys, IsEnabled = made.Enabled };
            item.Click += (_, _) => made.Run();
            menu.Items.Add(item);
        }

        ThingMenu.Open(menu, plan);
    }

    private static (string Header, string Keys, bool Enabled, Action Run)? New(SectionPlace place, int at, int length) =>
        (Text($"New section at bars {at} to {at + length - 1}..."), string.Empty, !place.Locked, () =>
        {
            if (place.Ask("New section", SongSections.FreshName(place.Sections)) is { Length: > 0 } name) place.Edit(t => ViewEdits.SectionAdd(t, new SongSection(name, at, length)));
        }
    );

    private static void Split(SectionPlace place, int index, int bar)
    {
        SongSection s = place.Sections[index];
        if (place.Ask("Name of the second part", SongSections.FreshName(place.Sections)) is not { Length: > 0 } name) return;
        place.Edit(t =>
        {
            SongEditResult first = ViewEdits.SectionChange(t, index, null, null, bar - s.At);
            return first.Ok ? ViewEdits.SectionAdd(first.Text!, new SongSection(name, bar, s.Last - bar + 1)) : first;
        });
    }

    // up to the next section
    private static int Room(IReadOnlyList<SongSection> sections, int bar) =>
        Math.Clamp(sections.Where(s => s.At > bar).Select(s => s.At - bar).DefaultIfEmpty(Usual).Min(), 1, Usual);

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
