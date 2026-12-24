using System.Globalization;
using System.Text.Json;
using Ample.Tracker.Foundations;

namespace Ample.Tracker.Tests;

/// <summary>The text form, over the corpus that tools/tracker-oracle/text.py makes; tracker-text.test.mjs does the same in JavaScript.</summary>
public class TextTests
{
    private static readonly JsonElement Texts = Corpus.Json("text.json");

    public static TheoryData<string> Good => [.. Texts.List("good").Select(t => t.Str("name"))];

    public static TheoryData<int> Bad => [.. Enumerable.Range(0, Texts.GetProperty("bad").GetArrayLength())];

    public static TheoryData<int> Doubtful => [.. Enumerable.Range(0, Texts.GetProperty("warn").GetArrayLength())];

    public static TheoryData<string> Files => [.. TrackerFixtures.Names];

    public static TheoryData<string> Untidy => [.. Texts.List("tidy").Select(t => t.Str("name"))];

    /// <summary>The WAV files that the texts of the corpus name.</summary>
    internal static TrackerSampleBytes? Sounds(string path)
    {
        if (!Texts.GetProperty("files").TryGetProperty(path, out JsonElement file)) return null;
        byte[] wav = Convert.FromBase64String(file.GetString()!);
        return new TrackerSampleBytes(wav, Hashing.Hex(wav));
    }

    internal static TrackerParse Read(string text) => TrackerText.Parse(text, Sounds, TrackerLimits.Default, CancellationToken.None);

    private static string Said(IEnumerable<TrackerIssue> issues) =>
        string.Join('\n', issues.Select(i => $"{i.Severity} {i.Code} {i.Place.Line}:{i.Place.Column} {i.Message}"));

    [Theory]
    [MemberData(nameof(Good))]
    [Trait("Matrix", "KT-01 KM-01")]
    public void A_text_says_what_it_says(string name)
    {
        JsonElement one = Texts.List("good").First(t => t.Str("name") == name);
        TrackerParse read = Read(one.Str("text"));
        Assert.True(read.Module is not null, Said(read.Issues));
        foreach (JsonProperty wanted in one.GetProperty("expect").EnumerateObject())
        {
            TrackerFixtures.AssertIs(wanted.Value, TrackerFixtures.Dig(read.Module, wanted.Name), wanted.Name);
        }

        string[] codes = one.TryGetProperty("issues", out JsonElement issues) ? [.. issues.EnumerateArray().Select(c => c.GetString()!)] : [];
        foreach (string code in codes) Assert.Contains(read.Issues, i => i.Code == code);
        AssertComesBack(read.Module);
    }

    /// <summary>A caller that goes on without a file gives one without bytes; the loop and the hash of the text do not refuse it then.</summary>
    [Fact]
    [Trait("Matrix", "KT-01")]
    public void A_file_without_bytes_is_a_silent_sample()
    {
        string text = $"tracker 1\nformat it\nsample 1 \"x\" file \"s/gone.wav\" sha256={new string('0', 64)} loop 0..900\n";
        TrackerParse without = TrackerText.Parse(text, _ => new TrackerSampleBytes(default, ""), TrackerLimits.Default, CancellationToken.None);
        Assert.True(without.Module is not null, Said(without.Issues));
        TrackerSample sample = Assert.Single(without.Module.Samples);
        Assert.True(sample.Missing);
        Assert.Equal(0, sample.Frames);
        Assert.Contains(Read(text).Issues, i => i.Code == "AMP7021");
    }

    [Theory]
    [MemberData(nameof(Files))]
    [Trait("Matrix", "KT-01")]
    public void A_module_goes_into_a_text_and_comes_back(string name) => AssertComesBack(TrackerFixtures.Module(name));

    private static void AssertComesBack(TrackerModule module)
    {
        Dictionary<string, byte[]> files = [];
        TrackerExtract made = TrackerImport.ToText(module, "sounds", CancellationToken.None);
        foreach ((string path, byte[] bytes) in made.Files) Assert.True(files.TryAdd(path, bytes), path);
        TrackerParse back = TrackerText.Parse(
            made.Text, p => files.TryGetValue(p, out byte[]? wav) ? new TrackerSampleBytes(wav, Hashing.Hex(wav)) : null, TrackerLimits.Default, CancellationToken.None);
        Assert.True(back.Module is not null, Said(back.Issues));
        Assert.Equal("", string.Join('\n', TrackerModule.Difference(module, back.Module).Select(d => d.What)));
        TrackerExtract again = TrackerImport.ToText(back.Module, "sounds", CancellationToken.None);
        Assert.Equal(made.Text, again.Text);
        Assert.Equal(made.Files.Select(f => f.Path), again.Files.Select(f => f.Path));
        foreach (((_, byte[] first), (_, byte[] second)) in made.Files.Zip(again.Files)) Assert.Equal(first, second);
        Assert.Equal(module.ContentHash, back.Module.ContentHash);
        Assert.Equal(made.Text, TrackerText.FormatText(made.Text));
    }

    [Theory]
    [MemberData(nameof(Bad))]
    [Trait("Matrix", "KT-02")]
    public void What_is_wrong_is_told_with_its_place(int number) => AssertTold(Texts.GetProperty("bad")[number], TrackerSeverity.Error);

    [Theory]
    [MemberData(nameof(Doubtful))]
    [Trait("Matrix", "KT-02")]
    public void What_is_doubtful_is_told_and_plays(int number) => AssertTold(Texts.GetProperty("warn")[number], TrackerSeverity.Warning);

    private static void AssertTold(JsonElement one, TrackerSeverity severity)
    {
        TrackerParse read = Read(one.Str("text"));
        Assert.Equal(severity == TrackerSeverity.Error, read.Module is null);
        Assert.NotNull(read.Map);
        foreach (JsonElement place in one.List("places"))
        {
            int[] at = place.Ints();
            Assert.True(
                read.Issues.Any(i => i.Code == one.Str("code") && i.Severity == severity && i.Place.Line == at[0] && i.Place.Column == at[1]),
                $"{one.Str("text")}\nwanted {one.Str("code")} at {at[0]}:{at[1]}, found:\n{Said(read.Issues)}");
        }
    }

    [Theory]
    [MemberData(nameof(Untidy))]
    [Trait("Matrix", "KT-03")]
    public void A_text_is_made_tidy_and_keeps_its_comments(string name)
    {
        JsonElement one = Texts.List("tidy").First(t => t.Str("name") == name);
        string tidy = TrackerText.FormatText(one.Str("text"));
        Assert.Equal(one.Str("tidy"), tidy);
        Assert.Equal(tidy, TrackerText.FormatText(tidy));
    }

    [Fact]
    [Trait("Matrix", "KT-03")]
    public void Tidying_changes_no_meaning()
    {
        foreach (JsonElement one in Texts.List("good"))
        {
            TrackerParse before = Read(one.Str("text")), after = Read(TrackerText.FormatText(one.Str("text")));
            Assert.Empty(TrackerModule.Difference(before.Module!, after.Module!));
        }
    }

    [Fact]
    [Trait("Matrix", "KT-04")]
    public void Cells_are_read_and_written()
    {
        foreach (JsonElement one in Texts.List("cells"))
        {
            JsonElement[] parts = [.. one.EnumerateArray()];
            TrackerFormat format = Enum.Parse<TrackerFormat>(parts[0].GetString()!, true);
            string text = parts[1].GetString()!;
            Assert.Null(CellCodec.ReadCell(text, format, out TrackerCell cell));
            Assert.Equal(parts[2].GetString() ?? text, CellCodec.WriteCell(cell, format));
        }
    }

    [Theory]
    [InlineData(TrackerFormat.Mod)]
    [InlineData(TrackerFormat.S3m)]
    [InlineData(TrackerFormat.Xm)]
    [InlineData(TrackerFormat.It)]
    [InlineData(TrackerFormat.Mptm)]
    [Trait("Matrix", "KT-04")]
    public void Every_cell_comes_back(TrackerFormat format)
    {
        int count = 0;
        TrackerEffect[] effects = [.. Enum.GetValues<TrackerEffect>().Where(e => Formats.EffectLetters.Has(format, e))];
        VolumeCommand[] volumes = [.. Enum.GetValues<VolumeCommand>().Where(v => v is VolumeCommand.None or VolumeCommand.Raw || Formats.EffectLetters.HasVolume(format, v))];
        foreach (int note in new[] { 0, 1, 61, 120, 251, 254, 255 })
        {
            foreach (byte instrument in new byte[] { 0, 1, 99, 255 })
            {
                foreach (VolumeCommand command in volumes)
                {
                    int most = command == VolumeCommand.None ? 0 : command == VolumeCommand.Raw ? 255 : Formats.EffectLetters.VolumeMax(format, command);
                    foreach (TrackerEffect effect in effects)
                    {
                        // Tempo and speed are one letter in MOD and XM: the parameter chooses.
                        bool numbered = Formats.EffectLetters.IsNumbered(format);
                        int param = effect == TrackerEffect.None ? 0 : effect == TrackerEffect.Speed ? 0x1F : effect == TrackerEffect.Tempo ? 0x20 : numbered ? 0x0A : 0xF3;
                        TrackerCell cell = new((byte)note, instrument, command, (ushort)most, effect, (ushort)param);
                        string text = CellCodec.WriteCell(cell, format);
                        TrackerIssue? wrong = CellCodec.ReadCell(text, format, out TrackerCell back);
                        if (wrong is not null || back != cell) Assert.Fail($"{format} {cell}: {text} gave {back} {wrong?.Message}");
                        count++;
                    }
                }
            }
        }

        Assert.True(count > 300);
        for (int n = 1; n <= 120; n++) Assert.Equal(n, CellCodec.NoteOf(CellCodec.NoteName((byte)n)));
    }

    [Fact]
    [Trait("Matrix", "KT-05")]
    public void Floats_get_their_shortest_decimal()
    {
        int count = 0;
        foreach (JsonElement pair in Texts.List("floats"))
        {
            int bits = pair[0].GetInt32();
            string wanted = pair[1].GetString()!;
            Assert.Equal((bits, wanted), (bits, Num.Shortest32(BitConverter.Int32BitsToSingle(bits))));
            Assert.Equal(bits, BitConverter.SingleToInt32Bits((float)Num.Parse(wanted)));
            count++;
        }

        Assert.Equal(2000, count);
    }

    [Fact]
    [Trait("Matrix", "KT-06")]
    public void Reading_only_what_changed_gives_what_a_whole_reading_gives()
    {
        string text = Texts.Str("edited");
        TrackerParse before = Read(text);
        AssertSame(text, before, Read(text));
        foreach (JsonElement edit in Texts.List("edits"))
        {
            string old = edit[0].GetString()!, now = edit[1].GetString()!;
            int at = text.IndexOf(old, StringComparison.Ordinal);
            text = text[..at] + now + text[(at + old.Length)..];
            before = TrackerText.Parse(text, before, Sounds, TrackerLimits.Default, CancellationToken.None);
            AssertSame(text, before, Read(text));
        }

        // Every place, with a character put in and taken out: also one that opens a brace or a quote.
        text = Texts.Str("edited");
        TrackerParse whole = Read(text);
        for (int i = 0; i <= text.Length; i++)
        {
            foreach (string put in new[] { "{", "}", "\n", "\"", "7" })
            {
                string changed = text[..i] + put + text[i..];
                TrackerParse one = TrackerText.Parse(changed, whole, Sounds, TrackerLimits.Default, CancellationToken.None);
                AssertSame(changed, one, Read(changed));
                AssertSame(text, TrackerText.Parse(text, one, Sounds, TrackerLimits.Default, CancellationToken.None), whole);
            }
        }
    }

    private static void AssertSame(string text, TrackerParse a, TrackerParse b)
    {
        Assert.True(Said(b.Issues) == Said(a.Issues), $"{text}\nwhole:\n{Said(b.Issues)}\nin parts:\n{Said(a.Issues)}");
        Assert.Equal(b.Module is null, a.Module is null);
        if (a.Module is not null) Assert.Empty(TrackerModule.Difference(a.Module, b.Module!));
        Assert.Equal(b.Map.Lines, a.Map.Lines);
        for (int n = 0; n < 4; n++)
        {
            Assert.Equal((text, b.Map.SpanOfPattern(n)), (text, a.Map.SpanOfPattern(n)));
            Assert.Equal(b.Map.SpanOfInstrument(n), a.Map.SpanOfInstrument(n));
            Assert.Equal(b.Map.SpanOfSample(n), a.Map.SpanOfSample(n));
            Assert.Equal(b.Map.SpanOfSequence(n), a.Map.SpanOfSequence(n));
            Assert.Equal(b.Map.SpanOfChannel(n), a.Map.SpanOfChannel(n));
            for (int row = 0; row < 17; row++)
            {
                Assert.Equal(b.Map.LineOfRow(n, row), a.Map.LineOfRow(n, row));
                Assert.Equal(b.Map.SpanOfRow(n, row), a.Map.SpanOfRow(n, row));
            }
        }
    }

    [Fact]
    [Trait("Matrix", "KT-06")]
    public void The_map_finds_rows_and_cells_in_the_text_and_back()
    {
        string text = "tracker 1\nformat it\npattern 3 rows 8 {\n\n  2  1 C-5 01 v64 G04 | 12 ===  # x\n}\npattern 4 rows 4 { 1 2 E-5 }\n";
        TrackerTextMap map = Read(text).Map;
        string At(TextSpan? span) => text.Substring(span!.Value.Start, span.Value.Length);
        Assert.Equal(5, map.LineOfRow(3, 2));
        Assert.Equal(-1, map.LineOfRow(3, 3));
        Assert.Equal(7, map.LineOfRow(4, 1));
        Assert.Equal("C-5", At(map.SpanOfCell(3, 2, 1, TrackerColumn.Note)));
        Assert.Equal("01", At(map.SpanOfCell(3, 2, 1, TrackerColumn.Instrument)));
        Assert.Equal("v64", At(map.SpanOfCell(3, 2, 1, TrackerColumn.Volume)));
        Assert.Equal("G", At(map.SpanOfCell(3, 2, 1, TrackerColumn.Effect)));
        Assert.Equal("04", At(map.SpanOfCell(3, 2, 1, TrackerColumn.Param)));
        Assert.Equal("===", At(map.SpanOfCell(3, 2, 12, TrackerColumn.Note)));
        Assert.Equal("E-5", At(map.SpanOfCell(4, 1, 2, TrackerColumn.Note)));
        Assert.Null(map.SpanOfCell(3, 2, 5, TrackerColumn.Note));
        TrackerPlace place = map.PlaceAt(text.IndexOf("G04", StringComparison.Ordinal));
        Assert.Equal((3, 2, 1, 5), (place.Pattern, place.Row, place.Channel, place.Line));
        Assert.Equal(12, map.PlaceAt(text.IndexOf("===", StringComparison.Ordinal)).Channel);
        Assert.Equal(8, map.Lines);
    }

    [Fact]
    [Trait("Matrix", "KT-08")]
    public void A_WAV_file_says_its_rate_and_loops()
    {
        TrackerModule module = Read(
            "tracker 1\nsample 1 \"Ab c!\" file \"s/ramp.wav\" rate 22050 loop 2..6 ping-pong sustain 0..3\nsample 2 file \"s/small.wav\"\n"
            + "sample 3 \"x\" file \"s/ramp.wav\" rate 22050 loop 2..6 ping-pong sustain 0..3").Module!;
        TrackerExtract made = TrackerImport.ToText(module, "f", CancellationToken.None);
        Assert.Equal(["f/01-ab-c.wav", "f/02-sample.wav"], made.Files.Select(f => f.Path));
        byte[] wav = made.Files[0].Bytes;
        Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
        Assert.Equal(wav.Length - 8, BitConverter.ToInt32(wav, 4));
        Assert.Equal(22050, BitConverter.ToInt32(wav, 24));
        Assert.Equal("smpl"u8.ToArray(), wav[36..40]);
        Assert.Equal(2, BitConverter.ToInt32(wav, 72));
        Assert.Equal((0, 0, 2), (BitConverter.ToInt32(wav, 84), BitConverter.ToInt32(wav, 88), BitConverter.ToInt32(wav, 92)));
        Assert.Equal((1, 2, 5), (BitConverter.ToInt32(wav, 108), BitConverter.ToInt32(wav, 112), BitConverter.ToInt32(wav, 116)));
        Assert.Equal("data"u8.ToArray(), wav[128..132]);
        Assert.Equal(16, BitConverter.ToInt32(wav, 132));
        Assert.Equal(152, wav.Length);
        byte[] small = made.Files[1].Bytes;
        Assert.Equal(new byte[] { 128, 138, 255, 0, 127, 133 }, small[44..50]);
    }

    [Fact]
    public void Words_get_colours_help_and_proposals()
    {
        string text = "tracker 1\nformat it\ninstrument 1 \"Bass\" {\n  nna fade\n}\npattern 0 rows 8 {\n  0 1 C-5 01 v64 G04 # x\n}\nsequence 1 { 0 }\n";
        IReadOnlyList<TrackerToken> tokens = TrackerText.Tokens(text);
        for (int i = 1; i < tokens.Count; i++) Assert.True(tokens[i].Start >= tokens[i - 1].Start + tokens[i - 1].Length);
        TrackerTokenKind Kind(string word) => tokens.First(t => t.Start == text.IndexOf(word, StringComparison.Ordinal)).Kind;
        Assert.Equal(TrackerTokenKind.Keyword, Kind("tracker"));
        Assert.Equal(TrackerTokenKind.Text, Kind("\"Bass\""));
        Assert.Equal(TrackerTokenKind.Option, Kind("nna"));
        Assert.Equal(TrackerTokenKind.Note, Kind("C-5"));
        Assert.Equal(TrackerTokenKind.Instrument, Kind("01"));
        Assert.Equal(TrackerTokenKind.Volume, Kind("v64"));
        Assert.Equal(TrackerTokenKind.Effect, Kind("G04"));
        Assert.Equal(TrackerTokenKind.Comment, Kind("# x"));
        Assert.Contains("Bass", TrackerText.Hover(text, text.IndexOf("01 v64", StringComparison.Ordinal))!.Body, StringComparison.Ordinal);
        Assert.StartsWith("G", TrackerText.Hover(text, text.IndexOf("G04", StringComparison.Ordinal) + 1)!.Title, StringComparison.Ordinal);
        Assert.Null(TrackerText.Hover(text, text.Length));
        Assert.Equal(["cut", "continue", "off", "fade"], TrackerText.Complete(text, text.IndexOf("fade", StringComparison.Ordinal)).Select(c => c.Label));
        Assert.Contains(TrackerText.Complete(text, text.IndexOf("G04", StringComparison.Ordinal)), c => c.Label == "A00");
        Assert.Contains(TrackerText.Complete(text + "pat", text.Length + 3), c => c.Label == "pattern");
        for (int i = 0; i <= text.Length; i++)
        {
            foreach (TrackerCompletion c in TrackerText.Complete(text, i)) Assert.InRange(c.Replace.End, i, text.Length);
            _ = TrackerText.Hover(text, i);
        }

        Assert.True(TrackerText.LooksLike("# a\n\n tracker 1"));
        Assert.False(TrackerText.LooksLike("track 1"));
        Assert.False(TrackerText.LooksLike("tracker"));
    }

    [Theory]
    [InlineData(TrackerFormat.Mod)]
    [InlineData(TrackerFormat.S3m)]
    [InlineData(TrackerFormat.Xm)]
    [InlineData(TrackerFormat.It)]
    [InlineData(TrackerFormat.Mptm)]
    public void Every_effect_has_a_help_text(TrackerFormat format)
    {
        IReadOnlyList<TrackerEffectInfo> all = TrackerEffects.For(format);
        foreach (char letter in Formats.EffectLetters.All(format)) Assert.Contains(all, e => e.Letter.StartsWith(letter));
        Assert.All(all, e =>
        {
            Assert.True(e.Name.Length > 2 && e.Help.Length > 10, e.Letter);
            Assert.True(Formats.EffectLetters.Has(format, e.Effect), e.Letter);
        });
    }

    [Fact]
    public void A_block_of_cells_goes_over_the_clipboard()
    {
        TrackerModule module = Read(Texts.Str("edited")).Module!;
        string text = CellCodec.WriteBlock(module, new TrackerSelection(0, 0, 1, TrackerColumn.Note, 4, 2, TrackerColumn.Param));
        Assert.StartsWith("tracker-cells it 5 2 nivep\n", text, StringComparison.Ordinal);
        TrackerCellBlock block = CellCodec.ReadBlock(text, TrackerFormat.It)!;
        Assert.Equal((5, 2, "nivep"), (block.Rows, block.Channels, block.Fields));
        Assert.Equal(module.Patterns[0].Cells[0], block.Cells[0]);
        Assert.Equal(module.Patterns[0].Cells[4 * module.Patterns[0].Channels], block.Cells[8]);
        TrackerCellBlock foreign = CellCodec.ReadBlock("ModPlug Tracker  IT\r\n|C-501v64G04|........A06\r\n|===........|...........\r\n", TrackerFormat.It)!;
        Assert.Equal((2, 2), (foreign.Rows, foreign.Channels));
        Assert.Equal(new TrackerCell(61, 1, VolumeCommand.Volume, 64, TrackerEffect.TonePortamento, 4), foreign.Cells[0]);
        Assert.Equal(new TrackerCell(0, 0, VolumeCommand.None, 0, TrackerEffect.Speed, 6), foreign.Cells[1]);
        Assert.Equal(255, foreign.Cells[2].Note);
        Assert.Null(CellCodec.ReadBlock("hello", TrackerFormat.It));
    }
}

/// <summary>Speed is measured alone.</summary>
[CollectionDefinition(nameof(TrackerSpeed), DisableParallelization = true)]
public class TrackerSpeed;

/// <summary>How long the text form may take.</summary>
[Collection(nameof(TrackerSpeed))]
public class TextSpeedTests
{
    [Fact]
    [Trait("Matrix", "KT-07")]
    public void One_cell_of_a_long_text_is_read_again_quickly()
    {
        System.Text.StringBuilder text = new("tracker 1\nformat it\n");
        for (int p = 0; text.Length < 2_000_000; p++)
        {
            text.Append(CultureInfo.InvariantCulture, $"pattern {p} rows 64 {{\n");
            for (int row = 0; row < 64; row++) text.Append(CultureInfo.InvariantCulture, $"  {row,2}  1 C-5 01 v64 G04 | 2 E-5 02 v32 A05 | 3 === | 4 G-5 03 p32 D0F\n");
            text.Append("}\n");
        }

        string whole = text.ToString();
        TrackerParse before = TextTests.Read(whole);
        TimeSpan best = TimeSpan.MaxValue;
        for (int i = 0; i < 12; i++)
        {
            int at = whole.IndexOf("G-5 03", whole.Length / 13 * (i + 1), StringComparison.Ordinal);
            string changed = whole[..at] + "A" + whole[(at + 1)..];
            System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
            TrackerParse now = TrackerText.Parse(changed, before, TextTests.Sounds, TrackerLimits.Default, CancellationToken.None);
            if (clock.Elapsed < best) best = clock.Elapsed;
            Assert.NotNull(now.Module);
        }

        Assert.True(best < TimeSpan.FromMilliseconds(10), $"The best of 12 took {best.TotalMilliseconds} ms.");
    }
}
