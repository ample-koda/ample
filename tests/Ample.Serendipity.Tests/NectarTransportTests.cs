using System.IO;
using System.Text.Json;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>The rules of the transport: the tempo box, the start place, the mode at the start, the metronome and a clock that stands still.</summary>
public sealed class NectarTransportTests
{
    private const int Rate = 48000;

    private static JsonElement Shared(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(global::Ample.Testing.RepoRoot.Folder, "spec-tests", "nectar", name + ".json"))).RootElement;

    private static double? Number(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetDouble();

    [Fact]
    public void The_metronome_is_known_only_to_the_player_of_the_Studio_and_never_to_an_export_or_a_build()
    {
        string src = Path.Combine(global::Ample.Testing.RepoRoot.Folder, "src");
        string[] users = [.. Directory.EnumerateFiles(src, "*.cs", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && File.ReadAllText(f).Contains("MetronomeVoice", StringComparison.Ordinal))
            .Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal)];
        Assert.Equal(["MainWindow.Transport.cs", "MetronomeVoice.cs", "StudioAudioOutput.cs"], users);
    }

    [Fact]
    public async Task An_export_has_the_same_bytes_with_the_metronome_on()
    {
        string folder = Directory.CreateTempSubdirectory("ample-metronome-").FullName;
        try
        {
            short[] song = [.. Enumerable.Range(0, 8000).Select(i => (short)(8000 * Math.Sin(i * 0.05)))];
            byte[] wav = Ample.Audio.Engine.Wav.Encode(song, 8000);
            async Task<byte[]> ExportAsync(string name)
            {
                string target = Path.Combine(folder, name);
                await SongExport.RunAsync(target, ExportFormat.Wav, new ExportFormatOptions { BitDepth = 16 }, new MemoryStream(wav), null, CancellationToken.None);
                return await File.ReadAllBytesAsync(target);
            }

            byte[] off = await ExportAsync("off.wav");
            // the click sounds in the output of the Studio while the export runs
            MetronomeVoice voice = new(8000, 1) { Decibels = 0 };
            voice.Follow(new BeatMap([0, 1000, 2000, 3000], [true, false, false, false]), 0, 0, 0, 4000);
            float[] heard = new float[400];
            voice.BufferStartsAt(0);
            voice.Render(heard, 400);
            Assert.Contains(heard, s => Math.Abs(s) > 0.1f);
            Assert.Equal(off, await ExportAsync("on.wav"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void PAT_plays_the_block_of_the_shared_cases()
    {
        JsonElement cases = Shared("pattern-choice");
        foreach (JsonElement c in cases.GetProperty("choice").EnumerateArray())
        {
            List<BlockNode> blocks = [.. c.GetProperty("blocks").EnumerateArray().Select(b => new BlockNode { Name = b[0].GetString()!, Type = b[1].GetString()! })];
            Assert.True(c.GetProperty("plays").GetString() == PatternChoice.Block(blocks, c.GetProperty("chosen").GetString(), c.GetProperty("last").GetString()), c.GetProperty("name").GetString());
        }

        foreach (JsonElement c in cases.GetProperty("song").EnumerateArray())
        {
            BlockNode block = new() { Name = "b", Type = c.GetProperty("type").GetString()! };
            if (c.GetProperty("song").GetString() is { Length: > 0 } song) block.Parameters.Add(new Parameter("song", $"\"{song}\"", 0));
            Assert.True(c.GetProperty("line").GetString() == PatternChoice.Song(block, c.GetProperty("shown").GetString(), c.GetProperty("bars").GetInt32()), c.GetProperty("name").GetString());
        }

        foreach (JsonElement c in cases.GetProperty("bars").EnumerateArray())
        {
            BlockNode block = new() { Name = "b", Type = c.GetProperty("type").GetString()! };
            block.Parameters.Add(new Parameter(block.Type == "guitar" ? "strum" : "pattern", "\"" + c.GetProperty("text").GetString() + "\"", 0));
            Assert.Equal(c.GetProperty("bars").GetInt32(), PatternChoice.Bars(block));
        }

        BlockNode off = new() { Name = "b", Type = "drums" };
        off.Parameters.Add(new Parameter("enabled", "off", 0));
        Assert.Null(PatternChoice.Block([off], "b", null));
    }

    [Fact]
    public void The_draft_of_a_pattern_holds_that_pattern_alone_and_the_song_is_not_touched()
    {
        SpecData spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        AmpleDocument Parse(string t) => Parser.Parse(t, spec);
        const string Seq = "sequencer 1\nchannel kick drum\npattern a bars=1\n  kick x...x...x...x...\n"
            + "pattern b bars=2\n  kick x.x.x.x.x.x.x.x.|x...x...x...x...\nplaylist\n  clip a track=1 at=1 for=1\n  clip b track=1 at=2 for=2\n";
        const string Song = "composition \"t\" { ample 4  tempo 100  master-seed 1 }\n\nsequencer seq {\n  file \"sequences/a.seq\"\n}\n\nmaster out {\n}\n";
        (PatternChoice.Draft? made, string? why) = PatternChoice.Of(Song, Parse, "seq", Seq, "b");
        Assert.Null(why);
        Assert.Equal(("seq", 2, "b"), (made!.Block, made.Bars, made.Pattern));
        Assert.NotEqual(Song, made.Text);
        Assert.Contains("pattern b", made.Text, StringComparison.Ordinal);
        Assert.Equal("a", PatternChoice.Of(Song, Parse, "seq", Seq, null).Made!.Pattern);   // nothing is open: the first
        Assert.NotNull(PatternChoice.Of(Song, Parse, "seq", "sequencer 1\n", null).Why);
        Assert.NotNull(PatternChoice.Of(Song, Parse, "gone", null, null).Why);
    }

    [Fact]
    public void The_tempo_box_reads_drags_and_taps_as_the_shared_cases_say()
    {
        JsonElement cases = Shared("tempo");
        foreach (JsonElement c in cases.GetProperty("typed").EnumerateArray())
        {
            string text = c.GetProperty("text").GetString()!;
            (double tempo, string? error) = TempoTyping.Read(text);
            if (Number(c.GetProperty("tempo")) is { } want) Assert.True(error is null && Math.Abs(tempo - want) < 1e-9, $"{text}: {tempo} {error}");
            else Assert.True(error is not null, $"\"{text}\" is refused");
        }

        foreach (JsonElement c in cases.GetProperty("dragged").EnumerateArray())
        {
            Assert.Equal(c.GetProperty("tempo").GetDouble(), TempoTyping.Dragged(c.GetProperty("from").GetDouble(), c.GetProperty("up").GetDouble(), c.GetProperty("fine").GetBoolean()), 6);
        }

        foreach (JsonElement c in cases.GetProperty("taps").EnumerateArray())
        {
            TempoTaps taps = new();
            double? got = null;
            foreach (JsonElement at in c.GetProperty("at").EnumerateArray()) got = taps.Hear(at.GetDouble());
            Assert.Equal(Number(c.GetProperty("tempo")), got);
        }
    }

    [Fact]
    public void The_start_place_stays_inside_the_song_and_a_second_stop_goes_to_bar_1()
    {
        JsonElement cases = Shared("start-place");
        foreach (JsonElement c in cases.GetProperty("in").EnumerateArray()) Assert.Equal(c.GetProperty("start").GetInt32(),
            StartPlace.In(c.GetProperty("bar").GetDouble(), c.GetProperty("songBars").GetInt32()));
        foreach (JsonElement c in cases.GetProperty("stop").EnumerateArray()) Assert.Equal(c.GetProperty("after").GetInt32(),
            StartPlace.AfterStop(c.GetProperty("playing").GetBoolean(), c.GetProperty("start").GetInt32()));
    }

    [Theory]
    [InlineData("", "", "pulse", PlayMode.Pulse)]      // Nectar, a person who never chose
    [InlineData("", "", "last", PlayMode.Build)]       // AMPLE, a person who never chose: as it always was
    [InlineData("", "fuse", "last", PlayMode.Fuse)]
    [InlineData("build", "fuse", "pulse", PlayMode.Build)]   // the person's own choice wins
    [InlineData("last", "fuse", "pulse", PlayMode.Fuse)]
    [InlineData("nonsense", "", "pulse", PlayMode.Pulse)]
    public void The_mode_at_the_start(string setting, string last, string workflow, PlayMode want) => Assert.Equal(want, PlayModeChoice.AtStart(setting, last, workflow));

    // the UI test of the second start waits for this line; a file without the choice must not have it
    [Fact]
    public void The_settings_file_names_the_mode_that_was_chosen_last_and_a_new_one_names_none()
    {
        const string line = "\"LastMode\": \"pulse\"";
        string file = Path.Combine(Path.GetTempPath(), $"ample-mode-{Guid.NewGuid():N}.json");
        try
        {
            StudioSettings settings = new();
            Assert.True(settings.Save(file));
            Assert.DoesNotContain(line, File.ReadAllText(file), StringComparison.Ordinal);
            settings.Playback.LastMode = PlayModeChoice.Of(PlayMode.Pulse);
            Assert.True(settings.Save(file));
            Assert.Contains(line, File.ReadAllText(file), StringComparison.Ordinal);
            PlaybackSettings next = StudioSettings.Load(file).Playback;
            Assert.Equal(PlayMode.Pulse, PlayModeChoice.AtStart(next.StartMode, next.LastMode, Workflow.ValueOf("transport.start", Workflow.Ample, new Dictionary<string, string>())));
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void A_clock_that_stands_still_while_it_counts_as_playing_is_told_once()
    {
        StallWatch watch = new();
        Assert.False(watch.Stands(true, 1.6, 0));
        Assert.False(watch.Stands(true, 1.6, 0.9));
        Assert.True(watch.Stands(true, 1.6, 1.1));
        Assert.False(watch.Stands(true, 1.6, 3));     // once
        Assert.False(watch.Stands(true, 1.7, 3.1));   // it goes on
        Assert.False(watch.Stands(false, 1.7, 9));    // a pause is no stall
        Assert.False(watch.Stands(true, 1.7, 10));
    }

    [Fact]
    public void A_bar_line_behind_the_end_of_the_shorter_take_is_never_the_boundary()
    {
        Assert.Equal(1000, TakeVoice.InTake(1000, 200, 5000, 5000));
        Assert.Equal(200, TakeVoice.InTake(5000, 200, 5000, 5000));   // the last bar, or a song of one bar
        Assert.Equal(200, TakeVoice.InTake(3000, 200, 5000, 2500));   // the new take is shorter
        Assert.Equal(5000, TakeVoice.InTake(5000, 4900, 4800, 4800)); // neither: the end of the old take brings it in
    }

    /// <summary>Issue 14: the first take was closed under its reader as soon as the build that replaced it was released, before the swap.</summary>
    [Fact]
    public void The_first_take_stays_open_until_the_new_one_has_taken_over()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        output.AttachForTests(new AudioMix(Rate, 2));   // nobody reads it: the swap does not come yet
        using TakePlayer player = new("test", output);
        using MemoryStream first = Wav(4), second = Wav(4);
        player.Play(first, TimeSpan.Zero);
        player.SwapTo(second, TakePlayer.SwapPoint.Bar, 2);
        player.ReleaseWhenDone(first);
        Assert.True(player.Swapping);
        Assert.True(first.CanRead, "the take that still plays is closed");
        player.Stop();
    }

    [Fact]
    public void The_metronome_clicks_on_every_beat_and_round_the_loop_without_taking_memory()
    {
        BeatMap beats = new([0, 1000, 2000, 3000, 4000, 5000, 6000, 7000], [true, false, false, false, true, false, false, false]);
        Assert.Equal(0, beats.FirstFrom(0));
        Assert.Equal(1, beats.FirstFrom(1));
        Assert.Equal(8, beats.FirstFrom(7001));
        MetronomeVoice voice = new(8000, 1) { Decibels = 0 };
        voice.Follow(beats, 3900, 0, 0, 4000);   // a loop over the first bar, 100 frames before its end
        float[] buffer = new float[400];
        voice.BufferStartsAt(0);
        voice.Render(buffer, 400);
        Assert.All(buffer[..100], s => Assert.Equal(0f, s));
        Assert.Contains(buffer[100..], s => Math.Abs(s) > 0.1f);   // beat 1 of the loop, in time

        voice.BufferStartsAt(400);
        voice.Render(buffer, 400);   // everything is made
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 2; i < 200; i++)
        {
            voice.BufferStartsAt(i * 400);
            voice.Render(buffer, 400);
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);
        voice.Rest();
        Array.Clear(buffer);
        for (int i = 0; i < 2; i++) voice.Render(buffer, 400);   // what is left of the last click
        Array.Clear(buffer);
        voice.Render(buffer, 400);
        Assert.All(buffer, s => Assert.Equal(0f, s));
    }

    [Fact]
    public void The_beats_follow_the_meter_of_the_song()
    {
        AmpleDocument doc = Parser.Parse("composition \"t\" { ample 1  tempo 120  meter 3/4  master-seed 5 }\n", Ample.Docs.SpecRoot.At(Ample.Testing.RepoRoot.Folder).LoadSpecData());
        BeatMap map = BeatMap.Of(doc.Project, 2, Rate);
        Assert.Equal([true, false, false, true, false, false], map.Strong);
        Assert.Equal(Rate / 2, map.Frames[1]);
    }

    private static MemoryStream Wav(int seconds)
    {
        MemoryStream made = new();
        using (WaveFileWriter writer = new(new NAudio.Utils.IgnoreDisposeStream(made), new WaveFormat(Rate, 16, 2))) writer.Write(new byte[seconds * Rate * 4], 0, seconds * Rate * 4);
        made.Position = 0;
        return made;
    }
}
