using System.Text.Json.Nodes;
using Ample.Audio.Engine.Sfz;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Engine;

/// <summary>
/// The sampler block: one WAV file of the project played on the notes it receives, moved up or down in pitch from a root note (the note at which the file sounds as recorded).
/// A <c>oneshot</c> sample plays to its end whatever the note length; a <c>hold</c> sample is cut with a short fade when the note ends.
/// A block with sections is the sampler 2.0: a part of the file, forwards or backwards, and an amplitude envelope per note.
/// </summary>
internal sealed class OneShotSamplerRenderer : IBlockRenderer
{
    public string BlockType => "sampler";

    public string Id => "builtin.sampler";

    public string Version => "3";

    public async ValueTask<IReadOnlyList<RenderOutput>> RenderAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        IReadOnlyList<RenderOutput> made = await PlayAsync(r, cancellationToken).ConfigureAwait(false);
        bool whole = r.Probe is null && r.SampleChannel == 0 && r.PanSide == 0;   // not one side of it
        return whole && ControlWarnings(r) is { Count: > 0 } said
            ? [.. made, new RenderOutput("warnings", System.Text.Encoding.UTF8.GetBytes(string.Join('\n', said)))]
            : made;
    }

    // what the <control> of the SFZ file of a 2.0 sampler asks and does not get
    private static IReadOnlyList<string> ControlWarnings(RenderRequest r)
    {
        if (r.Block.Sections.Count == 0) return [];
        SamplerPatch two = SynthPatchReader.ReadSampler(r.Block.Name, r.Block.Sections, r.Template.Sections, SampleMath.Of(r), r.BaseTempo, (int)r.BaseBeats);
        if (two.Sfz is not { } sfz) return [];
        string root = r.ProjectRoot ?? string.Empty, path = SampleSet.ResolveFolder(root, r.AmpleRoot, sfz);
        if (!File.Exists(path)) return [];
        return ReadSfz(r, path, sfz, 0).ControlWarnings;
    }

    // the SFZ file of the sfz section, in the reading of the block (SfzKeys)
    private static Sfz.SfzReader.Result ReadSfz(RenderRequest r, string path, string sfz, int channel)
    {
        string jail = SampleSet.JailRoot(r.ProjectRoot ?? string.Empty, r.AmpleRoot, sfz);
        bool project = !sfz.StartsWith("pack:", StringComparison.Ordinal);
        return Sfz.SfzReader.Read(path, r.SampleRate, channel, false, jail, project, SfzKeys.ReadingOf(r.Block));
    }

    private ValueTask<IReadOnlyList<RenderOutput>> PlayAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        r = r with { Stop = cancellationToken };
        // sampler 2.0 with a pan: one pass for each side of the output, the pan gains in the voice
        if (r.Probe is null && r.SampleChannel == 0 && r.PanSide == 0 && Panned(r)) return PannedAsync(r, cancellationToken);
        // a stereo file is played once per channel and the two renders are joined (A02)
        if (r.Probe is null && r.SampleChannel == 0) return SampledInstruments.Stereo(r, pass => PlayAsync(pass, cancellationToken));
        if (InstrumentOut.Floats("sampler", r))
        {
            // ample 3: the hits added without a clip, a float take
            return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", InstrumentOut.Hits(r.BarCount * r.SamplesPerBar, HitsOf(r), null, 0, r.SampleRate, r.Stop))]);
        }

        short[] buffer = new short[r.BarCount * r.SamplesPerBar];
        ToneHit.AddInto(buffer, HitsOf(r), r.Stop);
        return ValueTask.FromResult<IReadOnlyList<RenderOutput>>([new RenderOutput("audio", Wav.Encode(buffer, r.SampleRate, cancellationToken))]);
    }

    // a 2.0 sampler with a pan or an amp.pan route
    internal static bool Panned(RenderRequest r)
    {
        if (r.Block.Sections.Count == 0) return false;
        SamplerPatch two = SynthPatchReader.ReadSampler(r.Block.Name, r.Block.Sections, r.Template.Sections, SampleMath.Of(r), 120, (int)r.BaseBeats);
        if (two.Pan != 0 || (two.Zones?.Any(z => z.Pan != 0) ?? false) || (two.Voice?.Mods.Any(m => m.Destination == "amp.pan") ?? false)) return true;
        if (two.Sfz is not { } sfz) return false;
        string root = r.ProjectRoot ?? string.Empty;
        string path = SampleSet.ResolveFolder(root, r.AmpleRoot, sfz);   // pack: names a file of an installed pack, anything else a path in the project
        return File.Exists(path) && ReadSfz(r, path, sfz, 0).Instrument.Regions
            .Any(region => region.Pan != 0 || (region.Two?.Voice?.Mods.Any(m => m.Destination == "amp.pan") ?? false));
    }

    private async ValueTask<IReadOnlyList<RenderOutput>> PannedAsync(RenderRequest r, CancellationToken cancellationToken)
    {
        StereoProbe probe = new();
        IReadOnlyList<RenderOutput> left = await PlayAsync(r with { PanSide = 1, SampleChannel = 1, Probe = probe }, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<RenderOutput> right = await PlayAsync(r with { PanSide = 2, SampleChannel = 2, Probe = probe }, cancellationToken).ConfigureAwait(false);
        RenderOutput a = left.First(o => o.Role == "audio"), b = right.First(o => o.Role == "audio");
        byte[] joined = SampledInstruments.JoinPasses(a.Data, b.Data);
        return [.. left.Select(o => o.Role == "audio" ? o with { Data = joined } : o)];
    }

    /// <summary>
    /// The notes of the sampler in the order the take adds them (W21): the file of the channel the request plays, moved to each note's pitch. A stereo file
    /// tells the request's probe, as the render does.
    /// </summary>
    /// <param name="r">The request (one channel of the file: 0 the mono mix, 1 left, 2 right).</param>
    /// <returns>The hits; none when the block is off.</returns>
    internal static List<ToneHit> HitsOf(RenderRequest r) => HitsOf(r, out _);

    /// <summary>The notes of the sampler, and what a live note needs of it.</summary>
    /// <param name="r">The request.</param>
    /// <param name="live">What a live note needs: the file, its root, the hold mode, the fade and the gain; null when the block is off.</param>
    /// <returns>The hits.</returns>
    internal static List<ToneHit> HitsOf(RenderRequest r, out LiveSample? live)
    {
        live = null;
        string Text(string name) => r.Block.Parameters.FirstOrDefault(p => p.Name == name)?.Value.Trim().Trim('"') is { Length: > 0 } v
            ? v
            : r.Template.Parameters.GetValueOrDefault(name) ?? string.Empty;
        int Number(string name, int fallback) => AudioEffects.Read(Text(name), fallback);
        List<ToneHit> hits = [];
        if (Text("enabled") == "off") return hits;
        long total = (long)r.BarCount * r.SamplesPerBar;
        bool blockHold = Text("mode") == "hold";
        // the old sound: the tie is ignored and every piece strikes again; an ample 1 song that does not say ties plays it (as 0.1.32)
        bool restrike = TieJoin.Restrikes(r);
        // sampler 2.0: the block has sections; without them nothing below differs from 1.x
        SamplerPatch? two = r.Block.Sections.Count > 0 ? SynthPatchReader.ReadSampler(
            r.Block.Name, r.Block.Sections, r.Template.Sections, SampleMath.Of(r), r.BaseTempo, (int)r.BaseBeats) : null;
        // only the 2.0 reads controllers (a source of its matrix, a move of an envelope)
        CcLanes? cc = two is not null && r.Inputs.TryGetValue("notes", out byte[]? controlBytes)
            ? CcLanes.Read(controlBytes, r.FirstBar, r.SamplesPerBar, r.SampleRate, (int)Math.Min(total, int.MaxValue))
            : null;
        List<Zone> zones = two?.Zones is not null || two?.Sfz is not null ? ZonesOf(r, two) : [SingleZone(r, Text, Number, two)];
        int fade = Math.Max(1, Fine.Samples(Math.Clamp(Decibels.Hundredths(Text("release"), 3000), 100, 200000), r.SampleRate));
        // a curve on the release (auto, lfo or env) is read at each note's start ("follows": "note"), in the units and clamp of the fixed value
        long origin = (long)(r.FirstBar - 1) * r.SamplesPerBar;
        int FadeAt(long at) => CurveReader.PerSampleFrom(Text("release"), r.SamplesPerBar, r.SampleRate, Math.Max(0, origin + at), 1, 1, 2000) is { } c
            ? Math.Max(1, Fine.Samples(Math.Clamp((int)Math.Round(c[0] * 100), 100, 200000), r.SampleRate))
            : fade;
        int gain = FixedAudio.GainFromCentiDb(Math.Clamp(Decibels.Hundredths(Text("gain"), 0), -3600, FixedAudio.WideMaxDb * 100));
        // what a new note does to the notes before it (voice { new-note duplicate }): known when every note is, so the hits are made after the last one
        VoiceRules? rules = two?.Rules;
        List<Struck> played = [];
        VoiceTuning? tuning = two is null ? null : VoiceTuning.Load(r.ProjectRoot, r.Block.Name, two.TuningFile, two.TuningRoot);
        // the notes that were struck, to join the pieces of a tied note: Note is the first piece, Made makes the hit again with the expression of that piece
        List<(int Index, long Start, short[] Pitched, long NoteGain, int Pitch, long End, int Velocity, int Note, HitMaker Made)> struck = [];
        List<int> groups = [];   // the choke group of each hit
        HashSet<int> releasedNotes = [];
        List<(int Index, long Start, short[] Pitched, long NoteGain, int Pitch, long End, int Velocity, int Note, HitMaker Made)> allStruck = [];
        JsonObject notes = r.Inputs.TryGetValue("notes", out byte[]? bytes) && JsonNode.Parse(bytes) is JsonObject parsed ? parsed : [];
        // the span of each note, to tell a first note (nothing else sounds as it starts) from a legato one (another note still sounds)
        List<(long Start, long End)> spans = [.. (notes["notes"] as JsonArray ?? []).OfType<JsonObject>().Select(n => SpanOf(r, n))];
        int[] heads = restrike ? [.. Enumerable.Range(0, spans.Count)] : TieHeads([.. (notes["notes"] as JsonArray ?? []).OfType<JsonObject>()], spans);
        List<(int Index, long Start, short[] Pitched, long NoteGain, int Pitch, long End, int Velocity, int Note, HitMaker Made)> zoneStruck = [];
        long shapedFrames = 0;   // the frames of the shaped and looped notes, reserved before each one is made (SamplerVoice.MaxShapedFrames)
        foreach ((Zone zone, int zoneIndex) in zones.Select((z, i) => (z, i)))
        {
            if (zone.IsRelease) continue;
            bool hold = blockHold && !zone.OneShot;
            int matched = 0;
            short[] sample = zone.Sample;
            int root = zone.Root;
            short[][]? slices = two?.Slices is { } cut ? Slice(sample, cut, r.SampleRate, zone.Onsets) : null;
            if (two?.Slices is { } sliced) root = sliced.FirstKey;   // a slice is played by its key: the distance from the first key picks it
            Dictionary<(double Cents, int Skip, int Slice), short[]> shifted = [];
            struck.Clear();
            foreach ((JsonObject note, int noteIndex) in (notes["notes"] as JsonArray ?? []).OfType<JsonObject>().Select((n, i) => (n, i)))
            {
                int bar = note["bar"]?.GetValue<int>() ?? 1;
                if (bar < r.FirstBar || bar >= r.FirstBar + r.BarCount)
                {
                    continue;
                }

                // a piece that goes on with a note struck before it is no new note: it takes no turn of a round robin and no new random pick,
                // it lengthens the note where this zone struck it and is silent in every other zone
                if (heads[noteIndex] != noteIndex)
                {
                    int head = struck.FindLastIndex(s => s.Note == heads[noteIndex]);
                    if (head >= 0)
                    {
                        (int index, long firstStart, short[] firstPitched, long firstGain, int pitch, _, int firstVelocity, int first, var firstMade) = struck[head];
                        long end = spans[noteIndex].End;
                        struck[head] = (index, firstStart, firstPitched, firstGain, pitch, end, firstVelocity, first, firstMade);
                        if (blockHold && !zone.OneShot && rules is null)
                            hits[index] = firstMade(firstStart, firstPitched, firstGain, end - firstStart, pitch, firstVelocity, long.MaxValue);
                    }

                    continue;
                }

                int semitones = Math.Clamp((note["pitch"]?.GetValue<int>() ?? root) - root, -36, 36);
                if (slices is not null && (note["pitch"]?.GetValue<int>() ?? root) is var key && (key < root || key >= root + slices.Length)) continue;
                short[] whole = slices is null ? sample : slices[semitones];
                int velocity = Math.Clamp(note["velocity"]?.GetValue<int>() ?? 96, 1, 127);
                int rawKey = note["pitch"]?.GetValue<int>() ?? zone.Root;
                if (rawKey < zone.KeyLo || rawKey > zone.KeyHi || velocity < zone.VelLo || velocity > zone.VelHi) continue;
                // round robin (the zones of a set take turns) and a random pick (lorand, hirand of the seeded random of the note)
                if (matched++ % zone.SeqLength + 1 != zone.SeqPos && zone.SeqLength > 1) continue;
                if (zone.RandLo > 0 || zone.RandHi < 1)
                {
                    double pick = ModSources.Random(r.Seed, noteIndex);
                    if (pick < zone.RandLo || (pick >= zone.RandHi && zone.RandHi < 1)) continue;
                }

                decimal beat = note["beat"] is JsonValue b && b.TryGetValue(out decimal bd) ? bd : 0m;
                decimal beats = note["beats"] is JsonValue l && l.TryGetValue(out decimal ld) ? ld : 1m;
                long start = ((long)(bar - r.FirstBar) * r.SamplesPerBar) + (long)(beat * r.SamplesPerBar / r.BeatsPerBarDecimal);
                double cents = two is null ? semitones * 100 : slices is null ? Cents(two, semitones, velocity, zone.Tune, tuning, root) : SliceCents(two);
                int skip = two is null ? 0 : Skip(two, velocity, r.SampleRate, whole.Length);
                if (!shifted.TryGetValue((cents, skip, slices is null ? 0 : semitones), out short[]? pitched))
                {
                    short[] source = skip > 0 ? whole[skip..] : whole;
                    shifted[(cents, skip, slices is null ? 0 : semitones)] = pitched = Moved(source, cents, two, r.SampleRate);
                }

                int noteSamples = Math.Max(1, (int)(beats * r.SamplesPerBar / r.BeatsPerBarDecimal));
                if (zone.Trigger is "first" or "legato")
                {
                    bool otherSounds = spans.Where((span, index) => index != noteIndex && span.Start < start && span.End > start).Any();
                    if (otherSounds == (zone.Trigger == "first")) continue;
                }

                // an SFZ region with its own sound: its amplifier envelope, filter, LFOs and velocity response replace the ones of the block
                SamplerVoiceSpec? voiceSpec = SamplerVoice.Of(zone.Voice?.Voice, two?.Voice);
                if (r.Span is not null && voiceSpec is not null) voiceSpec = voiceSpec with { Lfos = RenderClock.OnClock(voiceSpec.Lfos, r.Span, r.FreeOnSong) };
                EnvelopeSpec? zoneAmp = zone.Voice?.Amp ?? two?.Amp;
                long noteGain = zone.Voice?.VelGain is { } velGain ? ((long)velGain[velocity] * gain >> 15) * zone.Gain >> 15 : ((long)velocity * gain / 127 * zone.Gain) >> 15;
                // the expression marks of the note: x, y, pressure and timbre are sources of the matrix, the gain (tenths of a dB) scales the note
                int noteX = note["x"]?.GetValue<int>() ?? 0, noteY = note["y"]?.GetValue<int>() ?? 0, notePressure = note["pressure"]?.GetValue<int>() ?? 0;
                int noteTimbre = note["timbre"]?.GetValue<int>() ?? 50, noteTenths = note["gain"]?.GetValue<int>() ?? 0;
                ExpressionCurves? noteCurves = SynthRenderer.CurvesOf(note["curves"] as JsonObject);
                if (noteTenths != 0) noteGain = (long)Math.Round(noteGain * EngineMath.Exp10(noteTenths / 200.0));

                // 2.0: a oneshot note never closes the gate of its envelope; a hold note closes it where the note ends, and the release sounds after that
                // the controllers that move a time, a sustain or a level of an envelope are read at the start of the note
                IReadOnlyList<EnvMove>? envMoves = zone.Voice?.EnvMoves;
                double CcAtStart(long at, int number, double smoothMs) => number == EnvMove.VelocityController
                    ? velocity / 127.0
                    : cc?.Smoothed(number, at, zone.Voice?.CcDefaults is { } d && d.TryGetValue(number, out double v) ? v : 0, smoothMs, r.SampleRate)
                    ?? (zone.Voice?.CcDefaults is { } e && e.TryGetValue(number, out double w) ? w : 0);
                EnvelopeSpec? AmpAt(long at) => zoneAmp is not null && envMoves is not null ? EnvMove.Adjust(zoneAmp, envMoves, (n, ms) => CcAtStart(at, n, ms)) : zoneAmp;
                SamplerVoiceSpec? SpecAt(long at) => voiceSpec is not null && envMoves is not null ? EnvMove.Adjust(voiceSpec, envMoves, (n, ms) => CcAtStart(at, n, ms)) : voiceSpec;
                // a loop that is bent reads faster than the recorded pitch: it is made that much longer so it still loops when the note is let go
                double BendOf(long at) => two is not null && (r.PanSide != 0 || voiceSpec is { Active: true } || noteCurves is not null) ? SamplerVoice.BendFactor(SpecAt(at), noteCurves) : 1;
                // from ample 3 on a held note is costed and shaped only as far as its hit can hear it (SamplerVoice.Heard, #2443): the same samples, far fewer frames
                short[] Shaped(long at, short[] from, long noteLength, int notePitch, int noteVelocity, bool held) => two is not null && (r.PanSide != 0 || voiceSpec is { Active: true } || noteCurves is not null)
                    ? ShapedHeard(at, r.AmpleVersion >= 3 ? SamplerVoice.Heard(from, held ? Math.Max(1, noteLength) : long.MaxValue, AmpAt(at), r.SampleRate) : from,
                        noteLength, notePitch, noteVelocity, held)
                    : from;
                short[] ShapedHeard(long at, short[] heard, long noteLength, int notePitch, int noteVelocity, bool held) =>
                    SamplerVoice.Shape(
                        Reserved(heard, SamplerVoice.WorstLength(heard.Length, SamplerVoice.Bends(SpecAt(at), noteCurves))),
                        SpecAt(at) ?? SamplerVoiceSpec.Empty, r.SampleRate, notePitch, noteVelocity, held ? Math.Max(1, noteLength) : long.MaxValue, at,
                        r.SampleRate * 60.0 * r.BeatsPerBar / r.SamplesPerBar, (int)r.BaseBeats, r.PanSide, r.Probe?.Seen ?? false, Math.Clamp(two.Pan + zone.Pan, -1, 1),
                        noteX / 100.0, noteY / 100.0, notePressure / 100.0, (noteTimbre - 50) / 50.0, noteCurves, cc, r.FreeStart(0));
                short[] Reserved(short[] part, long frames)
                {
                    shapedFrames = SamplerVoice.Reserve(shapedFrames, frames);
                    return part;
                }

                // off: the frame after the start a new note lets this one go at (long.MaxValue for none), also a one-shot
                ToneHit Made(long at, short[] from, long level, long writtenLength, int notePitch, int noteVelocity, long off)
                {
                    long noteLength = Math.Min(writtenLength, off);
                    bool held = hold || off != long.MaxValue;
                    if (two is null)
                        return new SamplerHit(at, from, hold ? (int)Math.Min(from.Length, Math.Max(1, noteLength)) : from.Length, level, hold, FadeAt(at), notePitch);
                    SampleLoopSpec? loop = zone.Loop ?? two.Loop;
                    if (loop is null && two.SustainLoop is null)
                    {
                        return new EnvelopeSamplerHit(
                            at, Shaped(at, from, noteLength, notePitch, noteVelocity, held), level, AmpAt(at)!, held ? Math.Max(1, noteLength) : long.MaxValue, r.SampleRate,
                            noteVelocity, notePitch);
                    }

                    double loopCents = slices is null ? Cents(two, notePitch - root, noteVelocity, zone.Tune, tuning, root) : SliceCents(two);
                    long longest = (long)Math.Ceiling(noteLength * BendOf(at)), room = (long)Math.Ceiling((total - at) * BendOf(at));
                    short[] part = Reserved(Skipped(slices is null ? sample : slices[notePitch - root], two, r, noteVelocity), longest);
                    short[] looped = Looped(part, loop, AmpAt(at)!, r, two, loopCents, longest, room);
                    return new EnvelopeSamplerHit(
                        at, Shaped(at, looped, noteLength, notePitch, noteVelocity, true), level, AmpAt(at)!, Math.Max(1, noteLength), r.SampleRate, noteVelocity, notePitch);
                }

                if (start < total)
                {
                    struck.Add((hits.Count, start, pitched, noteGain, root + semitones, start + noteSamples, velocity, noteIndex, Made));
                    if (rules is null)
                    {
                        hits.Add(Made(start, pitched, noteGain, noteSamples, root + semitones, velocity, long.MaxValue));
                    }
                    else
                    {
                        hits.Add(new SamplerHit(start, [], 0, 0, false, 1, root + semitones));   // its place in the order; the hit comes after the last note
                        played.Add(new Struck(hits.Count - 1, noteIndex, zoneIndex, note["channel"]?.GetValue<int>() ?? 0, rawKey, hold));
                    }

                    groups.Add(zone.Group);
                }
            }

            // a release sounds once for a note, however many attack zones (layers) answered it
            allStruck.AddRange(struck.Where(s => releasedNotes.Add(s.Note)));
            zoneStruck.AddRange(struck);
        }

        if (rules is not null)
        {
            VoiceMeetings meetings = new(rules, played.Select(n => (n.Channel, n.Key, n.Zone, spans[n.Note].Start)));
            int cutFade = Math.Max(1, (int)Math.Round(VoiceEngine.DeclickMs * r.SampleRate / 1000.0)), fadeOut = (int)Math.Round(rules.FadeOutMs * r.SampleRate / 1000.0);
            Dictionary<int, long> ends = [];   // where the key of a hit is let go; -1 for a hit that a new note silences before that
            for (int i = 0; i < played.Count; i++)
            {
                Struck n = played[i];
                (int index, long start, short[] pitched, long noteGain, int pitch, long end, int velocity, _, HitMaker made) = zoneStruck[i];
                long length = n.Hold ? end - start : spans[n.Note].End - spans[n.Note].Start;
                (long off, long cut, long fadeFrom) = meetings.Of(n.Channel, n.Key, n.Zone, start);
                ToneHit hit = made(start, pitched, noteGain, length, pitch, velocity, off == long.MaxValue ? off : off - start);
                if (fadeFrom != long.MaxValue && fadeFrom - start < hit.Total) hit = new ChokedHit(hit, (int)(fadeFrom - start), fadeOut);
                if (cut != long.MaxValue && cut - start < hit.Total) hit = new ChokedHit(hit, (int)(cut - start), cutFade);
                hits[index] = hit;
                long letGo = Math.Min(end, off);
                ends[index] = Math.Min(cut, fadeFrom) < letGo ? -1 : letGo;
            }

            allStruck = [.. allStruck.Where(s => ends[s.Index] >= 0).Select(s => s with { End = ends[s.Index] })];
        }

        if (two is not null && groups.Any(g => g > 0)) GroupChoke(hits, groups, zones, two.ChokeFadeMs, r.SampleRate);
        if (two is not null) Choke(hits, r, two);
        foreach (Zone zone in zones.Where(z => z.IsRelease))
        {
            foreach ((int _, long _, short[] _, long noteGain, int pitch, long end, int velocity, _, _) in allStruck)
            {
                if (end >= total || pitch < zone.KeyLo || pitch > zone.KeyHi || velocity < zone.VelLo || velocity > zone.VelHi) continue;
                double cents = Math.Clamp(((pitch - zone.Root) * 100) + zone.Tune + TunedBy(tuning, pitch), -2400, 2400);
                short[] tail = Moved(zone.Sample, cents, two, r.SampleRate);
                long level = ((long)velocity * gain / 127 * zone.Gain) >> 15;
                hits.Add(new SamplerHit(end, tail, tail.Length, level, false, fade, pitch));
                groups.Add(0);
            }
        }

        if (two?.Release is { } release)
        {
            short[] tail = ReleaseSample(r, release);
            long releaseGain = FixedAudio.GainFromCentiDb(Math.Clamp((int)Math.Round(release.GainDb * 100), -6000, 2400));
            foreach ((int _, long _, short[] _, long _, int pitch, long end, int velocity, _, _) in allStruck)
            {
                if (end >= total) continue;
                double scale = 1 - release.Velocity + (release.Velocity * velocity / 127.0);
                hits.Add(new SamplerHit(end, tail, tail.Length, (long)Math.Round(releaseGain * scale), false, fade, pitch));
            }
        }

        live = two is null ? new LiveSample(zones[0].Sample, zones[0].Root, blockHold, fade, gain) : null;   // no live notes for 2.0 yet
        return hits;
    }

    // makes the hit of a note: its start, the moved sample, its level, its length, its key, its velocity and the frame after the start a new note lets it go at
    private delegate ToneHit HitMaker(long at, short[] from, long level, long noteLength, int pitch, int velocity, long off);

    // a note a zone struck, for the rules of a new note: its hit, its place in the notes, the zone, the channel, the key and whether the zone holds it
    private sealed record Struck(int Hit, int Note, int Zone, int Channel, int Key, bool Hold);

    // a note of a looping sampler: the loop is made long enough for the note and its release at the recorded pitch, then moved to the pitch of the note
    // the pitch of a note in cents: the distance from the root moved by the key tracking, the velocity route, the zone's tune and the block's tune
    // (with a tuning also the step of the scale, moved by the key tracking as the key is: whole cents without one)
    private static double Cents(SamplerPatch two, int semitones, int velocity, int tune, VoiceTuning? tuning, int root)
    {
        long tracked = (long)Math.Round(Math.Clamp(semitones, -36, 36) * 100 * two.Tracking);
        long route = (long)Math.Round(two.VelocityPitchCents * (velocity - 1) / 126.0);
        double scale = TunedBy(tuning, root + Math.Clamp(semitones, -36, 36)) * two.Tracking;
        return Math.Clamp(tracked + route + tune + two.TuneCents + scale, -2400, 2400);
    }

    // how far a tuning moves a key from the file as recorded: the file was recorded at its root in equal temperament, the key plays the step of the scale
    private static double TunedBy(VoiceTuning? tuning, int key) => tuning is null ? 0 : tuning.Cents(key);

    // the pitch of a slice in cents: its recorded pitch moved by the block's tune only
    private static int SliceCents(SamplerPatch two) => Math.Clamp(two.TuneCents, -2400, 2400);

    // a note moved to its pitch: read faster or slower (the formants move with it), or with formant keep a psola shift that keeps the formants and the length
    private static short[] Moved(short[] source, double cents, SamplerPatch? two, int rate) => cents == 0 ? source : two is { KeepFormants: true }
        ? [.. KeptFormants([.. source.Select(v => (int)v)], cents, rate).Select(v => FixedAudio.Clip(v))]
        : SampleSet.ShiftCents(source, cents);

    private static int[] KeptFormants(int[] source, double cents, int rate) => cents == Math.Truncate(cents)
        ? TimeStretch.PitchShift(source, (int)cents, rate, TimeStretch.MethodVoice)
        : TimeStretch.Psola(source, SampleSet.RatioQ16OfCents(cents), rate);

    // the samples a note skips at the start of the part: the velocity route (a soft note starts later), never the whole part
    private static int Skip(SamplerPatch two, int velocity, int rate, int length) =>
        (int)Math.Min(Math.Max(0, length - 2), (long)Math.Round(two.VelocityStartMs * (127 - velocity) / 126.0 * rate / 1000.0));

    private static short[] Skipped(short[] part, SamplerPatch two, RenderRequest r, int velocity) =>
        Skip(two, velocity, r.SampleRate, part.Length) is > 0 and int skip ? part[skip..] : part;

    // (with formant keep the move keeps the length, so the loop is made as long as the note)
    private static short[] Looped(short[] part, SampleLoopSpec? loop, EnvelopeSpec amp, RenderRequest r, SamplerPatch two, double cents, long noteLength, long room)
    {
        long tail = (long)Math.Ceiling(amp.Release * 4 * r.SampleRate / 1000.0);
        long wanted = Math.Max(1, Math.Min(Math.Max(1, room), noteLength + tail));
        double clamped = Math.Clamp(cents, -2400, 2400);
        long ratio = two.KeepFormants ? 65536 : SampleSet.RatioQ16OfCents(clamped);
        long source = (((wanted + 1) * ratio) >> 16) + 2;
        long gate = ((noteLength * ratio) >> 16) + 1;
        short[] extended = two.SustainLoop is { } held ? SampleLoop.Hold(part, held, loop, r.SampleRate, source, gate) : SampleLoop.Extend(part, loop!, r.SampleRate, source, gate);
        return Moved(extended, clamped, two, r.SampleRate);
    }

    // the most notes the choke input is read for
    private const int MaxChokeNotes = ChokeTimes.MaxNotes;

    // a hit that still sounds where a cutting note starts falls silent there: the notes of the choke input and of the samplers whose cuts names the group of
    // this one (choke~<block>, ChokeGroup.Links), and with choke self (or a group that cuts itself) the other notes of this sampler
    // (notes that start together do not cut each other; a tied piece is no new start)
    private static void Choke(List<ToneHit> hits, RenderRequest r, SamplerPatch two)
    {
        List<long> cuts = [];
        if (two.CutsItself) cuts.AddRange(hits.Select(h => h.Start));
        foreach (byte[] bytes in r.Inputs.Where(i => Ample.Language.ChokeGroup.IsChokeInput(i.Key)).OrderBy(i => i.Key, StringComparer.Ordinal).Select(i => i.Value))
        {
            cuts.AddRange(ChokeTimes.Read(r, bytes, before: false));
            if (cuts.Count > MaxChokeNotes) throw new AmpleException("AMP5351", $"{r.Block.Name}: more than {MaxChokeNotes} choke notes");
        }

        if (cuts.Count == 0) return;
        long[] sorted = [.. cuts.Distinct().Order()];
        int fade = Math.Max(1, (int)Math.Round(two.ChokeFadeMs * r.SampleRate / 1000.0));
        for (int i = 0; i < hits.Count; i++)
        {
            ToneHit hit = hits[i];
            int at = Array.BinarySearch(sorted, hit.Start);
            int next = at >= 0 ? at + 1 : ~at;   // the first cut after the hit's own start
            if (next < sorted.Length && sorted[next] - hit.Start < hit.Total) hits[i] = new ChokedHit(hit, (int)(sorted[next] - hit.Start), fade);
        }
    }

    /// <summary>A source of notes: a file with the keys and velocities it answers.</summary>
    internal sealed record Zone(
        short[] Sample, int Root, int KeyLo, int KeyHi, int VelLo, int VelHi, int Tune, int Gain, int Group, int Cuts, int CutBy, SampleLoopSpec? Loop = null,
        bool OneShot = false, int SeqLength = 1, int SeqPos = 1, double RandLo = 0, double RandHi = 1, bool IsRelease = false, string Trigger = "attack", double Pan = 0,
        Sfz.SfzVoice? Voice = null, int[]? Onsets = null);

    // the one file of the block, as before: the played part of it, every key and velocity
    private static Zone SingleZone(RenderRequest r, Func<string, string> text, Func<string, int, int> number, SamplerPatch? two)
    {
        string value = text("file");
        string path = ImportAudioRenderer.FileOf(r.ProjectRoot, r.Block)
            ?? throw (string.IsNullOrEmpty(value)
                ? new AmpleException("AMP5350", "The sampler block has no file: choose a WAV file of the project.")
                : ProjectFileMessages.NotInProject($"The audio file '{value}'", value, r.ProjectRoot, ProjectFileWhere.Of(r)));
        short[] sample;
        try
        {
            byte[] wav = AudioFile.ReadWav(path, r.Stop);
            if (ChannelAudio.IsStereo(wav) && r.Probe is { } probe) probe.Seen = true;
            sample = DecodedSamples.Shared.Get(wav, r.SampleRate, r.SampleChannel);   // a twin made for every segment decodes its file once
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"The audio file '{value}' cannot be used: {ex.Message}");
        }

        if (two is not null) sample = Region(sample, two, r.SampleRate, r.Block.Name);
        int[]? onsets = two?.Slices is { Transients: true } cut ? Onsets(path, r, two, cut) : null;
        return new Zone(sample, Math.Clamp(number("root", 60), 0, 127), 0, 127, 1, 127, 0, 32768, 0, 0, 0, Onsets: onsets);
    }

    // the starts of the parts of slices { mode transients }: found on both sides of the file mixed, so every side of a stereo file is cut at the same places
    private static int[] Onsets(string path, RenderRequest r, SamplerPatch two, SamplerSlices cut)
    {
        short[] mono = Region(SampleSet.ReadWav(AudioFile.ReadWav(path, r.Stop), r.SampleRate, 0), two, r.SampleRate, r.Block.Name);
        int gap = Math.Max(1, (int)Math.Round(cut.GapMs * r.SampleRate / 1000.0));
        return SampleOnsets.Find(mono, r.SampleRate, cut.Sensitivity, gap, cut.Count == 0 ? SampleOnsets.MaxParts : cut.Count);
    }

    // the zones of a multisample: written zones, or the regions of an SFZ file
    private static List<Zone> ZonesOf(RenderRequest r, SamplerPatch? two)
    {
        List<Zone> zones = [];
        string root = r.ProjectRoot ?? string.Empty;
        foreach (SamplerZone z in two?.Zones ?? [])
        {
            int gain = FixedAudio.GainFromCentiDb(Math.Clamp((int)Math.Round(z.GainDb * 100), -6000, 2400));
            zones.Add(new Zone(ReadFile(r, root, z.File, "zone"), z.Root, z.KeyLo, z.KeyHi, z.VelLo, z.VelHi, (int)Math.Round(z.TuneCents), gain, z.Group, z.Cuts, 0, z.Loop, Pan: z.Pan));
        }

        if (two?.Sfz is { } sfz)
        {
            string path = SampleSet.ResolveFolder(root, r.AmpleRoot, sfz);   // pack: names a file of an installed pack, anything else a path in the project
            if (!File.Exists(path)) throw new AmpleException("AMP5395", $"{r.Block.Name}: the SFZ file '{sfz}' is not in the project.");
            Sfz.SfzReader.Result read = ReadSfz(r, path, sfz, r.SampleChannel);
            if (read.Stereo && SampledInstruments.SfzStereo(r) && r.Probe is { } probe) probe.Seen = true;   // ample 2: a stereo sample plays per side
            foreach (Region region in read.Instrument.Regions)
            {
                int velLo = Math.Max(1, (int)Math.Round(region.VelLo * 127.0 / 32768)), velHi = Math.Clamp((int)Math.Round(region.VelHi * 127.0 / 32768), velLo, 127);
                SampleLoopSpec? loop = region.LoopMode == "sustain" && region.LoopEnd > region.LoopStart
                    ? new SampleLoopSpec(
                        "forward", region.LoopStart * 1000.0 / r.SampleRate, region.LoopEnd * 1000.0 / r.SampleRate, region.LoopCrossfade * 1000.0 / r.SampleRate,
                        region.LoopContinuous ? "loop" : "play-on")
                    : null;
                zones.Add(new Zone(
                    region.Sample.Samples, region.Root, region.KeyLo, region.KeyHi, velLo, velHi, region.Tune,
                    region.Two?.Voice?.VolumeBaseDb is null || region.IsRelease ? region.GainQ15 : 32768, region.Group, 0, region.RawOffBy, loop,
                    region.OneShot, region.SeqLength, region.Sequence, region.RandLo, region.RandHi, region.IsRelease, region.Trigger, region.Pan, region.Two));
            }
        }

        if (zones.Count == 0) throw new AmpleException("AMP5351", $"{r.Block.Name}: there are no zones to play");
        return zones;
    }

    private static short[] ReadFile(RenderRequest r, string projectRoot, string file, string what)
    {
        string path = EngineFiles.Resolve(projectRoot, file);
        if (!File.Exists(path)) throw ProjectFileMessages.NotInProject($"{r.Block.Name}: the {what} file '{file}'", file, projectRoot, ProjectFileWhere.Of(r));
        try
        {
            byte[] wav = AudioFile.ReadWav(path, r.Stop);
            if (ChannelAudio.IsStereo(wav) && r.Probe is { } probe) probe.Seen = true;
            return DecodedSamples.Shared.Get(wav, r.SampleRate, r.SampleChannel);   // one copy in memory for the song and the keys
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"{r.Block.Name}: the {what} file '{file}' cannot be used: {ex.Message}");
        }
    }

    // a note of a group cuts the sounding notes of the groups its zone names (cuts), and the groups that list its group as theirs to be cut by (off_by of an SFZ)
    private static void GroupChoke(List<ToneHit> hits, List<int> groups, List<Zone> zones, double fadeMs, int rate)
    {
        HashSet<(int Cutter, int Cut)> rules = [];
        foreach (Zone z in zones)
        {
            if (z.Group > 0 && z.Cuts > 0) rules.Add((z.Group, z.Cuts));
            if (z.Group > 0 && z.CutBy > 0) rules.Add((z.CutBy, z.Group));
        }

        int fade = Math.Max(1, (int)Math.Round(fadeMs * rate / 1000.0));
        List<(long Start, int Group)> starts = [.. hits.Select((h, i) => (h.Start, groups[i]))];
        for (int i = 0; i < hits.Count; i++)
        {
            if (groups[i] <= 0) continue;
            long cut = long.MaxValue;
            foreach ((long start, int group) in starts)
            {
                if (start > hits[i].Start && start < cut && rules.Contains((group, groups[i]))) cut = start;
            }

            if (cut != long.MaxValue && cut - hits[i].Start < hits[i].Total) hits[i] = new ChokedHit(hits[i], (int)(cut - hits[i].Start), fade);
        }
    }

    // the first piece of the note each piece belongs to: a piece marked tie goes on with the piece of the same key that ends where it starts (within 2 frames)
    // a piece goes on with the piece of the same pitch on the same channel (the notes of two channels at one pitch are two notes)
    internal static int[] TieHeads(List<JsonObject> notes, List<(long Start, long End)> spans)
    {
        int[] heads = new int[spans.Count];
        Dictionary<(int Pitch, int Channel), List<(long End, int Head)>> open = [];
        foreach (int i in Enumerable.Range(0, spans.Count).OrderBy(i => spans[i].Start))
        {
            heads[i] = i;
            if (spans[i].Start == long.MinValue) continue;
            JsonObject note = notes[i];
            (int, int) key = (note["pitch"]?.GetValue<int>() ?? -1, note["channel"]?.GetValue<int>() ?? -1);
            if (!open.TryGetValue(key, out List<(long End, int Head)>? ends)) open[key] = ends = [];
            bool tied = note["tie"] is JsonValue tie && tie.TryGetValue(out bool isTie) && isTie;
            int before = tied ? ends.FindLastIndex(e => TieJoin.Continues(e.End, spans[i].Start)) : -1;
            if (before >= 0)
            {
                heads[i] = ends[before].Head;
                ends.RemoveAt(before);
            }

            ends.Add((spans[i].End, heads[i]));
        }

        return heads;
    }

    private static (long Start, long End) SpanOf(RenderRequest r, JsonObject note)
    {
        int bar = note["bar"]?.GetValue<int>() ?? 1;
        if (bar < r.FirstBar || bar >= r.FirstBar + r.BarCount) return (long.MinValue, long.MinValue);
        decimal beat = note["beat"] is JsonValue b && b.TryGetValue(out decimal bd) ? bd : 0m;
        decimal beats = note["beats"] is JsonValue l && l.TryGetValue(out decimal ld) ? ld : 1m;
        long start = ((long)(bar - r.FirstBar) * r.SamplesPerBar) + (long)(beat * r.SamplesPerBar / r.BeatsPerBarDecimal);
        return (start, start + Math.Max(1, (long)(beats * r.SamplesPerBar / r.BeatsPerBarDecimal)));
    }

    // the file cut into parts: equal, or at the points
    private static short[][] Slice(short[] part, SamplerSlices cut, int rate, int[]? onsets)
    {
        if (cut.Transients && onsets is null) throw new AmpleException("AMP5351", "slices mode transients needs the file of the block, not zones or an sfz");
        int[] starts = onsets is not null ? [0, .. onsets.Select(s => Math.Min(part.Length, s))]
            : cut.PointsMs.Count > 0
            ? [0, .. cut.PointsMs.Select(ms => (int)Math.Min(part.Length, Math.Round(ms * rate / 1000.0)))]
            : [.. Enumerable.Range(0, cut.Count).Select(i => (int)((long)part.Length * i / cut.Count))];
        short[][] parts = new short[starts.Length][];
        for (int i = 0; i < starts.Length; i++)
        {
            int to = i + 1 < starts.Length ? starts[i + 1] : part.Length;
            parts[i] = to > starts[i] ? part[starts[i]..to] : [];
        }

        return parts;
    }

    private static short[] ReleaseSample(RenderRequest r, SamplerReleaseSample release)
    {
        string path = EngineFiles.Resolve(r.ProjectRoot ?? string.Empty, release.File);
        if (!File.Exists(path)) throw ProjectFileMessages.NotInProject($"{r.Block.Name}: the release sample '{release.File}'", release.File, r.ProjectRoot, ProjectFileWhere.Of(r));
        try
        {
            // the channel of the pass, like the attack: a stereo release keeps its sides and makes the block stereo
            byte[] wav = AudioFile.ReadWav(path, r.Stop);
            if (ChannelAudio.IsStereo(wav) && r.Probe is { } probe) probe.Seen = true;
            return DecodedSamples.Shared.Get(wav, r.SampleRate, r.SampleChannel);   // one copy in memory for the song and the keys
        }
        catch (InvalidDataException ex)
        {
            throw new AmpleException("AMP5350", $"{r.Block.Name}: the release sample '{release.File}' cannot be used: {ex.Message}");
        }
    }

    // the part of the file a 2.0 sampler plays: start and end are places in the file as recorded, reverse turns that part round
    private static short[] Region(short[] sample, SamplerPatch two, int rate, string block)
    {
        long from = (long)Math.Round(two.StartMs * rate / 1000.0);
        long to = two.EndMs > 0 ? Math.Min(sample.Length, (long)Math.Round(two.EndMs * rate / 1000.0)) : sample.Length;
        if (from >= to) throw new AmpleException("AMP5351", $"{block}: play: there is no sound between start and end (the file is {sample.Length * 1000L / rate} ms long)");
        short[] part = sample[(int)from..(int)to];
        if (two.Reverse) Array.Reverse(part);
        return two.FitMs > 0 ? Fit(part, (int)Math.Max(1, Math.Round(two.FitMs * rate / 1000.0)), two.Stretch, rate) : part;
    }

    // the part made as long as asked: read faster or slower (whole numbers, linear between samples), or stretched in time with the stretch of the time-stretch block
    private static short[] Fit(short[] part, int length, string stretch, int rate)
    {
        if (length == part.Length) return part;
        if (stretch == "keep-pitch") return [.. TimeStretch.ToLength([.. part.Select(v => (int)v)], length, rate).Select(v => FixedAudio.Clip(v))];
        short[] fitted = new short[length];
        for (int i = 0; i < length; i++)
        {
            long position = (long)i * part.Length;
            int index = (int)(position / length);
            long fraction = position % length;
            int next = index + 1 < part.Length ? part[index + 1] : part[index];
            fitted[i] = (short)(((part[index] * (length - fraction)) + (next * fraction)) / length);
        }

        return fitted;
    }

    /// <summary>A live note of the sampler (W21), made off the audio thread: the file moved to the pitch, held until it is let go (a one-shot plays to its end).</summary>
    /// <param name="live">The sampler's file and settings.</param>
    /// <param name="pitch">The MIDI pitch.</param>
    /// <param name="velocity">1 to 127.</param>
    /// <returns>The hit.</returns>
    internal static SamplerHit LiveHit(LiveSample live, int pitch, int velocity)
    {
        int semitones = Math.Clamp(pitch - live.Root, -36, 36);
        short[] pitched = semitones == 0 ? live.Sample : SampleSet.Shift(live.Sample, semitones);
        return new SamplerHit(0, pitched, pitched.Length, (long)Math.Clamp(velocity, 1, 127) * live.Gain / 127, false, live.Fade, pitch);
    }

    /// <summary>The file of a sampler and what a live note needs of its settings.</summary>
    internal sealed record LiveSample(short[] Sample, int Root, bool Hold, int Fade, int Gain);
}
