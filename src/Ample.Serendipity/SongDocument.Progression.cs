using System.Globalization;
using System.Windows;
using System.Windows.Controls;

namespace Ample.Serendipity;

/// <summary>The tool of the piano roll that writes a chord progression into the clip.</summary>
public sealed partial class SongDocument
{
    private Button ToolsButton(Func<PianoRollView> view)
    {
        Button button = new()
        {
            Content = "Tools ▾",
            Margin = new Thickness(0, 0, 4, 0),
            Padding = new Thickness(10, 1, 10, 1),
            Height = RollBarButtonHeight,
            VerticalAlignment = VerticalAlignment.Center,
            ToolTip = "Quantize, strum, arpeggiate, chords and more, for the chosen notes",
            Focusable = false,
        };
        System.Windows.Automation.AutomationProperties.SetName(button, "Roll tools");
        button.Click += (_, _) => OpenRollTools(button, view());
        return button;
    }

    private void ArpeggiateSelection()
    {
        IReadOnlyList<ToolNote> chosen = ToolRoll.SelectedNotes;
        if (chosen.Count < 2) { StatusChanged?.Invoke("Select a chord (two or more notes) first."); return; }
        const string Hint = "Own steps: 1 is the lowest note, * the chord, . a rest, _ holds. After a step: ' octave up, comma octave down, ! accent.";
        if (ToolForm.Ask(Window.GetWindow(ToolRoll), "Arpeggiate", Hint, "Apply",
        [
            new ToolField("pattern", "Pattern", "up", [.. RollTools.ArpPresets.Select(p => (p.Steps, p.Name))]),
            new ToolField("own", "Own steps", string.Empty),
            new ToolField("rate", "Step", "0.25", [("1", "1/4"), ("0.5", "1/8"), ("0.33333333333", "1/8 triplet"), ("0.25", "1/16"), ("0.16666666667", "1/16 triplet"), ("0.125", "1/32")]),
            new ToolField("gate", "Gate %", "80"),
            new ToolField("octaves", "Octaves (up, down, random)", "1"),
            new ToolField("seed", "Seed (random)", "1"),
        ]) is not { } v) return;
        string pattern = v["own"].Trim().Length > 0 ? v["own"].Trim() : v["pattern"];
        double rate = ToolForm.Number(v, "rate", 0.25, 0.03125, 16);
        IReadOnlyList<ToolNote>? made = RollTools.ArpeggiateChords(
            chosen, pattern, rate, ToolForm.Int(v, "gate", 80, 1, 100), ToolForm.Int(v, "octaves", 1, 1, 4), ToolForm.Int(v, "seed", 1, 1, int.MaxValue / 2));
        if (made is null)
        {
            StatusChanged?.Invoke($"{pattern}: write steps such as 1 3 2 3, with a space between them.");
            return;
        }

        RollNotesChanged(RollTools.WithNotes(RollText, RollMeter, made, chosen));
        StatusChanged?.Invoke($"Arpeggiated {chosen.Count} notes into {made.Count}.");
    }

    private void AddProgression()
    {
        IReadOnlyList<ToolNote> chosen = [.. ToolRoll.SelectedNotes.OrderBy(n => n.Start)];
        double start = chosen.Count > 0 ? chosen[0].Start : 0;
        RollScale key = RollScaleNow() ?? new RollScale(0, "major");
        bool minor = key.Has((key.Root + 3) % 12) && !key.Has((key.Root + 4) % 12);
        string first = RollTools.Progressions.First(p => p.Minor == minor).Numerals;
        double bar = RollMeter.Beats(RollMeter.BarOf(start));
        if (ToolForm.Ask(Window.GetWindow(ToolRoll), "Chord progression", chosen.Count > 0 ? "From the first chosen note." : "From the first beat.", "Add",
        [
            new ToolField("root", "Key", RollScale.Roots[key.Root], [.. RollScale.Roots.Select(r => (r, r.ToUpperInvariant()))]),
            new ToolField("mode", "Mode", minor ? "minor" : "major", [("major", "major"), ("minor", "minor")]),
            new ToolField("list", "Progression", first, [.. RollTools.Progressions.Select(p => (p.Numerals, $"{(p.Minor ? "minor" : "major")}: {p.Numerals}"))]),
            new ToolField("own", "Own numerals", string.Empty),
            new ToolField("octave", "Octave", "4",
                [.. Enumerable.Range(1, 6).Select(o => (o.ToString(CultureInfo.InvariantCulture), PitchNames.Octave((o + 1) * 12).ToString(CultureInfo.InvariantCulture)))]),
            new ToolField("bars", "Bars for each chord", "1", [("0.5", "1/2"), ("1", "1"), ("2", "2"), ("4", "4")]),
            new ToolField("close", "Nearest inversions", "true", Check: true),
            new ToolField("bass", "Root an octave lower", "false", Check: true),
        ]) is not { } v) return;
        string numerals = v["own"].Trim().Length > 0 ? v["own"].Trim() : v["list"];
        bool inMinor = v["own"].Trim().Length > 0 ? v["mode"] == "minor" : RollTools.Progressions.First(p => p.Numerals == v["list"]).Minor;
        int root = ((ToolForm.Int(v, "octave", 4, 1, 6) + 1) * 12) + RollScale.Roots.ToList().IndexOf(v["root"]);
        if (RollTools.ProgressionChords(numerals, root, inMinor) is not { } chords)
        {
            StatusChanged?.Invoke($"{numerals}: write numerals such as i - VI - III - VII, with 7, maj7, 9 or dim after them.");
            return;
        }

        IReadOnlyList<ToolNote> made = RollTools.Progression(chords, start, bar * ToolForm.Number(v, "bars", 1, 0.25, 8), v["close"] == "true", v["bass"] == "true");
        RollNotesChanged(RollTools.WithNotes(RollText, RollMeter, made));
        StatusChanged?.Invoke($"Added {chords.Count} chords: {numerals}.");
    }
}
