using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Streaming;
using Ample.Engine.Engine;
using Ample.Language;
using Xunit.Abstractions;
using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// #3152: what a midi-clip writes besides its notes sounds live as it does in the build. The build turns the volume, expression and pan of the clip into gains on the
/// take of every instrument (<see cref="ClipControls.Apply"/>); the live twins left them out, so a clip with volume -6 was 6 dB too loud in Fuse and Pulse. Every
/// expectation here is the take of the build.
/// </summary>
public sealed class ClipLevelsLiveTests(ITestOutputHelper output)
{
    private const int Bars = 3;
    private const string Melody = "1:0:1.5:57:110 1:1:1:64:120 1:2.5:0.75:60:127 2:0:2:55:127 2:1:0.5:67:120 2:3.5:0.5:62:127 3:0:3:60:100";

    /// <summary>The instruments that play the notes of a clip, each with a body that sounds.</summary>
    private static readonly Dictionary<string, string> Bodies = new(StringComparer.Ordinal)
    {
        ["synth"] = string.Empty,
        ["synth 2.0"] = "  voice { polyphony 4 }\n",
        ["piano"] = string.Empty,
        ["bass"] = string.Empty,
        ["sampler"] = "  file tone.wav\n",
        ["drum-voice"] = "  kit ample-circuit\n",
        ["delay-llama"] = string.Empty,
        ["mda-epiano"] = string.Empty,
        ["mda-dx10"] = string.Empty,
        ["mda-piano"] = string.Empty,
        ["opl"] = "  preset wide-organ\n",
        ["macro"] = string.Empty,
        ["modal"] = string.Empty,
        ["physical"] = string.Empty,
        ["miauw"] = string.Empty,
        ["drums"] = "  pattern \"kick:x...x...x...x... snare:....x.......x...\"\n",   // the clip is on its trigger input
        ["gm"] = "  file font.sf2\n  program 5\n",
        ["midi-render"] = "  file font.sf2\n  program 5\n",
    };

    /// <summary>The blocks with notes and a sound that are not in <see cref="Bodies"/>, and why. A new one makes <see cref="Every_block_that_plays_notes_is_named_here"/> fail.</summary>
    private static readonly Dictionary<string, string> Elsewhere = new(StringComparer.Ordinal)
    {
        ["ace-music"] = "made by a program, plays its take",
        ["ai-voice"] = "made by a program, plays its take",
        ["guitar"] = "has no twin without a sample set; with one it is the player of the piano",
        ["speech"] = "plays its take",
        ["plugin-instrument"] = "A_twin_from_outside_gets_the_levels_too",
        ["tracker"] = "plays no levels of a clip, in the build neither (ClipLevelCurve.AppliesTo)",
        ["autotune"] = "An_effect_that_reads_notes_has_no_live_twin",
        ["ringmod"] = "An_effect_that_reads_notes_has_no_live_twin",
    };

    /// <summary>A value of every parameter of a midi-clip that is not its music. A new parameter makes <see cref="Every_parameter_of_a_clip_sounds_live_as_in_the_build"/> fail.</summary>
    private static readonly Dictionary<string, string> Written = new(StringComparer.Ordinal)
    {
        ["bend"] = "auto(1:0, 2:100)",
        ["bend_range"] = "12",
        ["modwheel"] = "auto(1:0, 3:100)",
        ["volume"] = "-6",
        ["expression"] = "auto(1:0, 3:-12)",
        ["pan"] = "-35",
        ["sustain"] = "on",
        ["reverb_send"] = "50",
        ["chorus_send"] = "50",
        ["cc"] = "\"74=auto(1:20, 3:100) 67=127\"",
        ["pressure_events"] = "key",
        ["offset"] = "-1bars",
    };

    // these are the notes themselves, or say nothing about the sound
    private static readonly string[] Music = ["ppq", "chords", "melody", "melody-lengths", "notes", "scale", "bars", "loop", "placements", "bends"];

    private sealed record Built(AmpleDocument Doc, byte[] Notes, short[][] Keys, short[][] Master, int Ample, string Root);

    private static string Song(string type, string levels, int ample = 1, string more = "") =>
        $"composition \"levels\" {{ ample {ample}  tempo 120  master-seed 7 }}\nmidi-clip tune at 1 for {Bars} {{\n  notes \"{Melody}\"\n{levels}}}\n"
        + $"{type.Split(' ')[0]} keys at 1 for {Bars} {{\n{Bodies.GetValueOrDefault(type)}{more}  from tune.notes -> {(type == "drums" ? "trigger" : "notes")}\n}}\n"
        + "master master {\n  from keys.audio -> audio\n}\n";

    private static async Task<EngineRig> RigAsync()
    {
        EngineRig rig = await EngineRig.CreateAsync();
        string root = global::Ample.Testing.RepoRoot.Find(AppContext.BaseDirectory)!;
        File.Copy(Path.Combine(root, "spec-tests", "sf2-twin", "fonts", "plain.sf2"), Path.Combine(rig.ProjectRoot, "font.sf2"));
        File.WriteAllBytes(Path.Combine(rig.ProjectRoot, "tone.wav"), Wav.Encode([.. Enumerable.Range(0, P.Rate).Select(i => (short)((i % 200) * 100 - 10000))], P.Rate));
        return rig;
    }

    private static async Task<Built> BuildAsync(EngineRig rig, string song, int ample = 1)
    {
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(song));
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return new Built(doc, P.NotesOf(rig, report, "tune"), ample >= 3 ? [] : P.Take(rig, report, "keys"), ample >= 3 ? [] : P.Take(rig, report, "master"), ample, rig.ProjectRoot);
    }

    private static IStreamingInstrument? Twin(Built built, byte[]? notes = null, bool floats = false)
    {
        BlockNode node = built.Doc.Blocks.Single(b => b.Name == "keys");
        StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, AmpleVersions.Of(built.Doc), false, floats);
        return StreamingInstruments.Create(
            node, EngineRig.Spec.Templates[node.Type], notes ?? built.Notes, timing, Bars, BuildEngine.RenderSeed(built.Doc, node), built.Root,
            voiceBlocks: DrumKitSources.VoiceBlocks(built.Doc.Blocks));
    }

    private static short[][] Play(IStreamingInstrument twin, long frames, int buffer = 777)
    {
        short[][] y = [new short[frames], new short[frames]];
        int[] chunk = new int[2 * buffer];
        for (long at = 0; at < frames; at += buffer)
        {
            int n = (int)Math.Min(buffer, frames - at);
            twin.Render(chunk, n, 2);
            for (int f = 0; f < n; f++) (y[0][at + f], y[1][at + f]) = ((short)chunk[2 * f], (short)chunk[(2 * f) + 1]);
        }

        return y;
    }

    private static double Rms(short[] x) => Math.Sqrt(x.Sum(v => (double)v * v) / x.Length);

    private static double Db(short[][] live, short[][] take) => 20 * Math.Log10((Rms(live[0]) + Rms(live[1]) + 1e-9) / (Rms(take[0]) + Rms(take[1]) + 1e-9));

    public static TheoryData<string, string> Levels()
    {
        TheoryData<string, string> all = [];
        foreach (string type in Bodies.Keys)
        {
            all.Add(type, "  volume -6\n");
            all.Add(type, "  volume auto(1:0, 2:-3, 3:-20)\n  expression -2\n  pan auto(1:-100, 3:100)\n");
        }

        foreach (string levels in new[] { "  volume -3.5\n", "  expression lfo(2, -12, 0)\n", "  pan -35\n", "  pan 100\n", "  volume -70\n" })
        {
            foreach (string type in new[] { "piano", "mda-epiano" }) all.Add(type, levels);   // a mono take and a stereo one
        }

        return all;
    }

    [Theory]
    [MemberData(nameof(Levels))]
    [Trait("Speed", "Slow")]
    public async Task The_twin_has_the_levels_of_the_clip_as_the_take_of_the_build(string type, string levels)
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song(type, levels)), plain = await BuildAsync(rig, Song(type, string.Empty));
        if (Twin(built) is not { } twin)
        {
            output.WriteLine($"{type}: no twin, it plays its take");
            Assert.Null(Twin(plain));   // for a reason of its own, not for the levels
            return;
        }

        short[][] live = Play(twin, built.Keys[0].Length);
        output.WriteLine($"{type} {levels.ReplaceLineEndings(" ").Trim()}: live is {Db(live, built.Keys):F2} dB from the take, the clip without levels {Db(plain.Keys, built.Keys):F2} dB");
        Assert.NotEqual(plain.Keys[0], built.Keys[0]);   // the levels are heard in the build
        if (type is "gm" or "midi-render") Assert.InRange(Db(live, built.Keys), -0.05, 0.05);   // they play the levels themselves
        else Assert.Equal(0, P.Differ(live, built.Keys, 0, built.Keys[0].Length));
    }

    // a drawn level or pan (random, walk) is heard from ample 4; an older song stays at 0 dB and in the middle, in the build and live
    [Theory]
    [InlineData(4, "volume random(0.5, -30, 0, seed=5)", true)]
    [InlineData(3, "volume random(0.5, -30, 0, seed=5)", false)]
    [InlineData(4, "pan random(0.5, -100, 100, seed=5)", true)]
    [InlineData(3, "pan random(0.5, -100, 100, seed=5)", false)]
    [InlineData(4, "pan walk(0.5, -100, 100, 40, seed=5)", true)]
    public async Task A_random_level_or_pan_is_heard_live_when_the_build_hears_it(int ample, string level, bool heard)
    {
        using EngineRig rig = await RigAsync();
        string Of(string levels) => Song("piano", levels, ample).Replace($"ample {ample} ", $"ample {ample}  takes 16 ", StringComparison.Ordinal);
        Built drawn = await BuildAsync(rig, Of($"  {level}\n")), plain = await BuildAsync(rig, Of($"  {level.Split(' ')[0]} 0\n"));   // a pan that is written makes two sides, also in the middle
        Assert.Equal(heard, P.Differ(drawn.Keys, plain.Keys, 0, plain.Keys[0].Length) > 0);
        Assert.Equal(0, P.Differ(Play(Twin(drawn)!, drawn.Keys[0].Length), drawn.Keys, 0, drawn.Keys[0].Length));
    }

    // a clip that begins again at every placement writes a random level out as points; in a song of before ample 4 only a gm and a midi-render follow them, in the build and live
    [Theory]
    [InlineData("synth", 3, false)]
    [InlineData("synth", 4, true)]
    [InlineData("gm", 3, true)]
    public async Task A_random_level_of_a_clip_that_begins_again_is_heard_live_when_the_build_hears_it(string type, int ample, bool heard)
    {
        using EngineRig rig = await RigAsync();
        string Of(string level) => Song(type, $"  volume {level}\n  placements restart\n", ample)
            .Replace($"ample {ample} ", $"ample {ample}  takes 16 ", StringComparison.Ordinal)
            .Replace($"midi-clip tune at 1 for {Bars}", "midi-clip tune at 1 for 1, 2 for 2", StringComparison.Ordinal);
        Built drawn = await BuildAsync(rig, Of("random(0.5, -30, 0, seed=5)")), plain = await BuildAsync(rig, Of("0"));
        Assert.Equal(heard, P.Differ(drawn.Keys, plain.Keys, 0, plain.Keys[0].Length) > 0);
        short[][] live = Play(Twin(drawn)!, drawn.Keys[0].Length);
        if (type == "gm") Assert.InRange(Db(live, drawn.Keys), -0.05, 0.05);
        else Assert.Equal(0, P.Differ(live, drawn.Keys, 0, drawn.Keys[0].Length));
    }

    // the build bends the sound that has its levels in it: the live twin takes the two steps in the same order
    [Theory]
    [InlineData("synth")]
    [InlineData("piano")]
    [InlineData("drums")]
    public async Task A_clip_with_a_level_and_a_bend_sounds_live_as_in_the_build(string type)
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song(type, "  volume auto(1:0, 3:-20)\n  pan 40\n  bend auto(1:0, 2:100, 3:-50)\n  bend_range 3\n"));
        Assert.Equal(0, P.Differ(Play(Twin(built)!, built.Keys[0].Length), built.Keys, 0, built.Keys[0].Length));
    }

    // 6 dB is a factor of 10^(-6/20) = 0.50119, 32768 times that is 16423; pan -35 is position -11.2 of 32: the right side is sqrt(20.8/64) of the sound, the left sqrt(43.2/64)
    [Fact]
    public async Task The_levels_are_the_numbers_worked_out_by_hand()
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song("piano", "  volume -6\n  pan -35\n"));
        byte[] bare = (await BuildAsync(rig, Song("piano", string.Empty))).Notes;
        short[][] with = Play(Twin(built)!, 2 * P.Bar), without = Play(Twin(built, bare)!, 2 * P.Bar);
        Assert.InRange(Rms(with[0]) / Rms(without[0]), 0.50119 * Math.Sqrt(43.2 / 64) - 0.002, 0.50119 * Math.Sqrt(43.2 / 64) + 0.002);
        Assert.InRange(Rms(with[1]) / Rms(without[1]), 0.50119 * Math.Sqrt(20.8 / 64) - 0.002, 0.50119 * Math.Sqrt(20.8 / 64) + 0.002);
        Assert.Equal((2, 1), (Twin(built)!.Channels, Twin(built, bare)!.Channels));
    }

    [Theory]
    [InlineData("piano")]
    [InlineData("synth")]
    [InlineData("mda-epiano")]
    [InlineData("delay-llama")]
    [InlineData("opl")]
    [InlineData("macro")]
    [Trait("Speed", "Slow")]
    public async Task A_float_twin_has_them_as_floats(string type)
    {
        using EngineRig rig = await RigAsync();
        string song = Song(type, "  volume auto(1:0, 3:-20)\n  expression -2.5\n  pan -35\n", 3);
        Built built = await BuildAsync(rig, song, 3);
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(song));
        using Stream data = rig.Bank.OpenData(rig.Bank.GetTake(report.Blocks.Single(b => b.Block == "keys").TakeId!).Data.First(d => d.Role == "audio").DataId);
        using MemoryStream wav = new();
        data.CopyTo(wav);
        Assert.True(FloatTake.Is(wav.ToArray()));
        (float[] left, float[] right, bool stereo, _) = FloatTake.Decode(wav.ToArray());
        Assert.True(stereo);
        IFloatInstrument twin = Assert.IsAssignableFrom<IFloatInstrument>(Twin(built, floats: true));
        Assert.True(twin.GivesFloat);
        float[] got = new float[2 * left.Length];
        for (int at = 0; at < left.Length; at += 1000) twin.RenderFloat(got.AsSpan(2 * at), Math.Min(1000, left.Length - at), 2);
        for (int i = 0; i < left.Length; i++) Assert.True(got[2 * i] == left[i] && got[(2 * i) + 1] == right[i], $"{type} at {i}");
        // a reader of 16 bits gets the rounded float take, not levels on rounded samples
        short[][] steps = Play(Twin(built, floats: true)!, left.Length);
        for (int i = 0; i < left.Length; i++) Assert.True(steps[0][i] == FloatTake.Round(left[i]) && steps[1][i] == FloatTake.Round(right[i]), $"{type} step at {i}");
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("mda-epiano")]
    [InlineData("drums")]
    [Trait("Speed", "Slow")]
    public async Task Every_parameter_of_a_clip_sounds_live_as_in_the_build(string type)
    {
        using EngineRig rig = await RigAsync();
        string[] parameters = [.. EngineRig.Spec.Templates["midi-clip"].Parameters.Keys];
        string[] silent = ["enabled", "tint", "math", "channels", "level-decimals", "level-curves"];   // they sound only through a level: ClipLevelsRenderTests
        // they say something of notes that are a pipeline only: A_pipeline_with_a_loop_plays_live_as_often_as_in_the_build; helper-bars is about the notes, before any twin: HelperBarsMeterTests
        string[] pipelines = ["loop-count", "helper-bars"];
        // A_reading_of_the_notes_sounds_live_as_in_the_build, and TiedNotesTests for the last one
        string[] readings = [OpenLength.Parameter, NoteSteps.Parameter, LongNotes.Parameter, GapNotes.Parameter, TiedNotes.Parameter];
        string[] chordWords = [ClipChords.Parameter];   // how the chords are read, into the notes the live tree gets too: ClipChordsTests
        Assert.Empty(parameters.Except(Music).Except(Written.Keys).Except(silent).Except(pipelines).Except(readings).Except(chordWords));   // a new parameter: say what a clip writes there
        Built plain = await BuildAsync(rig, Song(type, string.Empty));
        List<string> heard = [];
        foreach ((string name, string value) in Written.Where(w => parameters.Contains(w.Key)))
        {
            string levels = $"  {name} {value}\n" + (name == "bend_range" ? $"  bend {Written["bend"]}\n" : string.Empty);
            Built built = await BuildAsync(rig, Song(type, levels));
            if (P.Differ(built.Keys, plain.Keys, 0, plain.Keys[0].Length) == 0) continue;   // this instrument does not hear it, in the build neither
            heard.Add(name);
            Assert.True(P.Differ(Play(Twin(built)!, built.Keys[0].Length), built.Keys, 0, built.Keys[0].Length) == 0, $"{type}: {name} {value} sounds otherwise live");
        }

        // the drums play their own pattern: which notes the clip hides is not heard there
        string[] wanted = type == "drums" ? ["bend", "bend_range", "expression", "pan", "volume"] : ["bend", "bend_range", "expression", "offset", "pan", "volume"];
        Assert.Equal(wanted, heard.Order(StringComparer.Ordinal));
    }

    // one bar of notes with loop 2 in a clip of five bars: twice from ample 4 on, four times before it, and the word decides (spec-tests/clip-loop). Pulse opens the song in a project without
    // takes, works the notes out by itself and plays the piano from its twin
    [Theory]
    [InlineData(4, "", 2)]
    [InlineData(3, "", 4)]
    [InlineData(4, "ample-legacy-v0.3.1", 4)]
    [InlineData(3, "exact", 2)]
    public async Task A_pipeline_with_a_loop_plays_live_as_often_as_in_the_build(int ample, string word, int bars)
    {
        const int Length = 5;
        string song = $"composition \"loops\" {{ ample {ample}  takes 16  tempo 120  master-seed 7 }}\n\nmidi-clip riff {{\n  notes 1:0:0.5:57:110 1:2:0.5:64:120\n}}\n\n"
            + $"midi-clip tune at 1 for {Length} {{\n  notes riff.notes |> transpose(12)\n  loop 2\n{(word.Length > 0 ? $"  loop-count {word}\n" : string.Empty)}}}\n\n"
            + $"piano keys at 1 for {Length} {{\n  from tune.notes -> notes\n}}\n\nmaster master {{\n  from keys.audio -> audio\n}}\n";
        (short[][] want, int[] sounding) = await PlaysLiveAsTheBuildAsync(song, Length * P.Bar);
        Assert.Equal(Enumerable.Range(1, bars), sounding);
        Assert.True(Rms(want[0]) > 100, "the build is silent");
    }

    // the words that decide where the notes of a clip are and how long they last: Pulse works the notes out by itself, and each word is heard, in the build and live
    [Theory]
    [InlineData("open-length", "ample 4", "midi-clip tune {\n  notes 1:0:1:57:110 10:0:1:64:120\n", 10)]                                           // a clip without a length: 10 bars or 8
    [InlineData("note-steps", "ample 4  meter 3/4 at 2", "midi-clip tune at 1 for 4 {\n  notes riff.notes |> repeat(4)\n", 4)]                 // the bars of the song after a change of the meter
    [InlineData("long-notes", "ample 4", "midi-clip tune at 1 for 3 {\n  melody C4:1/2 E4:1 G4:1/2\n", 3)]                                     // the E goes over the bar line
    [InlineData("gap-notes", "ample 4", "midi-clip tune at 1 for 1, 3 for 1 {\n  notes 1:0:1:57:110 2:0:1:60:120 3:0:1:64:120\n", 3)]          // the note in the bar without a clip
    public async Task A_reading_of_the_notes_sounds_live_as_in_the_build(string word, string head, string clip, int bars)
    {
        string Song(string says) => $"composition \"reads\" {{ {head}  takes 16  tempo 240  master-seed 7 }}\n\nmidi-clip riff {{\n  bars 1\n  notes 1:0:0.5:57:110 1:2:0.5:64:120\n}}\n\n"
            + $"{clip}{says}}}\n\nsynth keys at 1 for {bars} {{\n  from tune.notes -> notes\n}}\n\nmaster master {{\n  tail off\n  from keys.audio -> audio\n}}\n";
        (short[][] now, _) = await PlaysLiveAsTheBuildAsync(Song(string.Empty), null);
        (short[][] before, _) = await PlaysLiveAsTheBuildAsync(Song($"  {word} ample-legacy-v0.3.2\n"), null);
        Assert.True(Rms(now[0]) > 100, "the build is silent");
        Assert.False(now[0].AsSpan().SequenceEqual(before[0]), $"{word} is not heard in this song");
    }

    // the song built, and played by Pulse in a project without takes: the same samples. Null frames: the whole song. Gives the build and the bars that have a note
    private async Task<(short[][] Built, int[] Bars)> PlaysLiveAsTheBuildAsync(string song, int? frames)
    {
        // as every host reads a song: the pipelines are worked out
        AmpleDocument Read() => Parser.Parse(song, EngineRig.Spec, new ParseOptions { ApplyNoteFlow = true });
        using EngineRig built = await EngineRig.CreateAsync();
        BuildReport report = await built.Engine.BuildAsync(Read());
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        short[][] want = P.Take(built, report, "master");
        int length = frames ?? want[0].Length;
        using JsonDocument notes = JsonDocument.Parse(P.NotesOf(built, report, "tune"));
        int[] sounding = [.. notes.RootElement.GetProperty("notes").EnumerateArray().Select(n => n.GetProperty("bar").GetInt32()).Distinct().Order()];

        using EngineRig fresh = await EngineRig.CreateAsync();
        using PulseSession session = await PulseSession.OpenAsync(
            fresh.Engine, fresh.Bank, EngineRig.Spec, Read(), fresh.ProjectRoot, PulseOptions.Default with { Mode = PulseMode.Exact }, output.WriteLine);
        Assert.False(session.Input.HasFloat);
        session.Input.Seek(0);
        short[] left = new short[512], right = new short[512];
        int got = 0, differ = 0;
        System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();
        while (got < length && watch.Elapsed < TimeSpan.FromSeconds(60))
        {
            int n = session.Input.Pull(left, right);
            if (n == 0) Thread.Sleep(2);   // test-pattern-ok: the session renders in the background and has no hook to wait on; the loop has a 60 s cap
            for (int i = 0; i < n && got + i < want[0].Length; i++) if (left[i] != want[0][got + i] || right[i] != want[1][got + i]) differ++;
            got += n;
        }

        Assert.True(got >= length, $"{got} of {length} frames before the timeout");
        Assert.Equal(0, differ);
        return (want, sounding);
    }

    [Fact]
    public void Every_block_that_plays_notes_is_named_here()
    {
        string[] types = [.. EngineRig.Spec.Templates.Values.Where(t => t.Inputs.Any(p => p.Type == "midi") && t.Outputs.Any(p => p.Type == "audio")).Select(t => t.Id)];
        Assert.Empty(types.Except(Bodies.Keys).Except(Elsewhere.Keys));
    }

    [Theory]
    [InlineData("ringmod", "notes")]
    [InlineData("autotune", "target")]
    public async Task An_effect_that_reads_notes_has_no_live_twin(string type, string input)
    {
        using EngineRig rig = await RigAsync();
        string Of(string levels) => Song("piano", levels).Replace(
            "master master {\n  from keys.audio", $"{type} fx {{\n  from keys.audio -> audio\n  from tune.notes -> {input}\n}}\nmaster master {{\n  from fx.audio", StringComparison.Ordinal);
        BlockNode node = EngineRig.Parse(Of("  volume -6\n")).Blocks.Single(b => b.Name == "fx");
        Assert.NotNull(StreamingEffects.TakeReason(type, n => node.Parameters.LastOrDefault(p => p.Name == n)?.Value ?? string.Empty));
    }

    private sealed class Outside(IStreamingInstrument inner) : IStreamingInstrument
    {
        public string BlockType => "plugin-instrument";

        public int Channels => inner.Channels;

        public long LengthFrames => inner.LengthFrames;

        public long Position => inner.Position;

        public void Render(Span<int> interleaved, int frames, int channels) => inner.Render(interleaved, frames, channels);

        public void Restart() => inner.Restart();

        public bool NoteOn(int pitch, int velocity) => false;

        public void NoteOff(int pitch)
        {
        }
    }

    // a plugin is made by another library, and is wrapped in the same place
    [Fact]
    public async Task A_twin_from_outside_gets_the_levels_too()
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song("piano", "  volume -6\n"));
        byte[] bare = (await BuildAsync(rig, Song("piano", string.Empty))).Notes;
        StreamTiming timing = new(1, P.Bar, P.Rate, P.Rate, 4, 1, false, false);
        IStreamingInstrument twin = ClipLevelStream.Wrap(new Outside(Twin(built, bare)!), built.Notes, timing)!;
        Assert.Equal(0, P.Differ(Play(twin, built.Keys[0].Length), built.Keys, 0, built.Keys[0].Length));
        Assert.False(twin is ISeekableInstrument);
        IStreamingInstrument same = new Outside(Twin(built, bare)!);
        Assert.Same(same, ClipLevelStream.Wrap(same, bare, timing));   // no levels, nothing in between
    }

    // a start in the middle of a curve, a jump back, the loop from the end to the start, and any buffer size
    [Theory]
    [InlineData("piano")]
    [InlineData("synth")]
    public async Task A_seek_and_a_loop_find_the_place_of_the_curve(string type)
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song(type, "  volume auto(1:0, 3:-20)\n  pan lfo(2, -100, 100)\n"));
        ISeekableInstrument twin = Assert.IsAssignableFrom<ISeekableInstrument>(Twin(built));
        foreach (long at in new[] { P.Bar + 1234L, 77L, (2L * P.Bar) + 5 })
        {
            if (!twin.SkipTo(at)) continue;
            short[][] live = Play(twin, 5000, 333);
            Assert.Equal(0, P.Differ(live, built.Keys, at, at + 5000));
        }

        twin.Restart();
        Assert.Equal(0, P.Differ(Play(twin, 3000, 64), built.Keys, 0, 3000));
    }

    [Theory]
    [InlineData("synth")]
    [InlineData("piano")]
    [InlineData("bass")]
    [InlineData("sampler")]
    [InlineData("drum-voice")]
    [InlineData("drums")]
    [InlineData("mda-epiano")]
    [InlineData("mda-dx10")]
    [InlineData("opl")]
    [InlineData("delay-llama")]
    [Trait("Speed", "Slow")]
    public async Task Pulse_plays_them_through_the_master_and_never_an_old_segment(string type)
    {
        using EngineRig rig = await RigAsync();
        Planner PlannerOf(Built b, SegmentStore store) => new(
            EngineRig.Spec, b.Doc, new Dictionary<string, byte[]>(StringComparer.Ordinal) { ["tune"] = b.Notes }, Bars, P.FromStart, Start.Checkpoint, new Checkpoints(),
            store, new StateLedger())
        {
            ProjectRoot = b.Root,
        };
        SegmentStore one = new(1L << 28, P.Bar, maxSegmentBars: 1);
        List<(string Levels, string[] Keys, Built Built)> songs = [];
        string[] all =
        [
            string.Empty, "  volume -6\n", "  volume -12\n", "  expression -12\n  pan 20\n", "  volume auto(1:-6, 2:-6, 3:-12)\n", "  pan -35\n", "  pan auto(1:0, 3:100)\n",
        ];
        foreach (string levels in all)
        {
            Built built = await BuildAsync(rig, Song(type, levels));
            Planner planner = PlannerOf(built, one);   // one store for all: an old level that is found again is heard here
            foreach ((long a, long b) in new[] { (0L, (long)P.Bar), (P.Bar + 1234L, (2L * P.Bar) + 99), (2L * P.Bar, 3L * P.Bar) })
            {
                Assert.True(P.Differ(planner.Range("keys", a, b), built.Keys, a, b) == 0, $"{type}{levels} keys {a}");
                Assert.True(P.Differ(planner.Range("master", a, b), built.Master, a, b) == 0, $"{type}{levels} master {a}");
            }

            short[][] quick = planner.ApproxRange("keys", P.Bar + 7L, 2L * P.Bar, 1, 2, null, CancellationToken.None).Frames;
            short[][] want = [built.Keys[0][(P.Bar + 7)..(2 * P.Bar)], built.Keys[1][(P.Bar + 7)..(2 * P.Bar)]];
            Assert.InRange(Db(quick, want), -0.5, 0.5);
            songs.Add((levels, [.. Enumerable.Range(0, Bars).Select(m => planner.SegKey("keys", (long)m * P.Bar, (m + 1L) * P.Bar))], built));
        }

        // where two songs have the same key of a bar, the bar sounds the same; two different levels never share one
        foreach ((string levels, string[] keys, Built built) in songs)
        {
            foreach ((string other, string[] theirs, Built also) in songs.Where(s => s.Levels != levels))
            {
                for (int m = 0; m < Bars; m++) Assert.True(keys[m] != theirs[m], $"{type}: bar {m + 1} has one key for \"{levels.Trim()}\" and \"{other.Trim()}\"");
                Assert.NotEqual(built.Keys[0], also.Keys[0]);
            }
        }
    }

    // the clip starts later than the song, and its notes and its levels pass a note block
    [Fact]
    public async Task A_clip_that_is_placed_later_and_passes_a_note_block_keeps_its_levels()
    {
        using EngineRig rig = await RigAsync();
        const string Song = "composition \"later\" { ample 1  tempo 120  master-seed 7 }\nmidi-clip tune at 2 for 2 {\n  notes \"1:0:2:57:110 2:0:2:55:127\"\n  volume auto(1:0, 3:-24)\n  pan 40\n}\n"
            + "transpose tune2 {\n  semitones 5\n  from tune.notes -> notes\n}\npiano keys at 2 for 2 {\n  from tune2.notes -> notes\n}\nmaster master {\n  from keys.audio -> audio\n}\n";
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song));
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        AmpleDocument doc = AmpleVersions.ForBuild(EngineRig.Parse(Song));
        BlockNode node = doc.Blocks.Single(b => b.Name == "keys");
        short[][] take = P.Take(rig, report, "keys");
        IStreamingInstrument twin = StreamingInstruments.Create(
            node, EngineRig.Spec.Templates["piano"], P.NotesOf(rig, report, "tune2"), new StreamTiming(1, P.Bar, P.Rate, P.Rate, 4, 1, false, false), take[0].Length / P.Bar,
            BuildEngine.RenderSeed(doc, node), rig.ProjectRoot)!;
        Assert.Equal(0, P.Differ(Play(twin, take[0].Length), take, 0, take[0].Length));
        Assert.NotEqual(take[0], take[1]);
    }

    [Fact]
    public async Task Reading_the_levels_allocates_nothing()
    {
        using EngineRig rig = await RigAsync();
        Built built = await BuildAsync(rig, Song("piano", "  volume auto(1:0, 3:-20)\n  pan lfo(2, -100, 100)\n"));
        IStreamingInstrument twin = Twin(built)!;
        int[] buffer = new int[1024];
        twin.Render(buffer, 512, 2);
        Assert.Null(global::Ample.Testing.AudioThreadBytes.Steady(200, _ => twin.Render(buffer, 512, 2)));
    }

    [Fact]
    public async Task New_values_go_on_under_the_same_levels_and_fade_in_under_others()
    {
        using EngineRig rig = await RigAsync();
        Built six = await BuildAsync(rig, Song("synth", "  volume -6\n")), twelve = await BuildAsync(rig, Song("synth", "  volume -12\n"));
        IStreamingInstrument playing = Twin(six)!;
        Play(playing, 5000);
        Assert.True(((IRetunableInstrument)Twin(six)!).TakeOver(playing));
        IStreamingInstrument again = Twin(six)!;
        Play(again, 5000);
        IRetunableInstrument other = (IRetunableInstrument)Twin(twelve)!;
        Assert.True(other.CanTakeOver(again));
        Assert.False(other.TakeOver(again));   // the player then starts it at the place and fades
        Assert.Equal(5000, again.Position);
    }
}
