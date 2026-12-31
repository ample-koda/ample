using System.Text.Json;
using Ample.Core.Abstractions;
using Ample.Engine.Engine;

namespace Ample.Core.Tests;

/// <summary>
/// The import-amplet block (plan/amplet-render-block, P1 and P2): builds another song of the project as that song builds alone and plays one of its outputs;
/// paths, loops, depth and count are refused before an inner build starts.
/// </summary>
public sealed class ImportAmpletTests : IDisposable
{
    private const string Inner = "composition \"Inner\" { ample 3  takes 16  tempo 96  meter 3/4  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am F G\n  bars 4\n}\n\n"
        + "synth pad {\n  wave triangle\n  gain -12 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n  from pad.audio -> audio\n}\n";

    // an ample 2 song with a distortion: ample 3 shapes at four times the rate, the step keeps the ample 2 sound (oversample 1x)
    private const string Old = "composition \"Old\" { ample 2  tempo 110  meter 3/4  master-seed 7 }\n\nmidi-clip phrase {\n  chords Am F\n  bars 2\n}\n\n"
        + "synth lead {\n  wave saw\n  gain -12 dB\n  from phrase.notes -> notes\n}\n\ndistortion dirt {\n  drive 18 dB\n  from lead.audio -> audio\n}\n\n"
        + "master output {\n  from dirt.audio -> audio\n}\n";

    private readonly EngineRig rig = EngineRig.CreateAsync().GetAwaiter().GetResult();

    public ImportAmpletTests() => Write("songs/inner", Inner);

    public void Dispose() => rig.Dispose();

    private void Write(string song, string text)
    {
        string full = Path.Combine(rig.ProjectRoot, song + ".amplet");
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
    }

    private static string Outer(string body, string head = "ample 3  takes 16  tempo 120  master-seed 5") =>
        $"composition \"Outer\" {{ {head} }}\n\nimport-amplet intro at 1 for 4 {{\n{body}\n}}\n\nmaster master {{\n  from intro.audio -> audio\n}}\n";

    private async Task<BuildReport> Build(string text) => await rig.Engine.BuildAsync(EngineRig.Parse(text));

    private byte[] Data(string takeId, string? role = null)
    {
        var take = rig.Bank.GetTake(takeId);
        using Stream s = rig.Bank.OpenData((role is null ? take.Data[0] : take.Data.First(d => d.Role == role)).DataId);
        using MemoryStream ms = new();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    /// <summary>The code and text of the error that stops the build (an import that cannot be made stops it, as a missing file of import-audio does).</summary>
    private async Task<string> Refused(string text, BuildOptions? options = null)
    {
        AmpleException ex = await Assert.ThrowsAsync<AmpleException>(() => rig.Engine.BuildAsync(EngineRig.Parse(text), options));
        return $"{ex.DiagnosticCode}: {ex.Message}";
    }

    [Fact]
    public async Task The_master_of_the_imported_song_plays_as_that_song_builds_alone()
    {
        BuildReport alone = await Build(Inner);
        BuildReport outer = await Build(Outer("  file songs/inner"));
        string intro = outer.Blocks.First(b => b.Block == "intro").TakeId!;
        (short[] inner, short[] played) = (Samples(Data(alone.MasterTakeId!)), Samples(Data(intro)));
        // the inner song keeps its own tempo (96) and meter (3/4): a bar is 4 * 3 * 60 * 44100 * 1000 / (4 * 96000) = 82687.5, rounded down, so 4 bars are
        // 330748 samples (7.5 s); the block lasts 4 bars at 120 in 4/4 (8 s, 352800), so the end is silence
        Assert.Equal(330_748, inner.Length);
        Assert.Equal(352_800, played.Length);
        Assert.Equal(inner, played[..inner.Length]);
        Assert.All(played[inner.Length..], v => Assert.Equal(0, v));
    }

    [Fact]
    public async Task An_output_of_a_block_plays_that_take_and_the_written_port_name_is_accepted()
    {
        BuildReport alone = await Build(Inner);
        string pad = alone.Blocks.First(b => b.Block == "pad").TakeId!;
        BuildReport outer = await Build(Outer("  file songs/inner\n  output pad.audio"));
        short[] inner = Samples(Data(pad)), played = Samples(Data(outer.Blocks.First(b => b.Block == "intro").TakeId!));
        Assert.Equal(inner, played[..inner.Length]);
        // a block alone is its audio output: the same samples (the text of the parameter differs, so it is a plan of its own)
        BuildReport bare = await Build(Outer("  file songs/inner\n  output pad"));
        Assert.Equal(played, Samples(Data(bare.Blocks.First(b => b.Block == "intro").TakeId!)));
    }

    [Fact]
    public async Task A_second_build_is_cached_and_a_change_in_the_imported_song_makes_a_new_take()
    {
        BuildReport first = await Build(Outer("  file songs/inner"));
        BuildReport again = await Build(Outer("  file songs/inner"));
        Assert.Equal(0, again.Misses);
        Assert.Equal(first.MasterTakeId, again.MasterTakeId);
        Write("songs/inner", Inner.Replace("wave triangle", "wave saw", StringComparison.Ordinal));
        BuildReport changed = await Build(Outer("  file songs/inner"));
        Assert.NotEqual(first.MasterTakeId, changed.MasterTakeId);
    }

    [Theory]
    [InlineData("  file songs/nothing", "AMP5400")]
    [InlineData("  output pad.audio", "AMP5400")]
    [InlineData("  file songs/inner\n  output pad.lfo", "AMP5402")]
    [InlineData("  file songs/inner\n  output pads", "AMP5402")]
    [InlineData("  file songs/old", "AMP5401")]
    [InlineData("  file songs/broken", "AMP5401")]
    [InlineData("  file ../outside", "AMP5201")]
    [InlineData("  file songs/../../outside", "AMP5201")]
    [InlineData("  file .ample/x", "AMP5202")]
    [InlineData("  file ./.AMPLE/x", "AMP5202")]
    [InlineData("  file songs\\..\\.ample\\x", "AMP5202")]
    public async Task A_song_that_cannot_be_imported_fails_the_block_with_its_code(string body, string code)
    {
        Write("songs/old", Inner.Replace("ample 3  ", string.Empty, StringComparison.Ordinal));
        Write("songs/broken", Inner.Replace("from pad.audio", "from nothing.audio", StringComparison.Ordinal));
        Assert.StartsWith(code + ":", await Refused(Outer(body)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_song_that_imports_itself_or_a_loop_of_songs_is_refused_with_the_chain()
    {
        Write("songs/self", Outer("  file songs/self"));
        Assert.StartsWith("AMP5403:", await Refused(Outer("  file songs/self")), StringComparison.Ordinal);
        Write("songs/a", Outer("  file songs/b"));
        Write("songs/b", Outer("  file songs/a"));
        string loop = await Refused(Outer("  file songs/a"));
        Assert.StartsWith("AMP5403:", loop, StringComparison.Ordinal);
        Assert.Contains("songs/a.amplet -> songs/b.amplet -> songs/a.amplet", loop, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Songs_are_imported_at_most_four_deep()
    {
        // outer -> d1 -> d2 -> d3 -> d4 -> inner: d4 is the fifth level and is refused; one level less builds
        for (int i = 1; i <= 4; i++) Write($"songs/d{i}", Outer($"  file songs/{(i == 4 ? "inner" : $"d{i + 1}")}"));
        Assert.StartsWith("AMP5404:", await Refused(Outer("  file songs/d1")), StringComparison.Ordinal);
        Assert.NotNull((await Build(Outer("  file songs/d2"))).MasterTakeId);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task One_build_imports_at_most_thirty_two_songs()
    {
        string blocks = string.Concat(Enumerable.Range(1, 33).Select(i => $"import-amplet i{i} at 1 for 4 {{\n  file songs/inner\n}}\n\n"));
        string song = $"composition \"Many\" {{ ample 3  takes 16  tempo 120  master-seed 5 }}\n\n{blocks}"
            + $"mixer mix {{\n  from i1.audio -> audio1\n}}\n\nmaster master {{\n  from mix.audio -> audio\n}}\n";
        Assert.StartsWith("AMP5404:", await Refused(song, new BuildOptions(Parallelism: 1)), StringComparison.Ordinal);
        // 32 build
        Assert.NotNull((await Build(song.Replace("import-amplet i33 at 1 for 4 {\n  file songs/inner\n}\n\n", string.Empty, StringComparison.Ordinal))).MasterTakeId);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task A_song_of_any_known_version_plays_as_it_builds_alone(int version)
    {
        // each older song has a block whose reading changed (ample 1: a drums block without kit plays the 0.1.32 kit; ample 2: distortion), so a build
        // with the current reading would sound different
        string text = version switch
        {
            1 => "composition \"Drums\" { ample 1  tempo 104  master-seed 3 }\n\ndrums groove at 1 for 2 {\n  pattern beat-B\n  humanize 0\n}\n\n"
                + "master output {\n  from groove.audio -> audio\n}\n",
            2 => Old,
            _ => Inner,
        };
        Write("songs/old", text);
        short[] alone = Samples(Data((await Build(text)).MasterTakeId!));
        short[] played = Samples(Data((await Build(Outer("  file songs/old"))).Blocks.First(b => b.Block == "intro").TakeId!));
        int n = Math.Min(alone.Length, played.Length);
        Assert.True(n > 44_100);
        Assert.Equal(alone[..n], played[..n]);
        // the song ends where it ends alone (ample 1: no tail, ample 2 and 3: its tail); after it the block is silent
        Assert.All(played[n..], v => Assert.Equal(0, v));
    }

    [Theory]
    [InlineData("ample 3  ", "", "AMP1118")]
    [InlineData("ample 3", "ample 9", "AMP1119")]
    public async Task A_song_without_a_version_or_with_a_newer_one_is_never_built(string from, string to, string inner)
    {
        Write("songs/old", Inner.Replace(from, to, StringComparison.Ordinal));
        string refused = await Refused(Outer("  file songs/old"));
        Assert.StartsWith("AMP5401:", refused, StringComparison.Ordinal);
        Assert.Contains(inner, refused, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task The_take_keeps_where_it_came_from_and_an_older_song_names_the_blocks_its_steps_carry()
    {
        Write("songs/old", Old);
        BlockResult intro = (await Build(Outer("  file songs/old"))).Blocks.First(b => b.Block == "intro");
        // two lines: its tempo and meter differ from this song (110 in 3/4 against 120 in 4/4), and it is ample 2
        Assert.Equal(["AMP5406", "AMP5407"], intro.Message!.Split('\n').Select(line => line[..7]));
        Assert.Contains("its own 110 bpm in 3/4; this song is 120 bpm in 4/4", intro.Message, StringComparison.Ordinal);
        Assert.Contains("distortion", intro.Message, StringComparison.Ordinal);
        using JsonDocument recipe = JsonDocument.Parse(Data(intro.TakeId!, "render-recipe"));
        JsonElement audio = recipe.RootElement.GetProperty("audio");
        Assert.Equal("songs/old.amplet", audio.GetProperty("song").GetString());
        Assert.Equal(2, audio.GetProperty("ample").GetInt32());
        Assert.Equal(7UL, audio.GetProperty("seed").GetUInt64());
        Assert.StartsWith("sha256:", audio.GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.Contains(audio.GetProperty("steps").EnumerateArray(), step => step.GetString()!.StartsWith("A distortion shapes", StringComparison.Ordinal));
        // the note comes with the take, also from the cache; a current song has none
        BlockResult again = (await Build(Outer("  file songs/old"))).Blocks.First(b => b.Block == "intro");
        Assert.Equal("cached", again.Status);
        Assert.Equal(intro.Message, again.Message);
        // a current song at this song's tempo and meter has no line; another meter alone is enough for AMP5406
        Write("songs/same", Inner.Replace("tempo 96  meter 3/4", "tempo 120", StringComparison.Ordinal).Replace("ample 3", "ample 4", StringComparison.Ordinal));
        Assert.Null((await Build(Outer("  file songs/same"))).Blocks.First(b => b.Block == "intro").Message);
        Write("songs/waltz", Inner.Replace("tempo 96", "tempo 120", StringComparison.Ordinal));
        Assert.StartsWith("AMP5406:", (await Build(Outer("  file songs/waltz"))).Blocks.First(b => b.Block == "intro").Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_change_of_the_song_text_that_keeps_its_sound_gives_a_new_take_with_the_same_samples()
    {
        BlockResult first = (await Build(Outer("  file songs/inner"))).Blocks.First(b => b.Block == "intro");
        Write("songs/inner", Inner.Replace("\"Inner\"", "\"Inner, renamed\"", StringComparison.Ordinal));
        BlockResult renamed = (await Build(Outer("  file songs/inner"))).Blocks.First(b => b.Block == "intro");
        // the provenance names the text that was built, so a cached take never carries the hash of an older text
        Assert.NotEqual(first.TakeId, renamed.TakeId);
        Assert.Equal(Samples(Data(first.TakeId!)), Samples(Data(renamed.TakeId!)));
    }

    [Theory]
    [InlineData("  bars 2..4")]
    [InlineData("  section \"B\"")]
    public async Task A_part_plays_its_bars_of_the_whole_song_and_stops_at_its_end(string part)
    {
        Write("songs/inner", Inner + "\nview {\n  section \"A\" at 1 for 1\n  section \"B\" at 2 for 2\n}\n");
        short[] whole = Samples(Data((await Build(Outer("  file songs/inner"))).Blocks.First(b => b.Block == "intro").TakeId!));
        short[] played = Samples(Data((await Build(Outer("  file songs/inner\n" + part))).Blocks.First(b => b.Block == "intro").TakeId!));
        // a bar of the imported song: 96 bpm in 3/4 at 44100 Hz is 82687 samples (rounded down)
        int bar = Ample.Audio.Engine.FixedAudio.SamplesPerBar(44_100, 96_000, 3, 4);
        Assert.Equal(82_687, bar);
        Assert.Equal(whole[bar..(3 * bar)], played[..(2 * bar)]);
        Assert.All(played[(2 * bar)..], v => Assert.Equal(0, v));
        Assert.Contains(played[..(2 * bar)], v => v != 0);
    }

    [Theory]
    [InlineData("  bars 2..4\n  section \"B\"", "write one of them")]
    [InlineData("  bars 4..2", "not a range")]
    [InlineData("  bars 0..2", "not a range")]
    [InlineData("  bars 2.5..4", "not a range")]
    [InlineData("  section \"Drop\"", "its sections: A, B")]
    public async Task A_part_that_does_not_name_whole_bars_of_the_song_is_refused(string part, string says)
    {
        Write("songs/inner", Inner + "\nview {\n  section \"A\" at 1 for 1\n  section \"B\" at 2 for 2\n}\n");
        string refused = await Refused(Outer("  file songs/inner\n" + part));
        Assert.StartsWith("AMP5402:", refused, StringComparison.Ordinal);
        Assert.Contains(says, refused, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pair_plays_one_output_left_and_the_other_right()
    {
        BuildReport alone = await Build(Inner);
        short[] pad = Samples(Data(alone.Blocks.First(b => b.Block == "pad").TakeId!));
        short[] master = Samples(Data(alone.MasterTakeId!));
        byte[] pair = Data((await Build(Outer("  file songs/inner\n  left pad.audio\n  right output"))).Blocks.First(b => b.Block == "intro").TakeId!);
        Assert.Equal(2, BitConverter.ToInt16(pair, 22));
        int n = Math.Min(pad.Length, master.Length);
        Assert.Equal(pad[..n], Samples(pair, 0)[..n]);
        Assert.Equal(master[..n], Samples(pair, 1)[..n]);
    }

    [Theory]
    [InlineData("  file songs/inner\n  left pad.audio")]
    [InlineData("  file songs/inner\n  right pad.audio")]
    [InlineData("  file songs/inner\n  left pad.audio\n  right output\n  output pad")]
    public async Task Left_and_right_go_together_and_not_with_output(string body)
    {
        Assert.StartsWith("AMP5402:", await Refused(Outer(body)), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("ample 3  takes 16  tempo 110  master-seed 5", "this song is 110 bpm in 4/4")]
    [InlineData("ample 3  takes 16  tempo 120  meter 2/2  master-seed 5", "this song is 120 bpm in 2/2")]
    public async Task The_tempo_line_follows_this_song_also_from_the_cache(string head, string says)
    {
        // the imported song is unchanged; this song is built at 120 in 4/4 first, then at another tempo or meter (2/2 has the bar length of 4/4)
        Assert.Contains("this song is 120 bpm in 4/4", (await Build(Outer("  file songs/inner"))).Blocks.First(b => b.Block == "intro").Message, StringComparison.Ordinal);
        Assert.Contains(says, (await Build(Outer("  file songs/inner", head))).Blocks.First(b => b.Block == "intro").Message, StringComparison.Ordinal);
        BlockResult again = (await Build(Outer("  file songs/inner", head))).Blocks.First(b => b.Block == "intro");
        Assert.Equal("cached", again.Status);
        Assert.Contains(says, again.Message, StringComparison.Ordinal);
    }

    // a sound at bar 3 that goes into a send, and one that is the key of a sound at bar 1
    private const string Late = "composition \"Late\" { ample 3  takes 16  tempo 120  master-seed 7 }\n\nmidi-clip high at 3 for 2 {\n  notes 1:0:3:60:110 2:0:3:64:110\n}\n\n"
        + "synth lead at 3 for 2 {\n  wave sine\n  from high.notes -> notes\n}\n\nmidi-clip deep at 1 for 4 {\n  notes 1:0:4:36:100 2:0:4:38:100 3:0:4:40:100 4:0:4:41:100\n}\n\n"
        + "synth low at 1 for 4 {\n  wave sine\n  from deep.notes -> notes\n}\n\n";

    /// <summary>
    /// An older song that follows the later tempos of the song that plays it keeps its late sounds where they were (InputPlaces). The sums were made by the version before that rule
    /// (e188cae632).
    /// </summary>
    /// <param name="block">The block with the late sound.</param>
    /// <param name="sum">The sum of what is heard.</param>
    [Theory]
    [InlineData("send x {\n  from lead.audio -> audio1\n  from low.audio -> audio2\n}\n\nmaster output {\n  tail off\n  from x.through -> audio\n}\n", "F2687BB957043806")]
    [InlineData(
        "compressor x {\n  threshold -40 dB\n  ratio 20\n  attack 1 ms\n  from low.audio -> audio\n  from lead.audio -> key\n}\n\n"
            + "master output {\n  tail off\n  from x.audio -> audio\n}\n", "8A1B5464046D6FB0")]
    public async Task An_older_song_that_follows_later_tempos_keeps_its_late_sounds(string block, string sum)
    {
        Write("songs/inner", Late + block);
        BlockResult intro = (await Build(Outer("  file songs/inner\n  tempo song", "ample 4  takes 16  tempo 120  tempo 90 at 2  master-seed 5"))).Blocks.First(b => b.Block == "intro");
        byte[] heard = Data(intro.TakeId!);
        Assert.Contains(Samples(heard), v => v != 0);
        Assert.Equal(sum, Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(heard))[..16]);
        // it does follow: at one tempo it is another sound
        BlockResult even = (await Build(Outer("  file songs/inner\n  tempo song", "ample 4  takes 16  tempo 120  master-seed 5"))).Blocks.First(b => b.Block == "intro");
        Assert.NotEqual(intro.TakeId, even.TakeId);
    }

    [Theory]
    [InlineData("Inner")]
    [InlineData("tempo 90 mix")]
    [Trait("Speed", "Slow")]
    public async Task Tempo_song_builds_the_song_at_this_songs_tempo(string title)
    {
        // the title may hold the word tempo: the text is not edited, the parsed line gets the tempo
        string inner = Inner.Replace("\"Inner\"", $"\"{title}\"", StringComparison.Ordinal);
        Write("songs/inner", inner);
        short[] expected = Samples(Data((await Build(inner.Replace("tempo 96", "tempo 120", StringComparison.Ordinal))).MasterTakeId!));
        BlockResult intro = (await Build(Outer("  file songs/inner\n  tempo song"))).Blocks.First(b => b.Block == "intro");
        short[] played = Samples(Data(intro.TakeId!));
        Assert.Equal(expected, played[..expected.Length]);
        // the meter stays its own (3/4), so the line still says so, now at 120
        Assert.Contains("plays at its own 120 bpm in 3/4", intro.Message, StringComparison.Ordinal);
        BlockResult own = (await Build(Outer("  file songs/inner"))).Blocks.First(b => b.Block == "intro");
        Assert.NotEqual(intro.TakeId, own.TakeId);
        Assert.Contains("plays at its own 96 bpm in 3/4", own.Message, StringComparison.Ordinal);

        // another tempo of this song gives another take, and the recipe of a baked block follows it
        BlockResult at110 = (await Build(Outer("  file songs/inner\n  tempo song", "ample 3  takes 16  tempo 110  master-seed 5"))).Blocks.First(b => b.Block == "intro");
        Assert.NotEqual(intro.TakeId, at110.TakeId);
        Ample.Language.BlockNode block = EngineRig.Parse(Outer("  file songs/inner\n  tempo song")).Blocks.First(b => b.Name == "intro");
        Assert.NotEqual(ImportAmplet.Recipe(rig.ProjectRoot, EngineRig.Spec, block, 120), ImportAmplet.Recipe(rig.ProjectRoot, EngineRig.Spec, block, 110));
    }

    [Fact]
    public async Task A_song_without_a_tempo_is_refused_with_its_first_error()
    {
        Write("songs/inner", Inner.Replace("tempo 96  ", string.Empty, StringComparison.Ordinal));
        Assert.Contains("the first AMP1003 on line 1", await Refused(Outer("  file songs/inner\n  tempo song")), StringComparison.Ordinal);
    }

    private static string LoudFloat(string master) =>
        "composition \"Loud\" { ample 3  tempo 96  meter 3/4  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am F G\n  bars 4\n}\n\n"
        + "synth pad {\n  wave saw\n  gain 0 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n" + master + "  from pad.audio -> audio\n}\n";

    private async Task<(float[] Alone, float[] Played)> FloatImport(string master)
    {
        Write("songs/loud", LoudFloat(master));
        BuildReport alone = await Build(LoudFloat(master));
        BuildReport outer = await Build(Outer("  file songs/loud", "ample 3  tempo 120  master-seed 5"));
        byte[] aloneData = Data(alone.MasterTakeId!), playedData = Data(outer.Blocks.First(b => b.Block == "intro").TakeId!);
        Assert.True(Ample.Audio.Engine.FloatTake.Is(aloneData));
        Assert.True(Ample.Audio.Engine.FloatTake.Is(playedData));
        return (Ample.Audio.Engine.FloatTake.Decode(aloneData).Left, Ample.Audio.Engine.FloatTake.Decode(playedData).Left);
    }

    [Fact]
    [Trait("Speed", "Slow")]
    public async Task In_float_the_imported_master_keeps_its_limiter_and_its_slice_as_the_song_builds_alone()
    {
        (float[] alone, float[] played) = await FloatImport("  limiter -12 dB\n  slice_from 2\n  slice_to 3\n");
        Assert.Equal(alone, played[..alone.Length]);
        Assert.All(played[alone.Length..], v => Assert.Equal(0f, v));
        // the ceiling is -12 dB (0.251); the same song with the ceiling at 0 dB is louder, so the source really goes over it
        Assert.InRange(alone.Max(Math.Abs), 0.1f, 0.2535f);

        // only the limiter changes (the ceiling is clamped at -12 dB, so 0 dB is the louder song): the imported sound follows it
        (float[] louder, float[] louderPlayed) = await FloatImport("  limiter 0 dB\n  slice_from 2\n  slice_to 3\n");
        Assert.Equal(louder, louderPlayed[..louder.Length]);
        Assert.True(louder.Max(Math.Abs) > 0.3f);
        Assert.NotEqual(played, louderPlayed);

        (float[] shorter, float[] shorterPlayed) = await FloatImport("  limiter -12 dB\n  slice_from 2\n  slice_to 2\n");
        Assert.Equal(shorter, shorterPlayed[..shorter.Length]);
        Assert.True(shorter.Length < alone.Length);
        Assert.NotEqual(played, shorterPlayed);
    }

    [Fact]
    public async Task An_ample_2_float_song_is_imported_as_its_16_bit_master_take()
    {
        string text = "composition \"Old\" { ample 2  takes float  tempo 96  meter 3/4  master-seed 20261017 }\n\nmidi-clip phrase {\n  chords C Am F G\n  bars 4\n}\n\n"
            + "synth pad {\n  wave saw\n  gain 0 dB\n  from phrase.notes -> notes\n}\n\nmaster output {\n  limiter -12 dB\n  from pad.audio -> audio\n}\n";
        Write("songs/old", text);
        byte[] alone = Data((await Build(text)).MasterTakeId!);
        Assert.False(Ample.Audio.Engine.FloatTake.Is(alone));
        byte[] played = Data((await Build(Outer("  file songs/old", "ample 3  tempo 120  master-seed 5"))).Blocks.First(b => b.Block == "intro").TakeId!);
        float[] imported = Ample.Audio.Engine.FloatTake.Decode(played).Left;
        float[] master = [.. Samples(alone).Select(v => v / 32768f)];
        Assert.Equal(master, imported[..master.Length]);
    }

    private static short[] Samples(byte[] wav, int channel = 0)
    {
        int at = 12;
        while (System.Text.Encoding.ASCII.GetString(wav, at, 4) != "data") at += 8 + BitConverter.ToInt32(wav, at + 4);
        int size = BitConverter.ToInt32(wav, at + 4), channels = BitConverter.ToInt16(wav, 22);
        short[] samples = new short[size / 2 / channels];
        for (int i = 0; i < samples.Length; i++) samples[i] = BitConverter.ToInt16(wav, at + 8 + (((i * channels) + channel) * 2));
        return samples;
    }
}
