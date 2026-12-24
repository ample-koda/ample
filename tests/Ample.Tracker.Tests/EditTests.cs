using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ample.Tracker.Tests;

/// <summary>Every operation of the corpus: the text that comes out, the new files, and what is refused.</summary>
public sealed class EditTests
{
    private static readonly JsonElement Edits = Corpus.Json("edits.json");

    private static TrackerSampleBytes? Sound(string path) =>
        Edits.GetProperty("files").TryGetProperty(path, out JsonElement file) ? new TrackerSampleBytes(Convert.FromBase64String(file.GetString()!), "") : null;

    private static string Text(string name) => Edits.GetProperty("texts").Str(name);

    private static JsonElement Case(string name) => Edits.List("cases").First(c => c.Str("name") == name);

    public static TheoryData<string> Cases() => [.. Edits.List("cases").Select(c => c.Str("name"))];

    public static TheoryData<int> Refusals() => [.. Enumerable.Range(0, Edits.List("refused").Count())];

    public static TheoryData<int> Mistakes() => [.. Enumerable.Range(0, Edits.List("bad").Count())];

    private static TrackerEditResult Apply(string text, string command) => TrackerEdit.Apply(text, TrackerEditCommand.FromJson(command), Sound);

    private static string Said(TrackerEditResult r) => string.Join('\n', r.Issues.Select(i => $"{i.Severity} {i.Code} {i.Message}"));

    private static string Expected(JsonElement one)
    {
        string text = Text(one.Str("text"));
        foreach (JsonElement change in one.List("changes"))
        {
            string old = change[0].GetString()!;
            int at = text.IndexOf(old, StringComparison.Ordinal);
            Assert.True(at >= 0 && text.IndexOf(old, at + 1, StringComparison.Ordinal) < 0, $"the corpus says {old}, which is not once in the text");
            text = text[..at] + change[1].GetString() + text[(at + old.Length)..];
        }

        return text;
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Matrix", "KE-01")]
    public void An_operation_writes_the_text_that_was_asked(string name)
    {
        JsonElement one = Case(name);
        TrackerEditResult r = Apply(Text(one.Str("text")), one.GetProperty("command").GetRawText());
        Assert.True(!r.Issues.Any(i => i.Severity == TrackerSeverity.Error), Said(r));
        Assert.Equal(Expected(one), TrackerEdit.Patched(Text(one.Str("text")), r.Patches));
        string[] codes = [.. one.List("issues").Select(i => i.GetString()!)];
        if (one.TryGetProperty("free", out _)) Assert.All(codes, c => Assert.Contains(r.Issues, i => i.Code == c));
        else Assert.Equal(codes, r.Issues.Select(i => i.Code));
        if (one.TryGetProperty("selection", out JsonElement s)) AssertSelection(s, r.Selection);
        AssertFiles(one, r);
    }

    private static void AssertSelection(JsonElement wanted, TrackerSelection? found)
    {
        Assert.NotNull(found);
        Assert.Equal((wanted.Int("pattern"), wanted.Int("row1"), wanted.Int("channel1"), wanted.Str("column1")), (found.Pattern, found.Row1, found.Channel1, Word(found.Column1)));
        Assert.Equal((wanted.Int("row2"), wanted.Int("channel2"), wanted.Str("column2")), (found.Row2, found.Channel2, Word(found.Column2)));
    }

    private static string Word(TrackerColumn column) => column.ToString().ToLowerInvariant();

    private static void AssertFiles(JsonElement one, TrackerEditResult r)
    {
        JsonProperty[] wanted = one.TryGetProperty("files", out JsonElement files) ? [.. files.EnumerateObject()] : [];
        Assert.Equal(wanted.Select(f => f.Name).Order(), r.Files.Select(f => f.Path).Order());
        foreach (JsonProperty f in wanted)
        {
            // The WAV file is taken apart here, not by the reader of the core.
            ReadOnlySpan<byte> wav = r.Files.First(x => x.Path == f.Name).Bytes;
            Assert.Equal("RIFF", Encoding.ASCII.GetString(wav[..4]));
            Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav[4..]));
            int bits = 0;
            List<int[]> loops = [];
            List<int> frames = [];
            for (int at = 12; at + 8 <= wav.Length;)
            {
                string id = Encoding.ASCII.GetString(wav.Slice(at, 4));
                int size = BinaryPrimitives.ReadInt32LittleEndian(wav[(at + 4)..]);
                ReadOnlySpan<byte> part = wav.Slice(at + 8, size);
                if (id == "fmt ")
                {
                    bits = BinaryPrimitives.ReadInt16LittleEndian(part[14..]);
                    Assert.Equal((1, f.Value.Int("channels"), f.Value.Int("rate"), f.Value.Int("bits")), (part[0], part[2], BinaryPrimitives.ReadInt32LittleEndian(part[4..]), bits));
                }
                else if (id == "smpl")
                {
                    for (int i = 0; i < part[28]; i++)
                    {
                        ReadOnlySpan<byte> loop = part[(36 + i * 24)..];
                        loops.Add([BinaryPrimitives.ReadInt32LittleEndian(loop[8..]), BinaryPrimitives.ReadInt32LittleEndian(loop[12..]) + 1, loop[4]]);
                    }
                }
                else if (id == "data")
                {
                    for (int i = 0; i < size; i += bits / 8) frames.Add(bits == 8 ? part[i] - 128 : BinaryPrimitives.ReadInt16LittleEndian(part[i..]));
                }

                at += 8 + size + size % 2;
            }

            Assert.Equal(f.Value.GetProperty("frames").Ints(), frames);
            Assert.Equal(f.Value.List("loops").Select(l => $"{l[0]}..{l[1]} {(l[2].GetBoolean() ? 1 : 0)}"), loops.Select(l => $"{l[0]}..{l[1]} {l[2]}"));
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Matrix", "KE-02")]
    public void Line_ends_and_comments_stay_what_they_were(string name)
    {
        JsonElement one = Case(name);
        string text = Text(one.Str("text")).ReplaceLineEndings("\r\n");
        TrackerEditResult r = Apply(text, one.GetProperty("command").GetRawText());
        Assert.Equal(Expected(one).ReplaceLineEndings("\r\n"), TrackerEdit.Patched(text, r.Patches));
        int end = 0;
        foreach (TextPatch p in r.Patches)
        {
            Assert.True(p.Start >= end && p.Length >= 0 && (p.Length > 0 || p.Replacement.Length > 0), $"{name}: patches are in order, apart from each other, and do something");
            end = p.Start + p.Length;
        }
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    [Trait("Matrix", "KE-03")]
    public void A_wrong_command_is_refused_and_changes_nothing(int number)
    {
        JsonElement one = Edits.List("refused").ElementAt(number);
        TrackerEditResult r = Apply(Text("it"), one.GetProperty("command").GetRawText());
        TrackerIssue issue = Assert.Single(r.Issues);
        Assert.Equal((one.GetProperty("command").GetRawText(), one.Str("code"), TrackerSeverity.Error), (one.GetProperty("command").GetRawText(), issue.Code, issue.Severity));
        Assert.NotEqual("", issue.Message);
        Assert.Empty(r.Patches);
        Assert.Empty(r.Files);
        Assert.Null(r.Selection);
    }

    [Fact]
    [Trait("Matrix", "KE-03")]
    public void A_text_with_an_error_where_the_edit_is_stays_as_it_is()
    {
        string text = Text("it").Replace("fadeout 1024", "fadeout lots", StringComparison.Ordinal);
        TrackerEditResult r = Apply(text, """{"op":"instrument-set","instrument":1,"field":"pan","value":"3"}""");
        Assert.Equal("AMP7092", Assert.Single(r.Issues).Code);
        Assert.Empty(r.Patches);
        // Elsewhere in that text an edit goes on working.
        Assert.NotEmpty(Apply(text, """{"op":"set","pattern":0,"row":1,"channel":1,"note":"C-5"}""").Patches);
        Assert.Equal("AMP7092", Assert.Single(Apply("tracker 2\n" + text[10..], """{"op":"channel-add"}""").Issues).Code);
    }

    [Fact]
    [Trait("Matrix", "KE-05")]
    public void Volumes_are_filled_in_by_equal_steps()
    {
        JsonElement one = Case("volumes between");
        string text = TrackerEdit.Patched(Text("plain"), Apply(Text("plain"), one.GetProperty("command").GetRawText()).Patches);
        TrackerModule m = TrackerText.Parse(text, Sound, TrackerLimits.Default, CancellationToken.None).Module!;
        Assert.Equal([0, 16, 32, 48, 64], m.Patterns[0].Cells.Select(c => (int)c.Volume));
    }

    [Fact]
    [Trait("Matrix", "KE-06")]
    public void A_note_that_cannot_go_up_is_named()
    {
        string text = Text("it").Replace("1 G-5 01 v20", "1 B-9 01 v20", StringComparison.Ordinal);
        const string command = """{"op":"transpose","sel":{"pattern":0,"row1":0,"channel1":1,"column1":"note","row2":7,"channel2":3,"column2":"param"},"steps":1}""";
        TrackerEditResult r = Apply(text, command);
        TrackerIssue issue = Assert.Single(r.Issues);
        Assert.Equal(("AMP7093", 0, 6, 1), (issue.Code, issue.Place.Pattern, issue.Place.Row, issue.Place.Channel));
        Assert.Contains("B-9", issue.Message, StringComparison.Ordinal);
        Assert.Empty(r.Patches);
    }

    [Theory]
    [Trait("Matrix", "KE-07")]
    [InlineData("reverse-sample", "", new[] { 0, -1000, -2000, -3000, 3000, 2000, 1000, 0 })]
    [InlineData("crop", ",\"from\":2,\"to\":5", new[] { 2000, 3000, -3000 })]
    [InlineData("fade", ",\"from\":2,\"to\":5", new[] { 0, 1000, 2000, 1500, 0, -2000, -1000, 0 })]
    [InlineData("to-8-bit", "", new[] { 0, 4, 8, 12, -12, -8, -4, 0 })]
    public void The_sound_of_a_sample_changes_by_the_numbers(string op, string fields, int[] frames)
    {
        TrackerEditResult r = Apply(Text("it"), $"{{\"op\":\"{op}\",\"sample\":1{fields}}}");
        Assert.True(r.Files.Count == 1, Said(r));
        TrackerModule m = TrackerText.Parse(
            TrackerEdit.Patched(Text("it"), r.Patches), p => p == r.Files[0].Path ? new TrackerSampleBytes(r.Files[0].Bytes, "") : Sound(p), TrackerLimits.Default, CancellationToken.None).Module!;
        Assert.Equal(frames, m.Samples[0].Data.ToArray().Select(v => (int)v));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Matrix", "KE-08")]
    public void The_JSON_of_a_command_comes_back(string name)
    {
        JsonElement given = Case(name).GetProperty("command");
        TrackerEditCommand command = TrackerEditCommand.FromJson(given.GetRawText());
        string json = command.ToJson();
        Assert.Equal(json, TrackerEditCommand.FromJson(json).ToJson());
        JsonElement made = JsonDocument.Parse(json).RootElement;
        foreach (JsonProperty p in given.EnumerateObject()) Assert.Equal((p.Name, Plain(p.Value)), (p.Name, Plain(Within(made.GetProperty(p.Name), p.Value))));
    }

    // Only the fields that the corpus wrote: the others have their defaults.
    private static JsonElement Within(JsonElement made, JsonElement given)
    {
        if (given.ValueKind != JsonValueKind.Object) return made;
        Dictionary<string, JsonElement> kept = given.EnumerateObject().ToDictionary(p => p.Name, p => made.GetProperty(p.Name));
        return JsonSerializer.SerializeToElement(kept);
    }

    private static string Plain(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDouble().ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        JsonValueKind.Object => string.Join(',', value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => $"{p.Name}:{Plain(p.Value)}")),
        JsonValueKind.Array => string.Join(',', value.EnumerateArray().Select(Plain)),
        JsonValueKind.String => value.GetString()!,
        _ => value.GetRawText(),
    };

    [Theory]
    [MemberData(nameof(Mistakes))]
    [Trait("Matrix", "KE-08")]
    public void What_is_no_command_is_refused(int number) =>
        Assert.Throws<JsonException>(() => TrackerEditCommand.FromJson(Edits.List("bad").ElementAt(number).GetRawText()));

    [Fact]
    [Trait("Matrix", "KE-01")]
    public void Every_operation_has_a_case_and_is_refused_somewhere()
    {
        string[] ops = [.. typeof(TrackerEditCommand).GetCustomAttributes<JsonDerivedTypeAttribute>().Select(a => (string)a.TypeDiscriminator!)];
        Assert.Equal(typeof(TrackerEditCommand).GetNestedTypes().Where(t => t.IsSubclassOf(typeof(TrackerEditCommand))).Count(), ops.Length);
        string[] shown = [.. Edits.List("cases").Select(c => c.GetProperty("command").Str("op"))], refused = [.. Edits.List("refused").Select(c => c.GetProperty("command").Str("op"))];
        Assert.Empty(ops.Except(shown));
        // Nothing in these can be wrong.
        Assert.Empty(ops.Except(refused).Except(["patterns-renumber", "patterns-remove-unused", "clean-up"]));
    }
}
