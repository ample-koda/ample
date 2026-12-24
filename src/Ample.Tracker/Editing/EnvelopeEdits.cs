using Ample.Tracker.Text;

namespace Ample.Tracker.Editing;

/// <summary>Changes the envelopes of an instrument.</summary>
internal static class EnvelopeEdits
{
    private static readonly string[] Names = ["volume", "pan", "pitch", "filter"];

    private static TrackerEnvelope Get(TrackerInstrument i, string which) => which switch
    {
        "volume" => i.VolumeEnvelope,
        "pan" => i.PanEnvelope,
        _ => i.PitchEnvelope,
    };

    private static void Keep(EditState state, int instrument, string which, TrackerEnvelope e)
    {
        TrackerInstrument i = state.Now.Instruments[instrument - 1];
        TrackerInstrument made = which switch
        {
            "volume" => i with { VolumeEnvelope = e },
            "pan" => i with { PanEnvelope = e },
            _ => i with { PitchEnvelope = e with { IsFilter = which == "filter" && e.Points.Length > 0 } },
        };
        state.SetInstrument(instrument, made);
    }

    /// <summary>Sets a whole envelope with the text behind its name; an empty text takes it away.</summary>
    internal static void Set(EditState state, int instrument, string which, string value)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null || state.Choice("The envelope", which, Names) < 0) return;
        if (value.Trim().Length == 0)
        {
            Keep(state, instrument, which, TrackerEnvelope.None);
            return;
        }

        SectionResult? r = EditRun.Parsed(state, "instrument", $"instrument 1 {{\n{which}-envelope {value.Trim()}\n}}");
        if (r is not null) Keep(state, instrument, which, Get(r.Instrument!, which));
    }

    // A range of points after a point came in or went; null when the point was all of it.
    private static EnvelopeRange? Follow(EnvelopeRange? range, int point, int by)
    {
        if (range is null) return null;
        int start = range.Value.Start, end = range.Value.End;
        if (by > 0) return new EnvelopeRange(start >= point ? start + 1 : start, end >= point ? end + 1 : end);
        if (start == point && end == point) return null;
        return new EnvelopeRange(start > point ? start - 1 : start, end >= point ? end - 1 : end);
    }

    /// <summary>Adds, moves or deletes one point; the loop, the sustain and the release go along with their points.</summary>
    internal static void Point(EditState state, int instrument, string which, string action, int point, int tick, int value)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null || state.Choice("The envelope", which, Names) < 0 || state.Choice("The action", action, ["add", "move", "delete"]) < 0) return;
        TrackerEnvelope e = Get(i, which);
        List<EnvelopePoint> points = [.. e.Points];
        if (point < 0 || point >= points.Count + (action == "add" ? 1 : 0))
        {
            state.NotThere($"point {point} in this envelope");
            return;
        }

        if (action == "delete")
        {
            points.RemoveAt(point);
            int? release = e.ReleaseNode is null || e.ReleaseNode.Value == point ? null : e.ReleaseNode.Value > point ? e.ReleaseNode.Value - 1 : e.ReleaseNode.Value;
            // The first point stays at the start of the note.
            if (point == 0 && points.Count > 0) points[0] = points[0] with { Tick = 0 };
            Keep(state, instrument, which, points.Count == 0 ? TrackerEnvelope.None
                : e with { Points = [.. points], Loop = Follow(e.Loop, point, -1), Sustain = Follow(e.Sustain, point, -1), ReleaseNode = release });
            return;
        }

        // The tick does not fit there: the point goes where its tick belongs.
        if (action == "add" && ((point > 0 && tick < points[point - 1].Tick) || (point < points.Count && tick > points[point].Tick)))
            point = points.FindLastIndex(p => p.Tick <= tick) + 1;

        int low = point == 0 ? 0 : points[point - 1].Tick, high = point + (action == "add" ? 0 : 1) < points.Count ? points[point + (action == "add" ? 0 : 1)].Tick : ModelLimits.EnvelopeTicks;
        if (point == 0 && action == "move") high = 0;
        if (!state.Within("The value of a point", value, which == "volume" ? 0 : -32, which == "volume" ? 64 : 32)) return;
        if (!state.Within("The tick of this point", tick, low, high)) return;
        if (action == "move")
        {
            points[point] = new EnvelopePoint(tick, value);
            Keep(state, instrument, which, e with { Points = [.. points] });
            return;
        }

        if (points.Count >= ModelLimits.Points)
        {
            state.Over($"An envelope has at most {ModelLimits.Points} points.");
            return;
        }

        points.Insert(point, new EnvelopePoint(tick, value));
        int? node = e.ReleaseNode is not null && e.ReleaseNode.Value >= point ? e.ReleaseNode.Value + 1 : e.ReleaseNode;
        Keep(state, instrument, which, e with { Points = [.. points], Loop = Follow(e.Loop, point, 1), Sustain = Follow(e.Sustain, point, 1), ReleaseNode = node, On = e.On || e.Points.Length == 0 });
    }

    /// <summary>Makes an envelope of a rise, a fall to a level that is held, and a release, in ticks.</summary>
    internal static void Shape(EditState state, int instrument, string which, int attack, int decay, int sustain, int release)
    {
        TrackerInstrument? i = state.Instrument(instrument);
        if (i is null || state.Choice("The envelope", which, Names) < 0) return;
        bool volume = which == "volume";
        int low = volume ? 0 : -32, high = volume ? 64 : 32, rest = volume ? 0 : which == "filter" ? -32 : 0;
        if (!state.Within("The attack", attack, 0, 5000) || !state.Within("The decay", decay, 0, 5000) || !state.Within("The release", release, 0, 5000)) return;
        if (!state.Within("The level", sustain, low, high)) return;
        List<EnvelopePoint> points = [];
        if (attack > 0) points.Add(new EnvelopePoint(0, rest));
        points.Add(new EnvelopePoint(attack, high));
        if (decay > 0 || sustain != high) points.Add(new EnvelopePoint(attack + Math.Max(1, decay), sustain));
        int held = points.Count - 1;
        points.Add(new EnvelopePoint(points[held].Tick + Math.Max(1, release), rest));
        Keep(state, instrument, which, new TrackerEnvelope { Points = [.. points], On = true, Sustain = new EnvelopeRange(held, held) });
    }
}
