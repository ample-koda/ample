using Ample.Tracker.Playing;

namespace Ample.Tracker.Tests;

/// <summary>Plays a song without sound and keeps what every voice does at every tick, by the names that the corpus uses
/// (tracker-tracer.mjs does the same in JavaScript). The oracle of tools/tracker-oracle gives the same lines.</summary>
internal sealed class Tracer
{
    /// <summary>The fields that belong to a channel.</summary>
    internal static readonly string[] OfChannel =
    [
        "level", "hertz", "volume", "pan", "surround", "sample", "instrument", "note", "position", "backward", "cutoff", "resonance", "filter", "new",
        "off", "volume-tick", "pan-tick", "pitch-tick",
    ];

    /// <summary>The fields that belong to the song.</summary>
    internal static readonly string[] OfSong = ["frame", "order", "pattern", "row", "tick", "pass", "speed", "tempo", "global", "voices"];

    private readonly Dictionary<string, List<double>> kept = [];

    internal Tracer(TrackerModule module, TrackerPlayOptions options, int most)
    {
        Plan = TrackerPlayer.Prepare(module, options, TrackerLimits.Default, CancellationToken.None);
        Score score = Plan.Score!;
        Engine engine = new(score, null, null, false) { EndFrame = Plan.SongFrames, Passes = Plan.Passes };
        VoiceReader reader = new(engine);
        Channels = score.Channels;
        foreach (string name in OfSong) kept[name] = [];
        foreach (string name in OfChannel)
        {
            for (int c = 1; c <= Channels; c++) kept[$"{name}/{c}"] = [];
        }

        int[] struck = new int[Channels];
        while (Ticks < most && engine.Frame < Plan.LengthFrames)
        {
            engine.BeginTick();
            if (engine.Gi[G.Ended] != 0) break;
            Keep(engine, struck);
            Ticks++;
            while (engine.Gi[G.Left] > 0)
            {
                if (engine.NextOutside <= engine.Frame) engine.StrikeInside();
                SilentMove.Go(engine, reader);
            }
        }
    }

    internal TrackerPlan Plan { get; }

    internal int Channels { get; }

    internal int Ticks { get; private set; }

    /// <summary>The value of a field at every tick; channel 0 is the song.</summary>
    internal IReadOnlyList<double> Of(int channel, string field) => kept[channel == 0 ? field : $"{field}/{channel}"];

    /// <summary>What two values may differ by.</summary>
    internal static double Near(string field, double wanted) => field switch
    {
        "level" => 1e-6,
        "hertz" => (1.0 / 16) + (Math.Abs(wanted) * 2e-6),
        _ => 0,
    };

    /// <summary>The first difference from another trace, or null when there is none.</summary>
    internal string? Difference(Tracer other)
    {
        if (Ticks != other.Ticks) return $"{Ticks} ticks and {other.Ticks}";
        foreach ((string name, List<double> values) in kept)
        {
            List<double> others = other.kept[name];
            for (int t = 0; t < Ticks; t++)
            {
                if (values[t] != others[t]) return $"{name} at tick {t}: {values[t]} and {others[t]}";
            }
        }

        return null;
    }

    private void Keep(Engine engine, int[] struck)
    {
        int[] g = engine.Gi, vi = engine.Vi;
        Put("frame", engine.Frame);
        Put("order", g[G.Order]);
        Put("pattern", g[G.Pattern]);
        Put("row", g[G.Row]);
        Put("tick", g[G.Tick]);
        Put("pass", g[G.Pass]);
        Put("speed", g[G.Speed]);
        Put("tempo", g[G.Tempo] / 10000.0);
        Put("global", g[G.GlobalVolume]);
        int voices = 0;
        for (int c = 0; c < engine.Score.Voices; c++)
        {
            int v = c * V.Size;
            if (vi[v + V.Length] != 0 && (vi[v + V.Fading] == 0 || vi[v + V.Fade] != 0)) voices++;
        }

        Put("voices", voices);
        for (int c = 0; c < Channels; c++)
        {
            int v = c * V.Size, w = c * W.Size, end = c + 1;
            bool there = vi[v + V.Length] != 0 && vi[v + V.Period] != 0;
            Put($"level/{end}", there ? engine.Vd[w + W.Level] : 0);
            Put($"hertz/{end}", there ? engine.Vd[w + W.Frequency] : 0);
            Put($"volume/{end}", vi[v + V.Volume] / 4.0);
            Put($"pan/{end}", vi[v + V.RealPan]);
            Put($"surround/{end}", vi[v + V.Surround]);
            Put($"sample/{end}", vi[v + V.Sample]);
            Put($"instrument/{end}", vi[v + V.Instr]);
            Put($"note/{end}", vi[v + V.Note]);
            Put($"position/{end}", vi[v + V.Pos]);
            Put($"backward/{end}", vi[v + V.Backward]);
            Put($"cutoff/{end}", vi[v + V.Cutoff]);
            Put($"resonance/{end}", vi[v + V.Resonance]);
            Put($"filter/{end}", vi[v + V.Filter]);
            Put($"new/{end}", vi[v + V.Struck] != struck[c] ? 1 : 0);
            Put($"off/{end}", vi[v + V.KeyOff]);
            Put($"volume-tick/{end}", vi[v + V.VolPos]);
            Put($"pan-tick/{end}", vi[v + V.PanPos]);
            Put($"pitch-tick/{end}", vi[v + V.PitchPos]);
            struck[c] = vi[v + V.Struck];
        }
    }

    private void Put(string name, double value) => kept[name].Add(value);
}
