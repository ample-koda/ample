using System.Globalization;
using Ample.Core.Abstractions;
using Ample.Language;

namespace Ample.Audio.Voice;

/// <summary>What the sections of a <c>sampler</c> 2.0 block say (plan instrument-depth M11, the basis).</summary>
/// <param name="StartMs">Where the played part of the file starts.</param>
/// <param name="EndMs">Where it ends; 0 is the end of the file.</param>
/// <param name="Reverse">The part is played backwards.</param>
/// <param name="Amp">The amplitude envelope of every note.</param>
/// <param name="FitMs">The length the played part gets at the root note, or 0 to leave it.</param>
/// <param name="Stretch">resample (the pitch moves with the length) or keep-pitch (a time stretch).</param>
/// <param name="ChokeSelf">A new note of this sampler cuts the ones that still sound.</param>
/// <param name="ChokeFadeMs">How long a cut note takes to fall silent.</param>
/// <param name="Loop">The loop inside the played part, or null.</param>
/// <param name="Pan">The place in the stereo image, -1 left to 1 right.</param>
/// <param name="Zones">The zones of a multisample (the file of the block is not used), or null.</param>
/// <param name="Sfz">An SFZ file of the project whose regions are the zones, or null.</param>
/// <param name="Slices">The parts of the file, or null.</param>
/// <param name="Release">The release sample, or null.</param>
/// <param name="Voice">The filters, envelopes, LFOs and matrix of a note, or null.</param>
/// <param name="Tracking">How far the pitch follows the key: 1 is normal, 0 plays every key at the recorded pitch.</param>
/// <param name="VelocityPitchCents">Cents added at velocity 127 (0 at velocity 1, linear between).</param>
/// <param name="VelocityStartMs">How far the start moves into the part at velocity 1 (0 at velocity 127, linear between).</param>
/// <param name="TuneCents">Cents added to every note (tracking tune), also to slices and zones.</param>
/// <param name="KeepFormants">tracking formant keep: a note is moved to its pitch with the formants and the length kept (psola) instead of read faster or slower.</param>
/// <param name="ChokeGroup">The choke group of the sampler in the song (<see cref="Ample.Language.ChokeGroup"/>), "" for none.</param>
/// <param name="ChokeCuts">The group a new note of the sampler cuts, "" for none; the same as the group cuts its own notes (as self on).</param>
/// <param name="SustainLoop">The loop while the key is held, or null; after that <paramref name="Loop"/> takes over, or the part plays on.</param>
/// <param name="Rules">What a new note does to the notes before it on its channel, or null for nothing.</param>
/// <param name="TuningFile">The Scala file of the project that tunes the keys, or "" for equal temperament.</param>
/// <param name="TuningRoot">The key that keeps its pitch in that tuning.</param>
public sealed record SamplerPatch(
    double StartMs, double EndMs, bool Reverse, EnvelopeSpec Amp, double FitMs = 0, string Stretch = "resample", bool ChokeSelf = false, double ChokeFadeMs = 5,
    Ample.Audio.Engine.SampleLoopSpec? Loop = null, double Tracking = 1, double VelocityPitchCents = 0, double VelocityStartMs = 0,
    Ample.Audio.Engine.SamplerVoiceSpec? Voice = null, SamplerSlices? Slices = null, SamplerReleaseSample? Release = null,
    IReadOnlyList<SamplerZone>? Zones = null, string? Sfz = null, double Pan = 0, int TuneCents = 0, bool KeepFormants = false, string ChokeGroup = "",
    string ChokeCuts = "", Ample.Audio.Engine.SustainLoopSpec? SustainLoop = null, VoiceRules? Rules = null, string TuningFile = "", int TuningRoot = 60)
{
    /// <summary>Gets whether a new note of the sampler cuts its own sounding notes: self on, or a group that cuts itself.</summary>
    public bool CutsItself => ChokeSelf || (ChokeGroup.Length > 0 && ChokeGroup == ChokeCuts);
}

/// <summary>A zone of a multisample: a file with the keys and velocities it answers, its own root, tuning and level, and its choke group.</summary>
/// <param name="File">The project file.</param>
/// <param name="KeyLo">The lowest key.</param>
/// <param name="KeyHi">The highest key.</param>
/// <param name="VelLo">The lowest velocity.</param>
/// <param name="VelHi">The highest velocity.</param>
/// <param name="Root">The key at which the file sounds as recorded.</param>
/// <param name="TuneCents">Added to the pitch.</param>
/// <param name="GainDb">Its level.</param>
/// <param name="Group">The choke group of the zone as a number (a name of the block counts from 129, <see cref="Ample.Language.ChokeGroup.Numbers"/>), or 0.</param>
/// <param name="Cuts">The group the notes of this zone cut, in the same numbers, or 0.</param>
/// <param name="Pan">The place of the zone in the stereo image, -1 left to 1 right.</param>
/// <param name="Loop">The loop of the zone, or null to take the loop of the block.</param>
public sealed record SamplerZone(string File, int KeyLo, int KeyHi, int VelLo, int VelHi, int Root, double TuneCents, double GainDb, int Group, int Cuts, double Pan = 0,
    Ample.Audio.Engine.SampleLoopSpec? Loop = null);

/// <summary>The file cut into parts, each played by its own key.</summary>
/// <param name="Count">How many equal parts, or 0 when Points says.</param>
/// <param name="FirstKey">The key of the first part.</param>
/// <param name="PointsMs">Where each part after the first starts, ascending; empty for equal parts.</param>
/// <param name="Transients">The parts start at the hits of the sound (Count is then the most parts, 0 up to 36).</param>
/// <param name="Sensitivity">With Transients: 0 to 100, higher finds softer hits.</param>
/// <param name="GapMs">With Transients: the shortest part.</param>
public sealed record SamplerSlices(int Count, int FirstKey, IReadOnlyList<double> PointsMs, bool Transients = false, int Sensitivity = 50, double GapMs = 50);

/// <summary>A second file that sounds where a note ends.</summary>
/// <param name="File">The project file.</param>
/// <param name="GainDb">Its level.</param>
/// <param name="Velocity">How much the velocity of the note scales it, 0..1.</param>
public sealed record SamplerReleaseSample(string File, double GainDb, double Velocity);

public static partial class SynthPatchReader
{
    private static SamplerSlices? ReadSlices(Reader r)
    {
        string text = r.Text("points").Replace("ms", string.Empty, StringComparison.Ordinal).Replace(',', ' ');
        List<double> points = [];
        foreach (string token in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (!double.TryParse(token, NumberStyles.Float, CultureInfo.InvariantCulture, out double ms) || ms <= 0 || (points.Count > 0 && ms <= points[^1]))
                throw r.Fail("points are the start of each part after the first in ms, ascending (points 250 600 1100)");
            points.Add(ms);
        }

        int count = (int)r.Num("count");
        if (points.Count + 1 > 36) throw r.Fail("there are at most 36 parts");
        if (r.Choice("mode") == "transients")
        {
            if (points.Count > 0) throw r.Fail("points and mode transients do not go together");
            return new SamplerSlices(count, (int)r.Num("first-key"), points, true, (int)Math.Round(r.Num("sensitivity")), r.Num("gap"));
        }

        return count == 0 && points.Count == 0 ? null : new SamplerSlices(points.Count > 0 ? points.Count + 1 : count, (int)r.Num("first-key"), points);
    }

    private static (int Lo, int Hi) ReadRange(Reader r, string name, int min, int max)
    {
        string text = r.Text(name).Trim();
        string[] parts = text.Split('-', 2, StringSplitOptions.TrimEntries);
        bool parsed = int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int lo) & int.TryParse(parts[^1], NumberStyles.None, CultureInfo.InvariantCulture, out int hi);
        if (!parsed || lo < min || hi > max || lo > hi)
            throw r.Fail($"{name} is a range from {min} to {max} like 36-48, or one number");
        return (lo, hi);
    }

    // the loop section inside a zone (mode off or no section: the zone takes the loop of the block)
    private static Ample.Audio.Engine.SampleLoopSpec? ZoneLoop(string block, SectionNode zone, IReadOnlyList<SectionSpec> specs)
    {
        SectionNode? node = zone.Sections.FirstOrDefault(c => c.Kind == "loop");
        if (node is null) return null;
        Reader loop = new(block, node, SpecOf(SpecOf(specs, "zone").Sections, "loop"), $"zone {zone.Label} loop");
        if (loop.Choice("mode") == "off") return null;
        double start = loop.Num("start"), end = loop.Num("end");
        if (end > 0 && end <= start) throw loop.Fail("end must come after start (0 ms: the end of the played part)");
        return new Ample.Audio.Engine.SampleLoopSpec(loop.Choice("mode"), start, end, loop.Num("crossfade"), loop.Choice("release"));
    }

    private static List<SamplerZone>? ReadZones(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs)
    {
        List<SectionNode> nodes = [.. sections.Where(s => s.Kind == "zone").OrderBy(s => Index(block, s, 128, "zone"))];
        if (nodes.Count == 0) return null;
        List<SamplerZone> zones = [];
        List<(string Group, string Cuts)> keys = [];
        foreach (SectionNode s in nodes)
        {
            Reader r = For(block, specs, "zone", s);
            string file = r.Text("file").Trim('"');
            if (file.Length == 0) throw r.Fail("a zone needs a file");
            (int keyLo, int keyHi) = ReadRange(r, "keys", 0, 127);
            (int velLo, int velHi) = ReadRange(r, "velocity", 1, 127);
            string group = Group(r, "group"), cuts = Group(r, "cuts");
            if (cuts.Length > 0 && group.Length == 0) throw r.Fail("cuts needs a group: the notes of the group cut the notes of the group named by cuts");
            zones.Add(new SamplerZone(file, keyLo, keyHi, velLo, velHi, (int)r.Num("root"), r.Num("tune"), r.Num("gain"), 0, 0, ReadPercent(r, "pan"), ZoneLoop(block, s, specs)));
            keys.Add((group, cuts));
        }

        // the renderer counts groups in numbers: a number keeps its value, a name gets one above 128 (the same name, the same number in the block)
        IReadOnlyDictionary<string, int> numbers = Ample.Language.ChokeGroup.Numbers(keys.SelectMany(k => new[] { k.Group, k.Cuts }));
        return [.. zones.Select((z, i) => z with { Group = numbers[keys[i].Group], Cuts = numbers[keys[i].Cuts] })];
    }

    // a choke group as written (a number or a name), one reader for the zones and the choke section
    private static string Group(Reader r, string name) =>
        Ample.Language.ChokeGroup.TryRead(r.Text(name), out string key, out string? error) ? key : throw r.Fail(error!);

    private static SamplerReleaseSample? ReadReleaseSample(Reader r) =>
        r.Text("file").Trim('"') is { Length: > 0 } file ? new SamplerReleaseSample(file, r.Num("gain"), ReadPercent(r, "velocity")) : null;

    // the filters, envelopes, LFOs and matrix of a sampler: written as in the synth, with the destinations the sampler has
    private static Ample.Audio.Engine.SamplerVoiceSpec? ReadSamplerVoice(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs,
        Ample.Audio.Engine.SampleMath math)
    {
        List<FilterDef> filters = [];
        List<SectionNode> filterNodes = [.. sections.Where(s => s.Kind == "filter").OrderBy(s => Index(block, s, 2, "filter"))];
        for (int i = 0; i < filterNodes.Count; i++)
        {
            SectionNode s = filterNodes[i];
            if (Index(block, s, 2, "filter") != i + 1) throw new AmpleException("AMP5351", $"{block}: filter {s.Label}: the filters are numbered 1, 2 without gaps (expected filter {i + 1})");
            Reader r = For(block, specs, "filter", s);
            string type = r.Choice("type"), model = r.Choice("model");
            if (!Filters.Takes(model, type)) throw r.Fail($"a {model} filter has no {type}");
            int env = r.Written("env") ? (int)r.Num("env") : Math.Min(8, i + 1);
            filters.Add(new FilterDef(new FilterSpec(
                type, model, int.Parse(r.Choice("slope"), CultureInfo.InvariantCulture), r.Num("cutoff"), r.Num("resonance"), r.Num("drive"), r.Num("gain"),
                r.Num("key-tracking"), r.Num("velocity"), r.Num("env-amount"), r.Num("vowel"), r.Choice("env-law"))
            { Maths = math }, env));
        }

        EnvDef?[] envs = new EnvDef?[8];
        foreach (SectionNode s in sections.Where(s => s.Kind == "env"))
        {
            int n = Index(block, s, 8, "env");
            if (envs[n - 1] is not null) throw new AmpleException("AMP5351", $"{block}: env {n} is written twice");
            Reader r = For(block, specs, "env", s);
            string points = r.Text("points");
            bool bipolar = r.Choice("output") == "bipolar", invert = r.Flag("invert");
            envs[n - 1] = points.Length > 0 ? new EnvDef(null, Points(r, points), bipolar, invert) : new EnvDef(Adsr(r), null, bipolar, invert);
        }

        LfoSpec?[] lfos = new LfoSpec?[8];
        foreach (SectionNode s in sections.Where(s => s.Kind == "lfo"))
        {
            int n = Index(block, s, 8, "lfo");
            if (lfos[n - 1] is not null) throw new AmpleException("AMP5351", $"{block}: lfo {n} is written twice");
            lfos[n - 1] = Lfo(For(block, specs, "lfo", s));
        }

        List<ModSlot> mods = [];
        foreach (SectionNode s in sections.Where(s => s.Kind == "mod").OrderBy(s => Index(block, s, VoiceLimits.Options["mod-slots"].Ceiling, "mod")))
        {
            Reader r = For(block, specs, "mod", s);
            mods.Add(new ModSlot(r.Text("from"), r.Text("to"), ReadPercent(r, "amount"), r.Choice("curve"), r.Text("via"), r.Num("smooth")));
        }

        int envCount = envs.Select((e, i) => e is null ? 0 : i + 1).DefaultIfEmpty(0).Max(), lfoCount = lfos.Select((l, i) => l is null ? 0 : i + 1).DefaultIfEmpty(0).Max();
        ShaperSpec? shaper = ReadShaper(block, sections, specs);
        IReadOnlyList<string> problems = ModMatrix.Problems(mods, (0, filters.Count, envCount, lfoCount), null, 0, 0, shaper is not null);
        if (problems.Count > 0) throw new AmpleException("AMP5351", $"{block}: {problems[0]}");
        foreach (ModSlot m in mods)
        {
            if (Ample.Audio.Engine.SamplerVoice.Has(m.Destination, filters.Count, shaper is not null)) continue;
            throw new AmpleException(
                "AMP5351",
                $"{block}: \"{m.Destination}\" is not a destination of a sampler (filterN.cutoff, filterN.resonance, lfoN.depth, amp.level, amp.pan, amp.pitch; "
                + "shaper.drive, shaper.bias, shaper.mix with a shaper section)");
        }

        return filters.Count == 0 && mods.Count == 0 && shaper is null ? null : new Ample.Audio.Engine.SamplerVoiceSpec(filters, envs, lfos, mods, Shaper: shaper);
    }

    /// <summary>The longest length a sample can be fitted to, in ms.</summary>
    public const double MaxFitMs = 600000;

    /// <summary>Reads the sections of a sampler. Values are checked against the template, as for the synth (AMP5351).</summary>
    /// <param name="block">The name of the block (for the messages).</param>
    /// <param name="sections">The sections written in the block.</param>
    /// <param name="specs">What the template says about them.</param>
    /// <param name="bpm">The tempo, for a length in note values or bars.</param>
    /// <param name="beatsPerBar">The beats of a bar.</param>
    /// <param name="math">The maths of the block (#2515): the block's own (SampleMath.Of); there is no default (#2707).</param>
    /// <returns>The settings.</returns>
    public static SamplerPatch ReadSampler(string block, IReadOnlyList<SectionNode> sections, IReadOnlyList<SectionSpec> specs, Ample.Audio.Engine.SampleMath math, double bpm = 120,
        int beatsPerBar = 4)
    {
        ArgumentNullException.ThrowIfNull(sections);
        ArgumentNullException.ThrowIfNull(specs);
        foreach (string once in new[] { "play", "amp", "choke", "loop", "sustain-loop", "voice", "tracking", "velocity", "slices", "release-sample", "sfz", "shaper" })
        {
            if (sections.Count(s => s.Kind == once) > 1) throw new Ample.Core.Abstractions.AmpleException("AMP5351", $"{block}: there is more than one {once} section");
        }

        Reader play = For(block, specs, "play", One(sections, "play"));
        double start = play.Num("start"), end = play.Num("end");
        if (end > 0 && end <= start) throw play.Fail("end must come after start (0 ms: the end of the file)");
        Reader a = For(block, specs, "amp", One(sections, "amp"));
        EnvelopeSpec amp = new(
            a.Num("delay"), a.Num("attack"), a.Num("hold"), a.Num("decay"), ReadPercent(a, "sustain"), a.Num("release"),
            a.Choice("attack-curve"), a.Choice("decay-curve"), a.Choice("release-curve"), ReadPercent(a, "tension"),
            VelocityAmount: ReadPercent(a, "velocity"), VelocityAttack: ReadPercent(a, "velocity-attack"), KeyScaling: ReadPercent(a, "key-scaling"));
        double fit = EchoTime(play, "fit", bpm, MaxFitMs, beatsPerBar);
        if (fit == 0 && play.Written("stretch")) throw play.Fail("stretch needs a length: fit 1 bar");
        Reader choke = For(block, specs, "choke", One(sections, "choke"));
        Reader loop = For(block, specs, "loop", One(sections, "loop"));
        Reader velocity = For(block, specs, "velocity", One(sections, "velocity"));
        Reader tracking = For(block, specs, "tracking", One(sections, "tracking"));
        Ample.Audio.Engine.SampleLoopSpec? looped = null;
        if (loop.Choice("mode") != "off")
        {
            double loopStart = loop.Num("start"), loopEnd = loop.Num("end");
            if (loopEnd > 0 && loopEnd <= loopStart) throw loop.Fail("end must come after start (0 ms: the end of the played part)");
            looped = new Ample.Audio.Engine.SampleLoopSpec(loop.Choice("mode"), loopStart, loopEnd, loop.Num("crossfade"), loop.Choice("release"));
        }

        Reader held = For(block, specs, "sustain-loop", One(sections, "sustain-loop")), voice = For(block, specs, "voice", One(sections, "voice"));
        Ample.Audio.Engine.SustainLoopSpec? sustain = null;
        if (held.Choice("mode") != "off")
        {
            double heldStart = held.Num("start"), heldEnd = held.Num("end");
            if (heldEnd > 0 && heldEnd <= heldStart) throw held.Fail("end must come after start (0 ms: the end of the played part)");
            sustain = new Ample.Audio.Engine.SustainLoopSpec(held.Choice("mode") == "ping-pong", heldStart, heldEnd);
        }

        return new SamplerPatch(start, end, play.Flag("reverse"), amp, fit, play.Choice("stretch"), choke.Flag("self"), choke.Num("fade"), looped,
            ReadPercent(tracking, "pitch"), velocity.Num("pitch"), velocity.Num("start"), ReadSamplerVoice(block, sections, specs, math),
            ReadSlices(For(block, specs, "slices", One(sections, "slices"))), ReadReleaseSample(For(block, specs, "release-sample", One(sections, "release-sample"))),
            ReadZones(block, sections, specs), For(block, specs, "sfz", One(sections, "sfz")).Text("file").Trim('"') is { Length: > 0 } sfz ? sfz : null, ReadPercent(a, "pan"),
            (int)Math.Round(tracking.Num("tune")), tracking.Choice("formant") == "keep", Group(choke, "group"), Group(choke, "cuts"),
            sustain, Rules(block, voice, "poly"), voice.Text("tuning").Trim('"'), (int)voice.Num("tuning-root"));
    }
}
