using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using C = Ample.Core.Tests.PulseSegmentCacheTests;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// Phase 4, step 2 of plan/pulse/segments-on-demand.md: segment keys that are local in time (11.1), so an edit invalidates only the frames it can change. Soundness is the
/// property that matters (a changed sound always has a changed key) and is tested against sound rendered without any cache; precision and cost are measured.
/// </summary>
public sealed class PulseLocalKeyTests(ITestOutputHelper output)
{
    private const int Bars = 32, Chains = 20;

    private static readonly string[] Cycle = ["Am", "F", "C", "G"];

    private static string Pattern(int bars, int changeAt = -1, string change = "Em") =>
        string.Join(' ', Enumerable.Range(0, bars).Select(i => i == changeAt ? change : Cycle[i % 4]));

    // four instruments play one 8-bar clip: a synth, a bass, a piano and a synth without a low pass whose notes ring for 3 s (past the bar line, no state to show it)
    private static readonly string[] Types = ["synth", "bass", "piano", "synth"];

    private static string Eight(int changeAt, string?[]? extra = null, string change = "Em") =>
        P.Header() + "midi-clip chords at 1 for 8 {\n  chords " + Pattern(8, changeAt, change) + "\n}\n"
        + string.Concat(Types.Select((t, i) => $"{t} i{i} at 1 for 8 {{\n{(i == 3 ? "  release 3000 ms\n  cutoff 20000 Hz\n" : string.Empty)}{extra?[i]}  from chords.notes -> notes\n}}\n"));

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_instruments_key_changes_whenever_its_sound_does_and_stays_where_the_edit_cannot_reach()
    {
        string[] types = Types;
        const int EightBars = 8;
        using EngineRig rig = await EngineRig.CreateAsync();
        StateLedger ledger = new();
        async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> Make(int change)
        {
            AmpleDocument doc = EngineRig.Parse(Eight(change));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            return (doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") });
        }

        (AmpleDocument bd, Dictionary<string, byte[]> bn) = await Make(-1);
        short[][][] baseAudio = [.. types.Select((_, i) => new Planner(EngineRig.Spec, bd, bn, EightBars, P.FromStart).Range($"i{i}", 0, 8L * P.Bar))];
        Planner baseKeys = new(EngineRig.Spec, bd, bn, EightBars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        int audioDiffers = 0, keysEqual = 0, bars = 0;
        foreach (int change in new[] { 0, 3, 5, 7 })
        {
            (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Make(change);
            Planner variantKeys = new(EngineRig.Spec, vd, vn, EightBars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
            for (int i = 0; i < types.Length; i++)
            {
                short[][] changed = new Planner(EngineRig.Spec, vd, vn, EightBars, P.FromStart).Range($"i{i}", 0, 8L * P.Bar);
                string line = string.Empty;
                for (int m = 0; m < EightBars; m++)
                {
                    long a = (long)m * P.Bar, b = a + P.Bar;
                    bool soundEqual = true;
                    for (int c = 0; c < 2 && soundEqual; c++) soundEqual = baseAudio[i][c].AsSpan((int)a, P.Bar).SequenceEqual(changed[c].AsSpan((int)a, P.Bar));
                    bool keyEqual = baseKeys.SegKey($"i{i}", a, b) == variantKeys.SegKey($"i{i}", a, b);
                    bars++;
                    if (!soundEqual) audioDiffers++;
                    if (keyEqual) keysEqual++;
                    Assert.True(soundEqual ? true : !keyEqual, $"{types[i]}: chord {change} changed, bar {m + 1} sounds different but its key is the same");   // soundness
                    line += soundEqual ? (keyEqual ? '=' : 'k') : 'X';
                }

                output.WriteLine($"{types[i],-5} chord {change + 1} changed: bars 1-8 {line}   (= same sound and key, k same sound but new key, X sound differs and the key does)");
            }
        }

        output.WriteLine($"{bars} instrument bars: {audioDiffers} sound differently, {keysEqual} keep their key; every differing bar has a new key");
        Assert.True(audioDiffers > 0);
        Assert.True(keysEqual > 0);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_value_edit_of_an_instrument_changes_every_key_of_that_instrument_only()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        StateLedger ledger = new();
        async Task<(Planner Keys, short[][][] Audio)> Make(string?[]? extra)
        {
            AmpleDocument doc = EngineRig.Parse(Eight(-1, extra));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
            return (new Planner(EngineRig.Spec, doc, notes, 8, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger),
                [.. Types.Select((_, i) => new Planner(EngineRig.Spec, doc, notes, 8, P.FromStart).Range($"i{i}", 0, 8L * P.Bar))]);
        }

        (Planner baseKeys, short[][][] baseAudio) = await Make(null);
        string?[] edits = [null, "  gain -3 dB\n", "  gain -3\n", "  release 2900 ms\n"];
        for (int edited = 1; edited < Types.Length; edited++)
        {
            string?[] extra = [.. Enumerable.Range(0, Types.Length).Select(i => i == edited ? edits[edited] : null)];
            (Planner keys, short[][][] audio) = await Make(extra);
            for (int i = 0; i < Types.Length; i++)
            {
                for (int m = 0; m < 8; m++)
                {
                    long a = (long)m * P.Bar, b = a + P.Bar;
                    bool sameSound = true;
                    for (int c = 0; c < 2; c++) sameSound &= baseAudio[i][c].AsSpan((int)a, P.Bar).SequenceEqual(audio[i][c].AsSpan((int)a, P.Bar));
                    bool sameKey = baseKeys.SegKey($"i{i}", a, b) == keys.SegKey($"i{i}", a, b);
                    if (!sameSound) Assert.False(sameKey, $"{Types[i]} i{i} bar {m + 1} sounds different after editing i{edited} but its key did not change");
                    if (i != edited) Assert.True(sameKey && sameSound, $"i{i} was not edited: bar {m + 1} must keep its key and its sound");
                    if (i == edited) Assert.False(sameKey, $"i{i} was edited: bar {m + 1} must have a new key");   // a value is in every key of its block
                }
            }
        }
    }

    // bars of one instrument whose sound differs while the key does not (the failures), and the numbers for the table
    private (int Differ, int SameKey, int Bars) Soundness(
        string label, AmpleDocument bd, Dictionary<string, byte[]> bn, AmpleDocument vd, Dictionary<string, byte[]> vn, string name, int bars, StateLedger ledger)
    {
        short[][] baseAudio = new Planner(EngineRig.Spec, bd, bn, bars, P.FromStart).Range(name, 0, (long)bars * P.Bar);
        short[][] changed = new Planner(EngineRig.Spec, vd, vn, bars, P.FromStart).Range(name, 0, (long)bars * P.Bar);
        Planner baseKeys = new(EngineRig.Spec, bd, bn, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        Planner variantKeys = new(EngineRig.Spec, vd, vn, bars, P.FromStart, Start.Checkpoint, new Checkpoints(), null, ledger);
        int differ = 0, same = 0;
        string line = string.Empty;
        for (int m = 0; m < bars; m++)
        {
            long a = (long)m * P.Bar, b = a + P.Bar;
            bool soundEqual = true;
            for (int c = 0; c < 2 && soundEqual; c++) soundEqual = baseAudio[c].AsSpan((int)a, P.Bar).SequenceEqual(changed[c].AsSpan((int)a, P.Bar));
            bool keyEqual = baseKeys.SegKey(name, a, b) == variantKeys.SegKey(name, a, b);
            if (!soundEqual) differ++;
            if (keyEqual) same++;
            Assert.True(soundEqual || !keyEqual, $"{label}: bar {m + 1} sounds different but its key is the same");
            line += soundEqual ? (keyEqual ? '=' : 'k') : 'X';
        }

        output.WriteLine($"{label}: bars {line}");
        return (differ, same, bars);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task An_added_note_changes_every_key_its_stream_reaches_with_humanize_on_and_off()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        StateLedger ledger = new();
        async Task<(AmpleDocument Doc, Dictionary<string, byte[]> Notes)> Make(string change, string?[] extra)
        {
            AmpleDocument doc = EngineRig.Parse(Eight(1, extra, change));
            BuildReport report = await rig.Engine.BuildAsync(doc);
            return (doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") });
        }

        int Count(Dictionary<string, byte[]> n)
        {
            using JsonDocument j = JsonDocument.Parse(n["chords"]);
            return j.RootElement.GetProperty("notes").GetArrayLength();
        }

        // humanize on the bass and the piano: one stream of offsets and levels in the order of the hits; off: none
        foreach (string? human in new[] { null, "  humanize 60\n" })
        {
            string?[] extra = [null, human, human, null];
            (AmpleDocument bd, Dictionary<string, byte[]> bn) = await Make("F", extra);
            (AmpleDocument vd, Dictionary<string, byte[]> vn) = await Make("Fmaj7", extra);   // bar 2 gets one more note
            Assert.True(Count(vn) > Count(bn), "the edit adds a note");
            int total = 0;
            for (int i = 0; i < Types.Length; i++)
            {
                (int differ, _, _) = Soundness($"{Types[i]} i{i} humanize {(human is null ? "off" : "60")}, bar 2 gets one more note", bd, bn, vd, vn, $"i{i}", 8, ledger);
                total += differ;
                if (human is not null && i == 2) Assert.True(differ >= 2, $"{Types[i]}: with humanize the stream carries the change past bar 2");   // the case is not empty
            }

            Assert.True(total > 0);
        }
    }

    private static (AmpleDocument Doc, byte[] A, byte[] B) Crafted(string a, string b) =>
        (EngineRig.Parse(P.Header() + "midi-clip chords at 1 for 8 {\n  chords Am\n}\nsynth i0 at 1 for 8 {\n  cutoff 20000 Hz\n  from chords.notes -> notes\n}\n"),
            System.Text.Encoding.UTF8.GetBytes("{\"notes\":[" + a + "]}"), System.Text.Encoding.UTF8.GetBytes("{\"notes\":[" + b + "]}"));

    private static string Note(int bar, double beat, double beats, int pitch, string extra = "") =>
        string.Create(CultureInfo.InvariantCulture, $"{{\"bar\":{bar},\"beat\":{beat},\"beats\":{beats},\"pitch\":{pitch},\"velocity\":96{extra}}}");

    [Fact]
    public void A_synth_voice_is_keyed_by_what_later_notes_make_of_it_ties_slides_and_pans()
    {
        StateLedger ledger = new();
        (string Label, string Base, string Variant)[] cases =
        [
            ("tie: the piece in bar 3 is shorter", Note(2, 0, 4, 60) + "," + Note(3, 0, 4, 60, ",\"tie\":true") + "," + Note(5, 0, 1, 67),
                Note(2, 0, 4, 60) + "," + Note(3, 0, 1, 60, ",\"tie\":true") + "," + Note(5, 0, 1, 67)),
            ("slide: a slide note in bar 3 glides the voice before it", Note(2, 0, 4, 60) + "," + Note(5, 0, 1, 67),
                Note(2, 0, 4, 60) + "," + Note(3, 0, 2, 64, ",\"slide\":true") + "," + Note(5, 0, 1, 67)),
            ("portamento: a note with port in bar 3", Note(2, 0, 4, 60) + "," + Note(5, 0, 1, 67), Note(2, 0, 4, 60) + "," + Note(3, 0, 2, 64, ",\"port\":300") + "," + Note(5, 0, 1, 67)),
            ("pan: a panned note in bar 7 makes the whole synth stereo", Note(1, 0, 2, 60) + "," + Note(4, 0, 2, 64),
                Note(1, 0, 2, 60) + "," + Note(4, 0, 2, 64) + "," + Note(7, 0, 1, 67, ",\"pan\":40")),
        ];
        foreach ((string label, string a, string b) in cases)
        {
            (AmpleDocument doc, byte[] x, byte[] y) = Crafted(a, b);
            Dictionary<string, byte[]> bn = new(StringComparer.Ordinal) { ["chords"] = x }, vn = new(StringComparer.Ordinal) { ["chords"] = y };
            (int differ, int same, _) = Soundness(label, doc, bn, doc, vn, "i0", 8, ledger);
            Assert.True(differ > 0, label + ": the case has to change the sound");
            output.WriteLine($"  {differ} bars sound differently, {same} keep their key");
        }
    }

    [Fact]
    public async Task An_instrument_whose_dependences_are_not_audited_is_refused_not_keyed()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument doc = EngineRig.Parse(P.Header() + "sampler kit at 1 for 8 {\n}\n");
        Planner planner = new(EngineRig.Spec, doc, new Dictionary<string, byte[]>(StringComparer.Ordinal), 8, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger());
        Assert.ThrowsAny<Exception>(() => planner.SegKey("kit", 0, P.Bar));
    }

    private static async Task<Planner> Refusing(EngineRig rig, string song)
    {
        AmpleDocument doc = EngineRig.Parse(P.Header() + "midi-clip chords at 1 for 8 {\n  chords Am\n}\n" + song);
        BuildReport report = await rig.Engine.BuildAsync(doc);
        Dictionary<string, byte[]> notes = new(StringComparer.Ordinal) { ["chords"] = P.NotesOf(rig, report, "chords") };
        return new Planner(EngineRig.Spec, doc, notes, 8, P.FromStart, Start.Checkpoint, new Checkpoints(), null, new StateLedger());
    }

    [Theory]
    [InlineData("click")]
    public async Task An_instrument_type_that_is_not_audited_is_refused_by_the_notes_window_with_its_reason(string type)
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        Planner planner = await Refusing(rig, $"{type} x at 1 for 8 {{\n  from chords.notes -> notes\n}}\n");
        NotSupportedException e = Assert.Throws<NotSupportedException>(() => planner.SegKey("x", 0, P.Bar));
        Assert.Contains("is not audited (per-note streams, choke groups, sample sets)", e.Message, StringComparison.Ordinal);
    }

    private double Run(string label, C.Song song, Planner planner, StateLedger ledger, SegmentStore store, long a, long b, out long[] perChain)
    {
        SegmentStoreStats before = store.Stats();
        int advanced = ledger.Advanced, reused = ledger.Reused, keys = planner.KeyEvaluations;
        long frames = planner.Frames;
        perChain = new long[Chains];
        Stopwatch clock = Stopwatch.StartNew();
        for (int c = 0; c < Chains; c++)
        {
            long f = planner.Frames;
            short[][] got = planner.Range(song.Ends[c], a, b);
            perChain[c] = planner.Frames - f;
            Assert.Equal(0, P.Differ(got, song.Wanted[c], a, b));   // fail closed against a fresh Build of this song
        }

        clock.Stop();
        SegmentStoreStats after = store.Stats();
        output.WriteLine($"{label}: 20/20 chains bit for bit with a fresh Build; recomputed {planner.Frames - frames} frames "
            + $"(instrument {planner.InstrumentFrames}, effect {planner.EffectFrames} so far), ledger: {ledger.Advanced - advanced} bars rendered / {ledger.Reused - reused} found, "
            + $"{planner.KeyEvaluations - keys} keys worked out, segments: {after.Hits - before.Hits} hit, {after.Misses + after.PartialHits - before.Misses - before.PartialHits} not held, "
            + $"{after.FramesPublished - before.FramesPublished} frames published, held {after.BytesHeld / 1048576.0:0.0} MiB, {clock.Elapsed.TotalMilliseconds:0} ms");
        return clock.Elapsed.TotalMilliseconds;
    }

    private void Convergence(string label, Planner planner, IEnumerable<string> blocks)
    {
        foreach (string block in blocks)
        {
            int[] bars = [.. planner.AdvancedBars.Where(x => x.Block == block).Select(x => x.Bar)];
            string range = bars.Length > 0 ? $" ({bars.Min() + 1}..{bars.Max() + 1}), contiguous {bars.Max() - bars.Min() + 1 == bars.Length}" : " (its state at every bar came from the ledger)";
            output.WriteLine($"  {label}: {block} rendered {bars.Length} bars" + range);
        }
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_note_edit_in_bar_5_recomputes_only_the_bars_it_can_change_and_an_effect_edit_the_chain()
    {
        const long Bar21 = P.Bar * 20L;
        using EngineRig rig = await EngineRig.CreateAsync();
        string Song(string chords, string? block = null, string? line = null) => C.TwentyChains(chords, out _, block, line);

        C.Song baseSong = await C.BuildAsync(rig, Song(Pattern(Bars)), Ends());
        C.Song noteEdit = await C.BuildAsync(rig, Song(Pattern(Bars, 4)), Ends());
        C.Song effectEdit = await C.BuildAsync(rig, Song(Pattern(Bars), "c3e1", "decay 45 %"), Ends());
        // the edit is in bar 5 and nowhere else (one chord a bar)
        using (JsonDocument x = JsonDocument.Parse(baseSong.Notes["solo"]))
        using (JsonDocument y = JsonDocument.Parse(noteEdit.Notes["solo"]))
        {
            int[] bars = [.. x.RootElement.GetProperty("notes").EnumerateArray().Zip(y.RootElement.GetProperty("notes").EnumerateArray()).Where(p => p.First.GetRawText() != p.Second.GetRawText())
                .Select(p => p.First.GetProperty("bar").GetInt32()).Distinct()];
            Assert.Equal([5], bars);
        }

        StateLedger ledger = new();
        SegmentStore store = new(2L << 30, P.Bar, maxSegmentBars: 1);
        Planner Planner(C.Song s) => new(EngineRig.Spec, s.Doc, s.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, ledger);

        Planner p0 = Planner(baseSong);
        Run("1. base song, bar 21, cold (the state pass of every block up to bar 21 is in this)", baseSong, p0, ledger, store, Bar21, Bar21 + P.Bar, out _);
        output.WriteLine($"   states: {ledger.HeldStates} held, {ledger.StateBytes / 1024.0:0} KiB, {ledger.Transitions.Count} transitions");
        Planner p0b = Planner(baseSong);
        Run("2. the same request again, a new planner (memory of keys empty, ledger and store kept)", baseSong, p0b, ledger, store, Bar21, Bar21 + P.Bar, out _);

        Planner p1 = Planner(noteEdit);
        Run("3. note edit in bar 5 of chain 0 (a clip only chain 0 plays), bar 21", noteEdit, p1, ledger, store, Bar21, Bar21 + P.Bar, out long[] noteWork);
        Convergence("note edit", p1, ["i0", "c0e0", "c0e1"]);
        output.WriteLine("  segments made after the note edit: " + string.Join(", ", p1.MadeSegments.Select(x => $"{x.Block} bar {x.Bar + 1}")));
        Assert.True(noteWork[0] > 0, "chain 0 is recomputed");
        Assert.Equal(0, noteWork.Skip(1).Sum());   // no other chain does any work

        // every bar of the edited chain, not only bar 21: the bars the edit changed, the converging ones and the rest (a stale or mixed segment would show here)
        long length = baseSong.Wanted[0][0].LongLength;
        Assert.Equal(0, P.Differ(p1.Range(noteEdit.Ends[0], 0, length), noteEdit.Wanted[0], 0, length));
        Assert.NotEqual(0, P.Differ(baseSong.Wanted[0], noteEdit.Wanted[0], 0, length));   // the edit does change the sound of this chain

        Planner p2 = Planner(effectEdit);
        Run("4. effect edit (chain 3's reverb decay), bar 21", effectEdit, p2, ledger, store, Bar21, Bar21 + P.Bar, out long[] effectWork);
        Convergence("effect edit", p2, ["i3", "c3e0", "c3e1"]);
        output.WriteLine("  segments made after the effect edit: " + string.Join(", ", p2.MadeSegments.Select(x => $"{x.Block} bar {x.Bar + 1}")));
        Assert.True(effectWork[3] > 0);
        Assert.Equal(0, Enumerable.Range(0, Chains).Where(c => c != 3).Sum(c => effectWork[c]));

        Assert.Equal(0, P.Differ(p2.Range(effectEdit.Ends[3], 0, length), effectEdit.Wanted[3], 0, length));
        Assert.NotEqual(0, P.Differ(baseSong.Wanted[3], effectEdit.Wanted[3], 0, length));

        // what whole-block keys (step 1) cost for the same note edit: the checkpoints of the chain's three blocks over the whole take, then the bar
        Planner maker = new(EngineRig.Spec, noteEdit.Doc, noteEdit.Notes, Bars, P.FromStart);
        Checkpoints fresh = new();
        foreach (string block in new[] { "i0", "c0e0", "c0e1" })
        {
            if (block == "i0") maker.MakeCheckpoints(block, fresh);
            else maker.MakeEffectCheckpoints(block, fresh);
        }

        Planner step1 = new(EngineRig.Spec, noteEdit.Doc, noteEdit.Notes, Bars, P.FromStart, Start.Checkpoint, fresh);
        long f0 = step1.Frames;
        step1.Range(noteEdit.Ends[0], Bar21, Bar21 + P.Bar);
        output.WriteLine($"step 1 (whole-block keys) for the note edit of chain 0: {maker.Frames} frames to remake the checkpoints of the chain "
            + $"+ {step1.Frames - f0} frames for the bar = {maker.Frames + step1.Frames - f0} "
            + $"(here: {noteWork[0]})");

        // the key cost: a planner that knows nothing of the song works out every key of the 20 chains over 32 bars from the ledger
        Planner walk = Planner(baseSong);   // first the states of the whole song (a reverse at bar m reads the mirrored bar, so low bars need the end of its input)
        for (int c = 0; c < Chains; c++)
        {
            for (int m = 0; m < Bars; m++) walk.SegKey(baseSong.Ends[c], (long)m * P.Bar, (long)(m + 1) * P.Bar);
        }

        output.WriteLine($"the state pass of the whole 32-bar song: {walk.Frames} frames, {walk.AdvancedBars.Count} bars rendered");
        int advancedBefore = ledger.Advanced;
        Planner keys = Planner(baseSong);
        Stopwatch clock = Stopwatch.StartNew();
        int count = 0;
        for (int c = 0; c < Chains; c++)
        {
            for (int m = 0; m < Bars; m++)
            {
                keys.SegKey(baseSong.Ends[c], (long)m * P.Bar, (long)(m + 1) * P.Bar);
                count++;
            }
        }

        clock.Stop();
        output.WriteLine($"key cost: {count} bar keys of the chain ends in {clock.Elapsed.TotalMilliseconds:0} ms with {keys.KeyEvaluations} keys worked out "
            + $"({keys.KeyEvaluations / clock.Elapsed.TotalSeconds:0} per second), ledger {ledger.Advanced} bars rendered in all, nothing rendered here: {keys.Frames == 0}");
        output.WriteLine($"  keys planner rendered {ledger.Advanced - advancedBefore} bars: " + string.Join(", ", keys.AdvancedBars.Take(12).Select(x => $"{x.Block}@{x.Bar + 1}")));
        Assert.Equal(0, keys.Frames);
        SegmentStoreStats end = store.Stats();
        output.WriteLine($"store at the end: {end.Segments} segments, {end.BytesHeld / 1048576.0:0.0} MiB held, hits {end.Hits}");

        static List<string> Ends() => TwentyEnds();
    }

    // T15 (plan/pulse/segments-on-demand.md): the ledger held every state of every bar visited (1.4 GB after three windows of Transcendence, 8 GB in the end)
    [Fact]
    [Trait("Speed", "Slow")]
    public async Task A_ledger_over_its_bound_lets_states_go_and_the_sound_stays_the_builds()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        C.Song song = await C.BuildAsync(rig, C.TwentyChains(Pattern(Bars), out _), TwentyEnds());
        long length = song.Wanted[0][0].LongLength;
        Planner Make(StateLedger l, SegmentStore store) => new(EngineRig.Spec, song.Doc, song.Notes, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(), store, l);

        // every bar of every chain in turn, the ledger sees all the states: once with the default bound (nothing is let go at this size), once with 600 KiB
        void Walk(Planner planner)
        {
            for (long a = 0; a < length; a += P.Bar)
            {
                for (int c = 0; c < Chains; c++) Assert.Equal(0, P.Differ(planner.Range(song.Ends[c], a, a + P.Bar), song.Wanted[c], a, a + P.Bar));
            }
        }

        StateLedger full = new();
        Walk(Make(full, new SegmentStore(2L << 30, P.Bar, maxSegmentBars: 1)));
        Assert.Equal(0, full.Evicted);

        StateLedger ledger = new() { Spacing = 4, Dense = 3, MaxStateBytes = 600 * 1024 };
        Walk(Make(ledger, new SegmentStore(2L << 30, P.Bar, maxSegmentBars: 1)));
        Assert.True(ledger.Evicted > 0, "states were let go");
        Assert.True(ledger.PeakStateBytes < full.PeakStateBytes / 2, $"peak {ledger.PeakStateBytes} bytes against {full.PeakStateBytes} without the bound");
        // the states at bar 0 alone are over this bound, so every state made is let go at once: a block read bar after bar goes on from the state it made last, never from bar 0
        // again at every bar (#2967: that was quadratic and ran for more than 15 minutes; with it about 2,000 bars are made again)
        Assert.True(ledger.RecomputedBars < 8L * Chains * Bars, $"{ledger.RecomputedBars} bars made again");

        // a seek into bar 21 with a store that holds nothing: the state it starts from was let go and is made again from the checkpoint before it
        long again = ledger.RecomputedBars;
        long bar21 = 20L * P.Bar;
        Planner second = Make(ledger, new SegmentStore(2L << 30, P.Bar, maxSegmentBars: 1));
        for (int c = 0; c < Chains; c++) Assert.Equal(0, P.Differ(second.Range(song.Ends[c], bar21, bar21 + P.Bar), song.Wanted[c], bar21, bar21 + P.Bar));
        output.WriteLine($"ledger peak {ledger.PeakStateBytes / 1024} KiB against {full.PeakStateBytes / 1024} KiB, {ledger.Evicted} let go, "
            + $"{ledger.RecomputedBars - again} bars made again by the seek");
    }

    // the names of the last block of each chain, as TwentyChains makes them
    private static List<string> TwentyEnds()
    {
        C.TwentyChains("Am F C G", out List<string> ends);
        return ends;
    }
}
