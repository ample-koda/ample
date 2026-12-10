using System.IO;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>The models of the special editors of groups F and I (plan/native-studio-gaps.md): engine, seeds, automation, lyrics, speech, templates, beats, clipper, MIDI.</summary>
public sealed class SpecialEditorModelTests
{
    private static readonly SpecData Spec = LoadSpec();

    [Fact]
    public void The_engine_field_reads_and_writes_route_and_model_and_says_what_stops_the_build()
    {
        Assert.Equal(("faer", "xl-turbo"), EngineChoice.Parse("\"faer:xl-turbo\""));
        Assert.Equal(("local", string.Empty), EngineChoice.Parse("local"));
        Assert.Equal(string.Empty, EngineChoice.Format(string.Empty, "turbo"));   // the project default: the line goes
        Assert.Equal("\"local:sft\"", EngineChoice.Format("local", "sft"));
        Assert.Equal("\"faer\"", EngineChoice.Format("faer", " "));
        Assert.Equal("\"local:ab\"", EngineChoice.Format("local", "a\"b"));
        Assert.False(EngineChoice.TakesModel("voice-clone"));
        Assert.Contains("AMP5380", EngineChoice.Problem("faer", string.Empty, new EngineServers(false, false, null)), StringComparison.Ordinal);
        Assert.Contains("not reachable", EngineChoice.Problem("faer", string.Empty, new EngineServers(true, false, null)), StringComparison.Ordinal);
        EngineServers models = new(true, true, [("a.gguf", false, true)]);
        Assert.Contains("AMP5382", EngineChoice.Problem("local", "a.gguf", models), StringComparison.Ordinal);
        Assert.Equal(string.Empty, EngineChoice.Problem("faer", "a.gguf", models));
        Assert.Contains("Neither", EngineChoice.Problem("faer", "b.gguf", models), StringComparison.Ordinal);
        Assert.Equal(string.Empty, EngineChoice.Problem("faer", string.Empty, null));   // nothing known: nothing said
    }

    [Fact]
    public void The_freeze_ladder_writes_the_header_and_a_seed_is_a_64_bit_number()
    {
        const string Song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\nace-music song at 1 for 4 {\n  prompt \"x\"\n}\n";
        AmpleDocument doc = Parser.Parse(Song, Spec);
        Func<string, AmpleDocument> parse = t => Parser.Parse(t, Spec);
        (string? plan, string? error) = FreezeLadder.WithLevel(doc, Song, "song", "plan", parse);
        Assert.Null(error);
        Assert.Contains("ace-music song at 1 for 4 freeze plan {", plan, StringComparison.Ordinal);
        Assert.Equal("plan", FreezeLadder.LevelOf(parse(plan!).Blocks[0]));
        (string? baked, _) = FreezeLadder.WithLevel(parse(plan!), plan!, "song", "take", parse);
        Assert.Equal("take", FreezeLadder.LevelOf(parse(baked!).Blocks[0]));
        (string? free, _) = FreezeLadder.WithLevel(parse(baked!), baked!, "song", "free", parse);
        Assert.Equal("free", FreezeLadder.LevelOf(parse(free!).Blocks[0]));
        Assert.DoesNotContain("bake", free, StringComparison.Ordinal);
        Assert.NotNull(FreezeLadder.WithLevel(doc, Song, "song", "frozen", parse).Error);
        Assert.Equal(ulong.MaxValue, FreezeLadder.ParseSeed("18446744073709551615"));
        Assert.Null(FreezeLadder.ParseSeed("18446744073709551616"));
        Assert.Null(FreezeLadder.ParseSeed("-1"));
        Assert.Null(FreezeLadder.ParseSeed("12a"));
        Assert.Equal(["lm_seed", "seed"], FreezeLadder.SeedNames(Spec.Templates["ace-music"]).Order(StringComparer.Ordinal));
        Assert.Equal("changes the result", FreezeLadder.OutcomeLabel("changes-the-result"));
    }

    [Fact]
    public void Automation_curves_are_read_written_and_followed_as_the_web_does()
    {
        Assert.Equal([new AutoPoint(1, -60), new AutoPoint(4.5, 3)], AutomationModel.Parse("auto(4.5:+3dB, 1:-60)"));
        Assert.Null(AutomationModel.Parse("auto(0.5s:-60)"));
        Assert.True(AutomationModel.Unreadable("auto(0.5s:-60)"));
        Assert.False(AutomationModel.Unreadable("-6 dB"));
        Assert.Null(AutomationModel.Parse("auto(1:99999999999999999999)"));   // never an overflow
        Assert.Equal("auto(1:-6, 4.5:3)", AutomationModel.Format([new AutoPoint(4.5, 3), new AutoPoint(1, -6), new AutoPoint(1, -6)]));
        Assert.Equal([new AutoPoint(1, -6), new AutoPoint(16, -6)], AutomationModel.StartingPoints("-6 dB", 0, 16));
        Assert.Equal(-30, AutomationModel.ValueAt([new AutoPoint(1, -60), new AutoPoint(3, 0)], 2));
        Assert.Equal(1000, AutomationModel.ValueAt([new AutoPoint(1, 100), new AutoPoint(3, 10000)], 2, log: true)!.Value, 6);
        Assert.Equal(new AutoPoint(8, 5), AutomationModel.InWidestGap([new AutoPoint(1, 5), new AutoPoint(16, 5)], 16));
        Assert.Equal([new AutoPoint(4, 2)], AutomationModel.Move([new AutoPoint(1, 1), new AutoPoint(4, 9)], 0, new AutoPoint(4, 2)));   // lands on the other: replaces it
        AutoRange cutoff = AutomationModel.RangeOf("filter", "cutoff")!;
        Assert.True(cutoff.Log);
        Assert.Equal(632, AutomationModel.ValueOfPart(cutoff, 0.5));   // the middle of 20 Hz to 20 kHz on a log axis
        Assert.Equal(new AutoRange(-100, 100, "%"), AutomationModel.RangeOf("pitch", "semitones", new Dictionary<string, string> { ["range"] = "12" }));
        Assert.Null(AutomationModel.RangeOf("pitch", "gain"));
        Assert.Equal((5, 8), AutomationModel.PreviewWindow(9, 32));
        Assert.Equal((1, 4), AutomationModel.PreviewWindow(2, 4));
        Assert.True(AutomationModel.IsAutomation(" lfo(1, 2)"));
    }

    [Fact]
    public void Lyrics_rows_tags_checks_and_lrc_follow_the_web()
    {
        (IReadOnlyList<LyricRow> rows, IReadOnlyList<int> bad) = LyricsModel.Parse("[Verse]\n[bar 2] hello there\n\nnot a line\n[bar 1.5] first\n");
        Assert.Equal([new LyricRow(0, "[Verse]", true), new LyricRow(2, "hello there"), new LyricRow(1.5, "first")], rows);
        Assert.Equal([4], bad);
        Assert.False(LyricsModel.IsSorted(rows));
        IReadOnlyList<LyricRow> sorted = LyricsModel.SortByTime([new LyricRow(0, "[Verse]", true), new LyricRow(5, "b"), new LyricRow(0, "[Chorus]", true), new LyricRow(2, "a")]);
        Assert.Equal(["[Chorus]", "a", "[Verse]", "b"], sorted.Select(r => r.Text));   // a tag stays before its line
        Assert.Equal("[Verse]\n[bar 2] hello there\n[bar 1.5] first\n", LyricsModel.Format(rows));
        IReadOnlyList<LyricCheck> checks = LyricsModel.Checks(rows, 2, 3, 120, 4, false);
        Assert.Contains(checks, c => c.Severity == "error" && c.Message.Contains("comes before", StringComparison.Ordinal));
        Assert.Contains(checks, c => c.Message.Contains("starts before the lyrics part", StringComparison.Ordinal));
        Assert.Contains(LyricsModel.Checks([new LyricRow(1, "one two three four five six seven eight nine"), new LyricRow(1.25, "x")], 1, null, 120, 4, false),
            c => c.Message.Contains("words per second", StringComparison.Ordinal));
        Assert.Equal(2, LyricsModel.CurrentRow([new LyricRow(1, "a"), new LyricRow(0, "[T]", true), new LyricRow(3, "b")], 3.5));
        Assert.Equal(-1, LyricsModel.CurrentRow([new LyricRow(2, "a")], 1));
        Assert.Equal("01:00.00", LyricsModel.LrcTime(59.995));
        Assert.Equal("[00:02.00] go\n", LyricsModel.ExportLrc([new LyricRow(2, "go"), new LyricRow(0, "[T]", true)], 120, 4));
        IReadOnlyList<LyricRow> imported = LyricsModel.Import("[00:02.00] <b>go</b>\n1\n00:00:04,000 --> 00:00:05,000\nline one\nline two\n\n", 120, 4);
        Assert.Equal([new LyricRow(2, "go"), new LyricRow(3, "line one line two")], imported);
    }

    [Fact]
    public void Speech_literals_and_the_changes_of_a_voice_follow_the_web()
    {
        Assert.Equal("\"a \\\"b\\\" \\\\ c\\nd\"", SpeechModel.Quote("a \"b\" \\ c\r\nd"));
        Assert.Equal("a \"b\" \\ c\nd", SpeechModel.Unquote(SpeechModel.Quote("a \"b\" \\ c\nd")));
        Assert.False(SpeechModel.IsQuoted("\"abc\\\""));
        Assert.Equal("plain", SpeechModel.Unquote("plain"));
        Assert.Null(SpeechModel.FliteProblem("HH AH0 L OW1"));
        Assert.NotNull(SpeechModel.FliteProblem("HH QQ"));
        Assert.Equal("flite:slt", SpeechModel.VoiceKey("flite", "slt"));
        Assert.Equal("flite", SpeechModel.VoiceKey("flite", "kal16"));
        IReadOnlyList<(string Name, string Value)> toSlt = SpeechModel.VoiceChanges(
            "flite:slt", new Dictionary<string, string> { ["pitch_hz"] = "95 Hz", ["phonemes"] = "\"HH\"" }, true, "hello");
        Assert.Equal([("engine", "\"flite\""), ("voice", "\"slt\""), ("pitch_hz", string.Empty), ("phonemes", string.Empty), ("text", "\"hello\"")], toSlt);
        IReadOnlyList<(string Name, string Value)> toRetro = SpeechModel.VoiceChanges(
            "retro", new Dictionary<string, string> { ["pitch_hz"] = "95 Hz", ["voice"] = "\"kal16\"", ["lead_trim"] = "\"on\"" }, false, string.Empty);
        Assert.Equal([("engine", "\"retro\""), ("pitch_hz", "105 Hz"), ("voice", string.Empty), ("lead_trim", string.Empty)], toRetro);
        Dictionary<string, string> tagged = new() { ["lexicon"] = "\"a = AH0\"", ["text"] = "\"<emph>say</emph> this<break/>\"" };
        Assert.Equal(
            [("engine", "\"humanico\""), ("lexicon", string.Empty), ("text", "\"say this\"")],
            SpeechModel.VoiceChanges("humanico", tagged, false, string.Empty));
        Assert.Equal([("engine", "\"flite\""), ("pitch_hz", "95 Hz")], SpeechModel.VoiceChanges("flite", new Dictionary<string, string>(), false, string.Empty));
        Assert.Equal([("mode", "\"words\""), ("phonemes", string.Empty), ("text", "\"hi\"")], SpeechModel.ModeChanges("words", true, "hi"));
        Assert.Equal([("text", "\"hi\""), ("phonemes", string.Empty)], SpeechModel.FieldChanges(false, "hi"));
        Assert.Equal([("phonemes", string.Empty)], SpeechModel.FieldChanges(true, string.Empty));
    }

    [Fact]
    public void A_template_is_checked_filled_moved_and_put_in_under_free_names()
    {
        const string Json = "{\"format\":1,\"id\":\"groove\",\"name\":\"Groove\",\"say\":\"\",\"source\":\"drums kit at 1 for 4 {\\n  swing {{swing}}\\n}\\n"
            + "volume v at 1 for 4 {\\n  from kit.audio -> audio\\n  gain auto(1:-6, 0.5s:0, 3:-3)\\n}\",\"settings\":[{\"name\":\"swing\",\"default\":\"10\"}]}";
        ProjectTemplate t = TemplateInsert.Read(Json, "templates/groove.json")!;
        Assert.NotNull(t);
        Assert.Null(TemplateInsert.Read("{\"format\":1,\"id\":\"X\",\"name\":\"n\",\"source\":\"a\"}", "x"));   // the id must be lower case
        Assert.Contains("{{other}} has no setting", TemplateInsert.Problems(System.Text.Json.Nodes.JsonNode.Parse(
            "{\"format\":1,\"id\":\"a\",\"name\":\"n\",\"source\":\"{{other}}\",\"settings\":[]}")!.AsObject()));
        string song = "composition \"s\" { ample 1  tempo 100  master-seed 1 }\ndrums kit at 1 for 2 {\n}\n";
        (string text, IReadOnlyDictionary<string, string> map, bool dropped) = TemplateInsert.Insert(song, t, new Dictionary<string, string> { ["swing"] = "20" }, 5);
        Assert.False(dropped);
        Assert.Equal("kit-2", map["kit"]);
        Assert.Contains("drums kit-2 at 5 for 4 {", text, StringComparison.Ordinal);
        Assert.Contains("swing 20", text, StringComparison.Ordinal);
        Assert.Contains("from kit-2.audio -> audio", text, StringComparison.Ordinal);
        Assert.Contains("gain auto(5:-6, 0.5s:0, 7:-3)", text, StringComparison.Ordinal);   // seconds stay
        Assert.Equal(2, TemplateInsert.BlockRanges(text).Count(r => r.Name.StartsWith("kit", StringComparison.Ordinal)));
        Assert.Equal("drums a at 3 for 4, 9 for 2 {", TemplateInsert.ShiftBars("drums a at 1 for 4, 7 for 2 {", 2));
    }

    [Fact]
    public void A_beat_goes_on_the_voices_of_a_kit_and_becomes_one_drums_block()
    {
        IReadOnlyList<BeatVoice> beat = BeatModel.ParseGrid("kick:x... @l-6 hat:..x. openhat:...x on the last bar");
        Assert.Equal(["kick", "hat", "openhat"], beat.Select(v => v.Voice));
        Assert.Equal(["@l-6"], beat[0].Mods);
        IReadOnlyDictionary<string, string?> map = BeatModel.MapVoices(beat.Select(v => v.Voice), ["BD", "hat"]);
        Assert.Equal("BD", map["kick"]);
        Assert.Equal("hat", map["hat"]);
        Assert.Equal("hat", map["openhat"]);   // the open hat falls back to the hat
        (string grid, IReadOnlyList<string> skipped) = BeatModel.GridOnKit(beat, map);
        Assert.Equal("BD:x... @l-6 hat:..xx", grid);   // two voices on one are put together
        Assert.Empty(skipped);
        Assert.Equal(["tom"], BeatModel.GridOnKit([new BeatVoice("tom", "x", [])], BeatModel.MapVoices(["tom"], ["snare"])).Skipped);
        Assert.Equal("in range", BeatModel.TempoFit(100, 90, 110).Kind);
        Assert.Equal("double", BeatModel.TempoFit(50, 90, 110).Kind);
        Assert.Equal("half", BeatModel.TempoFit(200, 90, 110).Kind);
        Assert.Equal("my-beat-1", BeatModel.BlockNameOf("My Beat #1"));
        string source = BeatModel.DrumsSource("b", "kits/a", "kick:x...", "snare:xxxx", 3, 8, 10, 0);
        Assert.Equal("drums b at 3 for 8 {\n  kit \"kits/a\"\n  patterns groove=kick:x... / fill=snare:xxxx\n  song groove*7 fill\n  swing 10\n}", source);
        AmpleDocument parsed = Parser.Parse("composition \"s\" { ample 1  tempo 100  master-seed 1 }\n" + source + "\n", Spec);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Severity == Severity.Error);
    }

    [Fact]
    public void The_clipper_keeps_a_part_inside_the_file_and_zooms_around_the_pointer()
    {
        ClipRegion r = new(10, "2s", "1");   // an end before the start: the whole file
        Assert.Equal((0, 10), (r.Start, r.End));
        Assert.True(r.Whole);
        r.Span(6, 3);
        Assert.Equal((3, 6), (r.Start, r.End));
        r.SetStart(9);
        Assert.Equal(6 - ClipRegion.MinPart, r.Start, 6);
        r.SetEnd(-1);
        Assert.Equal(r.Start + ClipRegion.MinPart, r.End, 6);
        r.Zoom(5, 0.5);
        Assert.Equal((2.5, 7.5), (r.ViewStart, r.ViewEnd));
        r.Pan(10);
        Assert.Equal(10, r.ViewEnd, 6);
        r.ShowAll();
        Assert.Equal(0.5, r.PartOf(5), 6);
        Assert.Equal(1.5, ClipRegion.Seconds("1.5s"));
    }

    [Fact]
    public void Variants_seeds_marks_and_module_names()
    {
        VariantView v = new("take1", 0, "candidate", [("$seed", "1", "2"), ("cfg", "3", "4")]);
        Assert.Equal([("cfg", "4")], VariantMarks.Apply(v));
        Assert.Equal("resing", VariantMarks.KindOf("performance"));
        VariantMarks.Score("take-x", "150");
        Assert.Equal(100, VariantMarks.Of("take-x").Score);
        VariantMarks.Flag("take-x", "good");
        VariantMarks.Flag("take-x", "good");
        Assert.Equal(string.Empty, VariantMarks.Of("take-x").Flag);   // a second click takes it away
        Assert.Equal("lead-midi-2", SongDocument.VariantModuleName("lead", n => n == "lead-midi"));
        Assert.Equal("a-b-midi", SongDocument.VariantModuleName("a b", _ => false));
        Assert.Equal("C4", MidiEventsModel.NoteName(60));
        Assert.Equal("A#-1", MidiEventsModel.NoteName(10));
    }

    [Fact]
    public void A_fix_drawn_on_the_pitch_line_is_written_as_the_engine_reads_it()
    {
        Assert.Equal("4.2s-4.7s E4", EffectPanels.FixText(4.7, 4.2, 64));
        Assert.Equal("1s-1.05s off", EffectPanels.FixText(1, 1, null));
        string text = EffectPanels.WithFix(["2s-3s C4"], EffectPanels.FixText(4.2, 4.7, 64));
        Assert.Equal("2s-3s C4; 4.2s-4.7s E4", text);
        IReadOnlyList<Ample.Audio.Engine.AutotuneFix> read = Ample.Audio.Engine.AutotuneFixes.Parse(text, 1000, 2000);
        Assert.Equal([60, 64], read.Select(f => f.Note));
        Assert.Equal(4200, read[1].From);
    }

    [Fact]
    public void Chords_get_their_roman_numerals_in_the_key()
    {
        (int root, bool minor) = MelodyText.KeyOf(null, MelodyText.ParseChord("Am"));
        Assert.Equal((9, true), (root, minor));
        Assert.Equal(["i", "VI", "III", "VII"], "Am F C G".Split(' ').Select(c => MelodyText.Roman(MelodyText.ParseChord(c), root, minor)));
        Assert.Equal(["I", "V7", "vi", "IVmaj7"], "C G7 Am Fmaj7".Split(' ').Select(c => MelodyText.Roman(MelodyText.ParseChord(c), 0, false)));
        Assert.Equal((6, true), MelodyText.KeyOf("F# minor", null));
        Assert.Equal((10, false), MelodyText.KeyOf("Bb", null));
    }

    [Fact]
    public void A_drag_is_heard_as_the_values_it_changed()
    {
        IReadOnlyList<(string Name, string Value)> changed = EffectPanels.Changed(
            new Dictionary<string, string> { ["low"] = "0 dB", ["low_hz"] = "250 Hz" }, new Dictionary<string, string> { ["low"] = "6 dB", ["low_hz"] = "250 Hz", ["mid"] = "1 dB" });
        Assert.Equal([("low", "6 dB"), ("mid", "1 dB")], changed);
    }

    [Fact]
    public void The_typed_arguments_of_the_note_language_are_offered_by_the_shared_language_queries()
    {
        SongLanguage language = new(Spec, t => Parser.Parse(t, Spec));
        string text = "composition \"p\" { ample 1  tempo 100  master-seed 3 }\nmidi-clip m at 2 for auto {\n  notes walk(C, ";
        (IReadOnlyList<CodeCompletion> items, _) = language.Complete(text, 3, 17);
        Assert.Contains(items, i => i.Label == "dorian");
        Assert.DoesNotContain(items, i => i.Label == "F#");
        Assert.NotNull(language.Signature(text, 3, 17));
    }

    [Fact]
    public void An_editor_path_never_leaves_the_project_or_reads_the_private_folder()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-edit-" + Path.GetRandomFileName());
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "lyrics"));
            Directory.CreateDirectory(Path.Combine(root, ".ample"));
            File.WriteAllText(Path.Combine(root, "lyrics", "a.lyr"), "[bar 1] hi\n");
            File.WriteAllText(Path.Combine(root, ".ample", "secret"), "x");
            Assert.Equal("[bar 1] hi\n", ProjectFileAccess.ReadText(root, "\"lyrics/a.lyr\""));
            Assert.Equal(string.Empty, ProjectFileAccess.ReadText(root, "lyrics/new.lyr"));   // not there yet: an empty text
            foreach (string bad in new[] { ".ample/secret", "./.ample/secret", "lyrics/../.ample/secret", ".AMPLE/secret", "../x.lyr", "..\\x.lyr", "C:/Windows/win.ini", string.Empty })
            {
                Assert.Null(ProjectFileAccess.Resolve(root, bad));
            }
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, true);
        }
    }

    private static SpecData LoadSpec()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "spec"))) dir = Path.GetDirectoryName(dir);
        return SpecRoot.At(dir ?? throw new DirectoryNotFoundException("spec")).LoadSpecData();
    }
}
