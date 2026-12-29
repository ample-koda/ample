using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>What the markers of a song need from the view they are shown in.</summary>
/// <param name="Markers">The markers, as the song writes them.</param>
/// <param name="At">The bar where the sound is or where Play starts, from 1.</param>
/// <param name="End">The last bar of the song.</param>
/// <param name="Locked">Whether the song cannot be changed.</param>
/// <param name="Edit">Changes the text of the song; false when that was refused.</param>
/// <param name="SetLoop">Sets the loop.</param>
/// <param name="Play">Plays the song from a bar.</param>
/// <param name="Ask">Asks for a name: the title and the name that is offered.</param>
internal sealed record MarkerPlace(
    IReadOnlyList<SongMarker> Markers,
    double At,
    int End,
    bool Locked,
    Func<Func<string, SongEditResult>, string, bool> Edit,
    Action<LoopRange?> SetLoop,
    Action<double> Play,
    Func<string, string, string?> Ask);

/// <summary>The menu and the keys of the markers of the song, the same in the lines and the tracks of the Playlist.</summary>
internal static class MarkerMenus
{
    /// <summary>The items of the menu of a marker.</summary>
    /// <param name="place">The view.</param>
    /// <param name="index">The marker.</param>
    /// <returns>The items; a null is a line between them.</returns>
    public static IReadOnlyList<(string Header, string Keys, bool Enabled, Action Run)?> Items(MarkerPlace place, int index)
    {
        if (index < 0 || index >= place.Markers.Count) return [];
        SongMarker marker = place.Markers[index];
        int last = (SongMarkers.Next(place.Markers, marker.At, after: true)?.At - 1) ?? place.End;
        return
        [
            ("Rename marker...", "Double-click", !place.Locked, () => Rename(place, index)),
            ("Play from here", "Click", true, () => place.Play(marker.At)),
            (Text($"Loop bars {marker.At} to {Math.Max(marker.At, last)}"), string.Empty, true, () => place.SetLoop(LoopRange.Of(marker.At, Math.Max(marker.At, last)))),
            null,
            ("Remove marker", string.Empty, !place.Locked, () => place.Edit(t => ViewEdits.MarkerRemove(t, index), $"Removed the marker {marker.Name}.")),
        ];
    }

    /// <summary>The item that makes a marker at a bar.</summary>
    /// <param name="place">The view.</param>
    /// <param name="bar">The bar, from 1.</param>
    /// <returns>The item.</returns>
    public static (string Header, string Keys, bool Enabled, Action Run)? New(MarkerPlace place, int bar) =>
        (Text($"New marker at bar {bar}..."), string.Empty, !place.Locked && place.Markers.All(m => m.At != bar), () => Add(place, bar));

    /// <summary>Asks for another name of a marker.</summary>
    /// <param name="place">The view.</param>
    /// <param name="index">The marker.</param>
    public static void Rename(MarkerPlace place, int index)
    {
        if (place.Locked || index < 0 || index >= place.Markers.Count) return;
        string now = place.Markers[index].Name;
        if (place.Ask("Rename marker", now) is { Length: > 0 } name && name != now) place.Edit(t => ViewEdits.MarkerChange(t, index, name, null), $"The marker {now} is called {name}.");
    }

    /// <summary>Does a command of the keys.</summary>
    /// <param name="place">The view.</param>
    /// <param name="command">The id of the command.</param>
    /// <returns>Whether it is a command of the markers.</returns>
    public static bool Do(MarkerPlace place, string command)
    {
        switch (command)
        {
            case "pl-marker-add":
                int bar = Math.Max(1, (int)Math.Floor(place.At + 1e-6)), there = place.Markers.ToList().FindIndex(m => m.At == bar);
                if (there >= 0) Rename(place, there);
                else if (!place.Locked) Add(place, bar);
                return true;
            case "pl-marker-previous" or "pl-marker-next":
                // just after a marker while the song plays, the one before that is meant
                bool after = command == "pl-marker-next";
                if (SongMarkers.Next(place.Markers, after ? place.At : place.At - 0.5, after) is { } next) place.Play(next.At);
                return true;
            default:
                return false;
        }
    }

    private static void Add(MarkerPlace place, int bar)
    {
        if (place.Ask("New marker", SongMarkers.FreshName(place.Markers)) is { Length: > 0 } name)
        {
            place.Edit(t => ViewEdits.MarkerAdd(t, new SongMarker(name, bar)), Text($"Made the marker {name} at bar {bar}."));
        }
    }

    private static string Text(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}

/// <summary>The flags of the markers on their own row under the bar numbers of a ruler: where they are, which one is under the mouse, and the drag of one.</summary>
internal sealed class MarkerFlags
{
    private const double High = 17, Pad = 5;
    private static readonly Typeface Face = new("Segoe UI");
    private static readonly Pen Line = StaticFrozen.Of(new Pen(StudioMaterials.Solid(Color.FromArgb(0x70, 0xFF, 0xB3, 0x47)), 1));
    private readonly List<(int Index, Rect Box)> boxes = [];
    private IReadOnlyList<SongMarker> markers = [];
    private (int Index, double From, int Bar, bool Moved)? drag;

    /// <summary>Gets the room the row takes: none in a song without markers.</summary>
    public double Height => markers.Count > 0 ? High : 0;

    /// <summary>Gets a value indicating whether a flag is held.</summary>
    public bool Held => drag is not null;

    /// <summary>Gets the markers as they are shown.</summary>
    public IReadOnlyList<SongMarker> Shown => markers;

    /// <summary>Shows the markers of a song.</summary>
    /// <param name="next">The markers.</param>
    public void Show(IReadOnlyList<SongMarker> next)
    {
        if (drag is { } held && held.Index >= next.Count) drag = null;
        markers = next;
    }

    /// <summary>The flag under a point.</summary>
    /// <param name="p">The point.</param>
    /// <returns>The place of the marker in the song, or -1.</returns>
    public int At(Point p)
    {
        int found = boxes.FindLastIndex(b => b.Box.Contains(p));
        return found < 0 ? -1 : boxes[found].Index;
    }

    /// <summary>Draws the row and the flags, each as far as the next one.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="barX">The place of a bar, counted from 0.</param>
    /// <param name="room">The room of the row.</param>
    /// <param name="dpi">The pixels per unit.</param>
    public void Draw(DrawingContext dc, Func<double, double> barX, Rect room, double dpi)
    {
        boxes.Clear();
        (int Index, SongMarker Marker)[] sorted = [.. markers.Select((m, i) => (i, m with { At = BarOf(i) })).OrderBy(m => m.Item2.At)];
        for (int i = 0; i < sorted.Length; i++)
        {
            (int index, SongMarker marker) = sorted[i];
            double x = Math.Round(barX(marker.At - 1)), next = i + 1 < sorted.Length ? barX(sorted[i + 1].Marker.At - 1) : room.Right;
            if (x > room.Right || x < room.Left - 400) continue;
            double wide = Math.Max(4, next - x - 1);
            FormattedText? name = wide < 14 ? null : new(marker.Name, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, Face, 10.5, StudioMaterials.DarkInkBrush, dpi)
            {
                MaxTextWidth = wide - (2 * Pad) + 2,
                MaxLineCount = 1,
                Trimming = TextTrimming.CharacterEllipsis,
            };
            Rect box = new(x, room.Top + 1, name is null ? Math.Min(6, wide) : Math.Min(wide, name.WidthIncludingTrailingWhitespace + (2 * Pad)), room.Height - 2);
            if (box.Right < room.Left) continue;
            dc.DrawRoundedRectangle(StudioMaterials.Solid(StudioMaterials.Amber), null, box, 2, 2);
            if (name is not null) dc.DrawText(name, new Point(x + Pad, room.Top + ((room.Height - name.Height) / 2)));
            boxes.Add((index, box));
        }
    }

    /// <summary>Draws the thin lines down from the flags, over the grid and under the clips.</summary>
    /// <param name="dc">Where to draw.</param>
    /// <param name="barX">The place of a bar, counted from 0.</param>
    /// <param name="room">The room under the ruler.</param>
    public void DrawLines(DrawingContext dc, Func<double, double> barX, Rect room)
    {
        for (int i = 0; i < markers.Count; i++)
        {
            double x = Math.Round(barX(BarOf(i) - 1)) + 0.5;
            if (x >= room.Left && x <= room.Right) dc.DrawLine(Line, new Point(x, room.Top), new Point(x, room.Bottom));
        }
    }

    /// <summary>Takes a flag.</summary>
    /// <param name="index">The marker.</param>
    /// <param name="x">Where the mouse is.</param>
    public void Press(int index, double x) => drag = index >= 0 && index < markers.Count ? (index, x, markers[index].At, false) : null;

    /// <summary>Moves the flag that is held.</summary>
    /// <param name="x">Where the mouse is.</param>
    /// <param name="bar">The bar there, from 1.</param>
    /// <param name="locked">Whether the song cannot be changed.</param>
    public void DragTo(double x, int bar, bool locked)
    {
        if (drag is not { } d || locked || (!d.Moved && Math.Abs(x - d.From) < 4)) return;
        drag = d with { Bar = Math.Clamp(bar, 1, SongMarkers.LastBar), Moved = true };
    }

    /// <summary>Lets go of the flag: a click plays from it, a drag moves it. It stands where it was dropped before the song is read again.</summary>
    /// <param name="place">The view.</param>
    public void Release(MarkerPlace place)
    {
        if (drag is not { } d) return;
        drag = null;
        if (d.Index >= markers.Count) return;
        SongMarker marker = markers[d.Index];
        if (!d.Moved) place.Play(marker.At);
        else if (d.Bar != marker.At && place.Edit(t => ViewEdits.MarkerChange(t, d.Index, null, d.Bar), string.Create(CultureInfo.InvariantCulture, $"Moved the marker {marker.Name} to bar {d.Bar}.")))
        {
            markers = [.. markers.Select((m, i) => i == d.Index ? m with { At = d.Bar } : m)];
        }
    }

    /// <summary>Puts the flag that is held back.</summary>
    public void Cancel() => drag = null;

    private int BarOf(int index) => drag is { Moved: true } d && d.Index == index ? d.Bar : markers[index].At;
}
