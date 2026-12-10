using System.Windows.Input;

namespace Ample.Serendipity;

/// <summary>What a key does on a detail row: the item that is chosen after it, and the new points or sections when it changes the song.</summary>
/// <param name="Item">The chosen point or section.</param>
public sealed record DetailKeyResult(int Item)
{
    /// <summary>Gets the points to write, or null.</summary>
    public IReadOnlyList<AutoPoint>? Points { get; init; }

    /// <summary>Gets the sections to write, or null.</summary>
    public IReadOnlyList<PatternSection>? Sections { get; init; }
}

/// <summary>
/// The keys of a detail row (no window). Left and Right choose a point or a section. On a curve Shift with the arrows moves the point (a quarter of a bar, a
/// fiftieth of the range), Insert adds a point a bar after it and Delete removes it. On a drum song Alt+Left and Alt+Right move the section, Shift+Left and
/// Shift+Right change its length, Insert repeats it and Delete removes it.
/// </summary>
public static class PlaylistDetailKeys
{
    /// <summary>Gives what a key does, or null when the row has no use for it.</summary>
    /// <param name="detail">The row.</param>
    /// <param name="item">The chosen point or section.</param>
    /// <param name="key">The key.</param>
    /// <param name="mods">The modifiers.</param>
    public static DetailKeyResult? Press(PlaylistDetail detail, int item, Key key, ModifierKeys mods)
    {
        ArgumentNullException.ThrowIfNull(detail);
        return detail.Kind switch
        {
            PlaylistDetailKind.Curve when detail.Range is { } range && detail.Points.Count > 0 =>
                OnCurve(detail.Points, range, Math.Clamp(item, 0, detail.Points.Count - 1), key, mods),
            PlaylistDetailKind.Drums when detail.Sections.Count > 0 => OnDrums(detail.Sections, Math.Clamp(item, 0, detail.Sections.Count - 1), key, mods),
            PlaylistDetailKind.Channel when mods == ModifierKeys.None && key is Key.Left or Key.Right =>
                new(Math.Clamp(item + (key == Key.Right ? 1 : -1), 0, Math.Max(0, detail.Clips.Count - 1))),
            _ => null,
        };
    }

    private static DetailKeyResult? OnCurve(IReadOnlyList<AutoPoint> points, AutoRange range, int at, Key key, ModifierKeys mods)
    {
        AutoPoint point = points[at];
        if (mods == ModifierKeys.None && key is Key.Left or Key.Right) return new(Math.Clamp(at + (key == Key.Right ? 1 : -1), 0, points.Count - 1));
        if (mods == ModifierKeys.None && key == Key.Delete)
        {
            return points.Count > 1 ? new(Math.Max(0, at - 1)) { Points = [.. points.Where((_, i) => i != at)] } : new DetailKeyResult(at);
        }

        if (mods == ModifierKeys.None && key == Key.Insert)
        {
            double bar = point.Bar + 1;
            if (points.Any(p => p.Bar == bar)) bar = point.Bar + 0.25;
            if (points.Any(p => p.Bar == bar)) return new(at);
            List<AutoPoint> more = [.. points.Append(new AutoPoint(bar, point.Value)).OrderBy(p => p.Bar)];
            return new(more.FindIndex(p => p.Bar == bar)) { Points = more };
        }

        if (mods != ModifierKeys.Shift || key is not (Key.Left or Key.Right or Key.Up or Key.Down)) return null;
        int step = Math.Max(1, (int)((range.Max - range.Min) / 50));
        AutoPoint moved = key switch
        {
            Key.Left => new(Math.Max(1, point.Bar - 0.25), point.Value),
            Key.Right => new(point.Bar + 0.25, point.Value),
            Key.Up => new(point.Bar, (int)Math.Min(range.Max, point.Value + step)),
            _ => new(point.Bar, (int)Math.Max(range.Min, point.Value - step)),
        };
        IReadOnlyList<AutoPoint> next = AutomationModel.Move(points, at, moved);
        int now = next.ToList().FindIndex(p => p.Bar == moved.Bar);
        return new(now < 0 ? at : now) { Points = next };
    }

    private static DetailKeyResult? OnDrums(IReadOnlyList<PatternSection> sections, int at, Key key, ModifierKeys mods)
    {
        int step = key == Key.Right ? 1 : -1;
        if (key is Key.Left or Key.Right)
        {
            int other = Math.Clamp(at + step, 0, sections.Count - 1);
            if (mods == ModifierKeys.None) return new(other);
            if (mods == ModifierKeys.Alt) return new(other) { Sections = DrumPatternSet.MoveSection(sections, at, other) };
            return mods == ModifierKeys.Shift ? new(at) { Sections = DrumPatternSet.SetBars(sections, at, sections[at].Bars + step) } : null;
        }

        if (mods != ModifierKeys.None) return null;
        if (key == Key.Insert) return new(at + 1) { Sections = DrumPatternSet.AddSection(sections, sections[at].Name, sections[at].Bars, at + 1) };
        if (key != Key.Delete) return null;
        return sections.Count > 1 ? new(Math.Max(0, at - 1)) { Sections = DrumPatternSet.RemoveSection(sections, at) } : new DetailKeyResult(at);
    }
}
