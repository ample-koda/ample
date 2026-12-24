using Ample.Audio.Streaming;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>What a channel plays, gathered for the streaming twin instead of mixed (see <c>RenderChannel</c>).</summary>
internal sealed class ChannelPlan
{
    /// <summary>Gets the hits of a tone, drum, loop, sample-set or strum channel, in the order Build adds them.</summary>
    public List<ToneHit> Hits { get; } = [];

    public List<object> GmNotes { get; set; } = [];

    public List<object> GmDrumNotes { get; set; } = [];

    public List<MidiPerformanceEvent> Performance { get; set; } = [];

    public HashSet<int> WindowBars { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether a note of the channel bends (Build bends the finished channel).</summary>
    public bool Bent { get; set; }

    public DelayLlama.Settings? LlamaSettings { get; set; }

    public List<DelayLlama.Note> LlamaNotes { get; set; } = [];

    public double[]? LlamaBend { get; set; }
}

internal sealed partial class SequencerRenderer
{
    /// <summary>
    /// The streaming twin of a sequencer block: every channel is gathered as Build plays it (<see cref="RenderChannel"/> with a plan) and played live, then summed in
    /// Build's order. Everything that reads files or renders (sample sets, soundfonts, the dry pass of a gm channel) is done here, off the audio thread.
    /// </summary>
    /// <param name="request">The request as Build makes it (the block, its template, the timing, the seed, the project).</param>
    /// <param name="lane">0 for the main output (mix), 1 to 8 for a lane.</param>
    /// <param name="measures">What the dry passes of soundfont twins learned before, or null.</param>
    /// <returns>The twin, or null when Build refuses the block (its take says why).</returns>
    internal static IStreamingInstrument? TwinOf(RenderRequest request, int lane, TwinMeasures? measures)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            string Value(string name) => request.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') ?? request.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
            string? embedded = request.Block.Parameters.FirstOrDefault(p => p.Name == "sequence")?.Value;
            string text;
            if (!string.IsNullOrWhiteSpace(embedded)) text = embedded;
            else
            {
                string file = Value("file");
                if (file.Length == 0) return null;
                string path = EngineFiles.Resolve(request.ProjectRoot, file);
                if (!File.Exists(path)) return null;
                text = File.ReadAllText(path);
            }

            SequenceFile seq = SequenceFile.Parse(text);
            IReadOnlyDictionary<int, string[]> lanes = seq.ParseLanes(Value("lanes"));
            if (lane > 0 && !lanes.ContainsKey(lane)) return null;
            int length = request.BarCount * request.SamplesPerBar;
            bool floating = InstrumentOut.Floats("sequencer", request);
            bool anySolo = seq.Channels.Any(c => c.Get("solo") == "on");
            SeqChannel[] playing =
            [
                .. seq.Channels.Where(c => c.Get("mute") != "on" && (!anySolo || c.Get("solo") == "on") && (lane == 0 || lanes[lane].Contains(c.Name))),
            ];
            StereoProbe probe = new();
            RenderRequest first = request with { SampleChannel = 1, Probe = probe };
            Dictionary<string, SequenceSource> shared = new(StringComparer.Ordinal);
            SequenceSource[] one = new SequenceSource[playing.Length];
            for (int k = 0; k < playing.Length; k++)
            {
                ChannelPlan plan = new();
                RenderChannel(first, seq, playing[k], length, new Dictionary<string, short[]>(StringComparer.Ordinal), floating, CancellationToken.None, plan);
                if (SourceOf(first, seq, playing[k], plan, 1, length, floating, shared, probe, measures) is not { } made) return null;
                one[k] = made;
            }

            // Build joins the two passes of the main output only (SampledInstruments.Stereo): a lane is the first pass as it is
            bool stereoPass = probe.Seen && lane == 0;
            SequenceSource?[] two = new SequenceSource?[playing.Length];
            if (stereoPass)
            {
                RenderRequest second = request with { SampleChannel = 2, Probe = probe };
                for (int k = 0; k < playing.Length; k++)
                {
                    ChannelPlan plan = new();
                    RenderChannel(second, seq, playing[k], length, new Dictionary<string, short[]>(StringComparer.Ordinal), floating, CancellationToken.None, plan);
                    if (SourceOf(second, seq, playing[k], plan, 2, length, floating, shared, probe, measures) is not { } made) return null;
                    two[k] = made;
                }
            }

            SequenceChannelTwin[] channels = [.. playing.Select((c, k) =>
            {
                int gain = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(c.Get("vol"), 0), -6000, 1200));
                int pan = Math.Clamp(Decibels.Hundredths(c.Get("pan"), 0), -(PanTable.Range * 100), (PanTable.Range * 100));
                return new SequenceChannelTwin(c.Name, one[k], two[k], (long)gain * PanTable.LeftGainCenti(pan) >> 15, (long)gain * PanTable.RightGainCenti(pan) >> 15);
            })];
            int master = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(Value("gain"), 0), -6000, 1200));
            return new SequencerStream(channels, stereoPass, floating, master, lane, length);
        }
        catch (AmpleException)
        {
            return null;   // Build refuses the block too: its take says why
        }
        catch (IOException)
        {
            return null;
        }
    }

    // what one channel plays from in one pass, or null when a part of it has no twin
    private static SequenceSource? SourceOf(
        RenderRequest r, SequenceFile seq, SeqChannel channel, ChannelPlan plan, int pass, int length, bool floating, Dictionary<string, SequenceSource> shared, StereoProbe probe,
        TwinMeasures? measures)
    {
        if (channel.Type == "llama")
        {
            if (shared.TryGetValue(channel.Name, out SequenceSource? known)) return known;
            LlamaStream voice = LlamaStream.OfChannel(r with { Seed = r.Seed ^ LlamaSeed(channel.Name) }, plan.LlamaSettings!, plan.LlamaNotes, plan.LlamaBend, length);
            return shared[channel.Name] = new LlamaChannelSource(voice);
        }

        if (plan.Bent)
        {
            // the pitch bend works on the whole channel (a spectral shift): Build's channel is made once here and played
            ChannelBuf whole = RenderChannel(r, seq, channel, length, new Dictionary<string, short[]>(StringComparer.Ordinal), floating, CancellationToken.None);
            return new BufferSource(whole.Narrow, whole.Floats ?? whole.Wide);
        }

        if (channel.Type != "gm") return new HitsSource(plan.Hits);
        if (!shared.TryGetValue(channel.Name, out SequenceSource? gm))
        {
            GmPart? notes = GmPartOf(r, channel, plan, plan.GmNotes, drum: false, length, floating, measures, out bool okNotes);
            GmPart? drums = GmPartOf(r, channel, plan, plan.GmDrumNotes, drum: true, length, floating, measures, out bool okDrums);
            if (!okNotes || !okDrums) return null;
            GmChannelSource both = new(notes, drums);
            if (both.Stereo) probe.Seen = true;
            gm = shared[channel.Name] = new GmHolder(both);
        }

        return new GmPassSource(((GmHolder)gm).Channel, pass - 1);
    }

    private static GmPart? GmPartOf(
        RenderRequest r, SeqChannel channel, ChannelPlan plan, List<object> notes, bool drum, int length, bool floating, TwinMeasures? measures, out bool ok)
    {
        ok = true;
        if (notes.Count == 0) return null;
        byte[] json = GmNotesJson(notes, plan.Performance);
        RenderRequest sixteen = floating ? r : r with { FloatTakes = false, FloatAll = false };
        RenderRequest request = sixteen with
        {
            Block = GmBlockOf(channel, drum, r.Block),
            ActiveBars = plan.WindowBars,
            Inputs = new Dictionary<string, byte[]> { ["notes"] = json },
            PerformanceEvents = plan.Performance.Count > 0 ? [.. plan.Performance.OrderBy(e => e.Sample)] : null,
        };
        SoundFontStream? stream = StreamingInstruments.SoundFontOf(request, json, length, measures);
        if (stream is null)
        {
            ok = false;
            return null;
        }

        return new GmPart(stream);
    }

    /// <summary>Keeps the gm parts of a channel for the second pass.</summary>
    private sealed class GmHolder(GmChannelSource channel) : SequenceSource
    {
        public GmChannelSource Channel { get; } = channel;

        public override int Narrow(long frame) => 0;

        public override double Wide(long frame) => 0;

        public override void Skip(long frame)
        {
        }
    }
}
