using System.Text;
using Ample.Tracker.Playing;

namespace Ample.Tracker.Notes;

/// <summary>Turns the notes of a plan into tracks of clip text.</summary>
internal static class Projection
{
    /// <summary>What one clip takes.</summary>
    private const int MostNotes = 100_000;
    private const int MostText = 4_000_000;

    internal static TrackerProjection Of(TrackerPlan plan, TrackerNoteOptions options, CancellationToken token) => Of(plan, options, null, token);

    /// <summary>The same with the notes of the plan where they are known already; null works them out.</summary>
    internal static TrackerProjection Of(TrackerPlan plan, TrackerNoteOptions options, IReadOnlyList<TrackerNoteEvent>? known, CancellationToken token)
    {
        if (options.Ppq < 1 || options.Ppq > 960_000) throw new ArgumentException("Ppq is outside 1 to 960000.");
        if (options.BeatsPerBar < 1 || options.BeatsPerBar > 64) throw new ArgumentException("BeatsPerBar is outside 1 to 64.");
        if (options.TempoTenThousandths < 0) throw new ArgumentException("TempoTenThousandths is below 0.");
        if (options.BendRange < 0 || options.BendRange > 24) throw new ArgumentException("BendRange is outside 0 to 24.");
        Score score = plan.Score ?? new Score(plan.Module, plan.Options, TrackerLimits.Default);
        NoteLosses losses = new();
        List<TempoStep> tempo = TempoOf(plan, score, losses, token);
        ClipGrid grid = new(options.Ppq, options.BeatsPerBar, options.TempoTenThousandths > 0 ? options.TempoTenThousandths : tempo[0].Tempo, score.Rate);
        List<ClipNote> notes = ClipNotes.Joined(known ?? NoteTimeline.Of(plan, token));
        return new TrackerProjection(Tracks(plan, options, grid, notes, losses, token), Steps(tempo), losses.All());
    }

    /// <summary>The tempo changes as the contract has them.</summary>
    //js-skip
    private static List<(long Frame, int TempoTenThousandths, int RowsPerBeat)> Steps(List<TempoStep> tempo)
    {
        List<(long Frame, int TempoTenThousandths, int RowsPerBeat)> all = [];
        foreach (TempoStep step in tempo) all.Add((step.Frame, step.Tempo, step.RowsPerBeat));
        return all;
    }

    //js: const projectionSteps = (tempo) => tempo.map((s) => ({ frame: s.frame, tempoTenThousandths: s.tempo, rowsPerBeat: s.rowsPerBeat }));
    /// <summary>Walks the rows for the tempo and for what notes leave out.</summary>
    private static List<TempoStep> TempoOf(TrackerPlan plan, Score score, NoteLosses losses, CancellationToken token)
    {
        List<TempoStep> steps = [];
        List<TrackerRowTime> rows = RowWalk.All(score, plan, token);
        int tempo = 0, beat = 0;
        for (int i = 0; i < rows.Count; i++)
        {
            TrackerRowTime row = rows[i];
            losses.Row(score.Module, row);
            int perBeat = score.BeatOf(row.Pattern);
            int now = ClipGrid.TempoOf(score.Profile.Tempo, row.TempoTenThousandths, row.Speed, perBeat, score.Options.TempoFactor);
            if (now == tempo && perBeat == beat) continue;
            steps.Add(new TempoStep(row.Frame, now, perBeat));
            tempo = now;
            beat = perBeat;
        }

        if (steps.Count == 0) steps.Add(new TempoStep(0, 1_250_000, 4));
        return steps;
    }

    private static List<TrackerNoteTrack> Tracks(
        TrackerPlan plan, TrackerNoteOptions options, ClipGrid grid, List<ClipNote> notes, NoteLosses losses, CancellationToken token)
    {
        Dictionary<int, TrackText> all = [];
        List<int> keys = [];
        for (int i = 0; i < notes.Count; i++)
        {
            if (i % 1024 == 0) token.ThrowIfCancellationRequested();
            ClipNote note = notes[i];
            int instrument = options.SplitByInstrument ? note.Instrument : 0, key = note.Channel * 65536 + instrument;
            if (!all.TryGetValue(key, out TrackText? track))
            {
                track = new TrackText(note.Channel, instrument);
                all[key] = track;
                keys.Add(key);
            }

            TrackerPlace place = new TrackerPlace(Channel: note.Channel);
            if (track.Count >= MostNotes || track.Length >= MostText)
            {
                losses.Add("notes over the limit of a clip", place);
                continue;
            }

            bool wide = false;
            for (int k = 0; k < note.Cents.Count; k++) wide = wide || Math.Abs(note.Cents[k]) > options.BendRange * 100;
            if (wide) losses.Add("bends over the range", place);
            string text = ClipNotes.TextOf(note, grid, options.BendRange, i % 2_000_000 + 1);
            if (track.Length + text.Length >= MostText)
            {
                losses.Add("notes over the limit of a clip", place);
                continue;
            }

            if (track.Count > 0) track.Text.Append(' ');
            track.Text.Append(text);
            track.Length += text.Length + 1;
            track.Count++;
        }

        List<TrackerNoteTrack> tracks = [];
        keys.Sort();
        foreach (int key in keys)
        {
            TrackText track = all[key];
            string name = NameOf(plan.Module, track.Channel, track.Instrument);
            tracks.Add(new TrackerNoteTrack(track.Channel, track.Instrument, name, track.Text.ToString(), options.Ppq));
        }

        return tracks;
    }

    /// <summary>What a person calls the track: the name of the instrument or the sample, or else that of the channel.</summary>
    private static string NameOf(TrackerModule module, int channel, int instrument)
    {
        string name = "";
        if (instrument > 0 && instrument <= module.Instruments.Length) name = module.Instruments[instrument - 1].Name;
        else if (instrument > 0 && module.Instruments.Length == 0 && instrument <= module.Samples.Length) name = module.Samples[instrument - 1].Name;
        else if (instrument == 0 && channel <= module.Channels.Length) name = module.Channels[channel - 1].Name;
        name = name.Trim();
        if (name.Length > 0) return name;
        return instrument > 0 ? $"Channel {channel}, instrument {instrument}" : $"Channel {channel}";
    }
}

/// <summary>From this frame on the song has this tempo.</summary>
internal readonly record struct TempoStep(long Frame, int Tempo, int RowsPerBeat);

/// <summary>The text of a track while it grows. A note over a bar line is one note here.</summary>
internal sealed class TrackText
{
    internal readonly int Channel;
    internal readonly int Instrument;
    internal readonly StringBuilder Text = new();
    internal int Count;
    internal int Length;

    internal TrackText(int channel, int instrument)
    {
        Channel = channel;
        Instrument = instrument;
    }
}
