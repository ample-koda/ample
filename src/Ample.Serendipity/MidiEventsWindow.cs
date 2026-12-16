using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Ample.Audio.Midi;

namespace Ample.Serendipity;

/// <summary>A line of the track events list: the track, the place (bar:beat at the file's own meter), the kind, the channel and what it says.</summary>
/// <param name="Track">The track (0 first).</param>
/// <param name="Tick">The tick.</param>
/// <param name="Place">bar:beat.</param>
/// <param name="Kind">The kind.</param>
/// <param name="Channel">The channel (1 to 16), or 0 for a meta event.</param>
/// <param name="Text">What it says.</param>
public sealed record MidiEventLine(int Track, long Tick, string Place, string Kind, int Channel, string Text);

/// <summary>The track events of a MIDI file as lines (plan/native-studio-gaps.md I14, the web's <c>midi-events.js</c>): notes paired by note on, controllers, programs, tempo and meta.</summary>
public static class MidiEventsModel
{
    private static readonly string[] Names = ["C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B"];

    /// <summary>The lines of a file, in time order, at most <paramref name="limit"/>.</summary>
    /// <param name="file">The parsed file.</param>
    /// <param name="limit">The most lines.</param>
    public static IReadOnlyList<MidiEventLine> Lines(SmfFile file, int limit = 20000)
    {
        ArgumentNullException.ThrowIfNull(file);
        int ppq = Math.Max(1, file.TicksPerQuarter);
        int beatsPerBar = file.TimeSignatures.Count > 0 ? Math.Max(1, file.TimeSignatures[0].Numerator) : 4;
        List<MidiEventLine> lines = [];
        for (int t = 0; t < file.Tracks.Count; t++)
        {
            foreach (SmfEvent e in file.Tracks[t].Events)
            {
                if (e.Kind == SmfEventKind.NoteOff || (e.Kind == SmfEventKind.NoteOn && e.Data2 == 0)) continue;   // a note is one line, at its note on
                long beat = e.Tick / ppq;
                string place = string.Create(CultureInfo.InvariantCulture, $"{(beat / beatsPerBar) + 1}:{(beat % beatsPerBar) + 1}.{e.Tick % ppq}");
                lines.Add(new MidiEventLine(t, e.Tick, place, KindText(e), e.Kind is SmfEventKind.Meta or SmfEventKind.SystemExclusive ? 0 : e.Channel + 1, Describe(e)));
                if (lines.Count >= limit) return [.. lines.OrderBy(l => l.Tick).ThenBy(l => l.Track)];
            }
        }

        return [.. lines.OrderBy(l => l.Tick).ThenBy(l => l.Track)];
    }

    /// <summary>The name of a MIDI note (60 is C4).</summary>
    /// <param name="note">The note.</param>
    public static string NoteName(int note) => Names[((note % 12) + 12) % 12] + ((note / 12) - 1).ToString(CultureInfo.InvariantCulture);

    private static string KindText(SmfEvent e) => e.Kind switch
    {
        SmfEventKind.NoteOn => "note",
        SmfEventKind.ControlChange => "controller",
        SmfEventKind.ProgramChange => "program",
        SmfEventKind.PitchBend => "pitch bend",
        SmfEventKind.ChannelPressure => "pressure",
        SmfEventKind.PolyphonicPressure => "note pressure",
        SmfEventKind.SystemExclusive => "sysex",
        _ => e.MetaType switch { 0x51 => "tempo", 0x58 => "meter", 0x59 => "key", 0x03 => "track name", 0x01 => "text", 0x05 => "lyric", 0x06 => "marker", _ => "meta" },
    };

    private static string Describe(SmfEvent e)
    {
        switch (e.Kind)
        {
            case SmfEventKind.NoteOn: return $"{NoteName(e.Data1)} velocity {e.Data2}";
            case SmfEventKind.ControlChange: return $"controller {e.Data1} = {e.Data2}";
            case SmfEventKind.ProgramChange: return $"program {e.Data1} {GmPrograms.NameOf(e.Data1)}";
            case SmfEventKind.PitchBend: return $"bend {((e.Data2 << 7) | e.Data1) - 8192}";
            case SmfEventKind.ChannelPressure: return $"pressure {e.Data1}";
            case SmfEventKind.PolyphonicPressure: return $"{NoteName(e.Data1)} pressure {e.Data2}";
            case SmfEventKind.SystemExclusive: return $"{e.Payload.Length} bytes";
            default: break;
        }

        if (e.MetaType == 0x51 && e.Payload.Length >= 3)
        {
            int micro = (e.Payload[0] << 16) | (e.Payload[1] << 8) | e.Payload[2];
            return micro > 0 ? (60_000_000.0 / micro).ToString("0.##", CultureInfo.InvariantCulture) + " bpm" : "tempo";
        }

        if (e.MetaType == 0x58 && e.Payload.Length >= 2) return $"{e.Payload[0]}/{1 << Math.Min(6, (int)e.Payload[1])}";
        if (e.MetaType is >= 0x01 and <= 0x07)
        {
            string text = System.Text.Encoding.Latin1.GetString(e.Payload);
            return text.Length > 80 ? text[..80] + "…" : text;
        }

        return $"{e.Payload.Length} bytes";
    }
}

/// <summary>The track events of the MIDI file of a midi block, read-only (I14): track, place, kind, channel and what each says; filtered by kind.</summary>
public sealed class MidiEventsWindow : Window
{
    /// <summary>Initializes a new instance of the <see cref="MidiEventsWindow"/> class.</summary>
    /// <param name="title">The file.</param>
    /// <param name="lines">The events.</param>
    public MidiEventsWindow(string title, IReadOnlyList<MidiEventLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        Title = "Track events: " + title;
        Width = 760;
        Height = 560;
        ShowInTaskbar = false;
        SetResourceReference(BackgroundProperty, "Chrome");
        SetResourceReference(ForegroundProperty, "Text");
        ComboBox kind = new()
        {
            ItemsSource = (string[])["all kinds", .. lines.Select(l => l.Kind).Distinct().Order(StringComparer.Ordinal)],
            SelectedIndex = 0,
            Margin = new Thickness(10, 10, 10, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        AutomationProperties.SetName(kind, "Kind of event");
        ListView list = new() { Margin = new Thickness(10, 0, 10, 10) };
        AutomationProperties.SetName(list, "Track events");
        GridView grid = new();
        foreach ((string header, string path) in new[] { ("Track", "Track"), ("Place", "Place"), ("Kind", "Kind"), ("Ch", "Channel"), ("What", "Text") })
        {
            grid.Columns.Add(new GridViewColumn { Header = header, DisplayMemberBinding = new System.Windows.Data.Binding(path) });
        }

        list.View = grid;
        void Show() => list.ItemsSource = kind.SelectedIndex <= 0 ? lines : lines.Where(l => l.Kind == (string)kind.SelectedItem).ToList();
        kind.SelectionChanged += (_, _) => Show();
        Show();
        DockPanel root = new();
        DockPanel.SetDock(kind, Dock.Top);
        root.Children.Add(kind);
        root.Children.Add(list);
        Content = root;
    }

    /// <summary>Reads the file of a midi block; null and why when it cannot be read.</summary>
    /// <param name="fullPath">The file.</param>
    public static (IReadOnlyList<MidiEventLine>? Lines, string? Error) Read(string fullPath)
    {
        try
        {
            SmfFile parsed = SmfReader.Parse(Ample.Audio.Engine.BuiltInRenderers.ReadMidiFile(fullPath), SmfLimits.Standard);
            return (MidiEventsModel.Lines(parsed), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SmfFormatException or Ample.Core.Abstractions.AmpleException)
        {
            return (null, ex.Message);
        }
    }
}
