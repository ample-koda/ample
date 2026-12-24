namespace Ample.Tracker.Notes;

/// <summary>Counts what a song does that a list of notes cannot say, over the rows that are played.</summary>
internal sealed class NoteLosses
{
    private readonly List<string> names = [];
    private readonly List<int> counts = [];
    private readonly List<TrackerPlace> places = [];

    /// <summary>One more of a kind.</summary>
    internal void Add(string what, TrackerPlace place)
    {
        int at = names.IndexOf(what);
        if (at < 0)
        {
            names.Add(what);
            counts.Add(1);
            places.Add(place);
            return;
        }

        counts[at]++;
    }

    /// <summary>The list, in the order the kinds were met.</summary>
    internal List<TrackerLoss> All()
    {
        List<TrackerLoss> all = [];
        for (int i = 0; i < names.Count; i++) all.Add(new TrackerLoss("AMP7072", names[i], counts[i], places[i], true));
        return all;
    }

    /// <summary>Looks at every cell of a row that is played.</summary>
    internal void Row(TrackerModule module, TrackerRowTime time)
    {
        if (time.Pattern < 0 || time.Pattern >= module.Patterns.Length) return;
        TrackerPattern pattern = module.Patterns[time.Pattern];
        if (time.Row >= pattern.Rows) return;
        for (int c = 1; c <= pattern.Channels; c++)
        {
            TrackerCell cell = pattern.Cells[time.Row * pattern.Channels + c - 1];
            string what = OfVolume(cell), more = OfEffect(cell);
            if (TrackerNote.IsParameter(cell.Note))
            {
                what = "plugin parameters";
                more = "";
            }

            TrackerPlace place = new TrackerPlace(Order: time.Order, Pattern: time.Pattern, Row: time.Row, Channel: c);
            if (what.Length > 0) Add(what, place);
            if (more.Length > 0 && more != what) Add(more, place);
        }
    }

    private const string Offsets = "starts inside a sample";
    private const string Volumes = "changes of volume inside a note";
    private const string Pans = "changes of pan inside a note";
    private const string Macros = "filter and MIDI macros";

    private static string OfVolume(TrackerCell cell)
    {
        switch (cell.VolumeCommand)
        {
            case VolumeCommand.Volume:
                return TrackerNote.IsNote(cell.Note) ? "" : Volumes;
            case VolumeCommand.Panning:
                return TrackerNote.IsNote(cell.Note) ? "" : Pans;
            case VolumeCommand.SlideUp:
            case VolumeCommand.SlideDown:
            case VolumeCommand.FineUp:
            case VolumeCommand.FineDown:
                return Volumes;
            case VolumeCommand.PanLeft:
            case VolumeCommand.PanRight:
                return Pans;
            case VolumeCommand.Cue:
                return Offsets;
            default:
                return "";
        }
    }

    private static string OfEffect(TrackerCell cell)
    {
        bool note = TrackerNote.IsNote(cell.Note);
        switch (cell.Effect)
        {
            case TrackerEffect.Offset:
                return Offsets;
            case TrackerEffect.VolumeSlide:
            case TrackerEffect.TonePortamentoVolumeSlide:
            case TrackerEffect.VibratoVolumeSlide:
            case TrackerEffect.Tremolo:
            case TrackerEffect.Tremor:
            case TrackerEffect.ChannelVolumeSlide:
            case TrackerEffect.GlobalVolume:
            case TrackerEffect.GlobalVolumeSlide:
                return Volumes;
            case TrackerEffect.Volume:
            case TrackerEffect.ChannelVolume:
                return note ? "" : Volumes;
            case TrackerEffect.Retrigger:
                return cell.Param >= 16 ? Volumes : "";
            case TrackerEffect.PanningSlide:
            case TrackerEffect.Panbrello:
                return Pans;
            case TrackerEffect.Panning8:
                return note ? "" : Pans;
            case TrackerEffect.Macro:
            case TrackerEffect.MacroSmooth:
                return Macros;
            case TrackerEffect.EnvelopePosition:
                return "jumps in an envelope";
            case TrackerEffect.ModExtended:
                return OfModExtended(cell.Param >> 4, note);
            case TrackerEffect.S3mExtended:
                return OfS3mExtended(cell.Param, note);
            default:
                return "";
        }
    }

    private static string OfModExtended(int sub, bool note)
    {
        if (sub == 10 || sub == 11) return Volumes;
        if (sub == 8) return note ? "" : Pans;
        return sub == 15 ? "changes of the sample itself" : "";
    }

    private static string OfS3mExtended(int param, bool note)
    {
        int sub = param >> 4;
        if (sub == 8) return note ? "" : Pans;
        if (sub == 10) return Offsets;
        if (param == 0x9F || param == 0x9E) return "changes of direction in a sample";
        return param == 0x91 ? "surround" : "";
    }
}
