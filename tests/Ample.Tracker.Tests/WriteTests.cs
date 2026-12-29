using System.Text.Json;
using Ample.Tracker.Formats;

namespace Ample.Tracker.Tests;

/// <summary>Writing files: what an export loses or refuses, the bytes that it makes, and that they are the song. The cases are
/// spec-tests/tracker/writes.json (made by tools/tracker-oracle/writes.py); tracker-write.test.mjs runs the same ones.</summary>
public sealed class WriteTests
{
    private static readonly JsonElement Writes = Corpus.Json("writes.json");

    /// <summary>The names of the cases.</summary>
    public static TheoryData<string> Cases => [.. Writes.List("cases").Select(c => c.Str("name"))];

    /// <summary>Every format with its flavours.</summary>
    public static TheoryData<string, string> Targets => new()
    {
        { "mod", "pt" }, { "mod", "multi" }, { "s3m", "st3" }, { "s3m", "modern" }, { "xm", "ft2" }, { "xm", "mpt" }, { "it", "it214" }, { "it", "it215" }, { "it", "mpt" }, { "mptm", "mpt" },
    };

    private static JsonElement Case(string name) => Writes.List("cases").First(c => c.Str("name") == name);

    private static TrackerFormat FormatOf(string word) => Enum.Parse<TrackerFormat>(word, true);

    private static TrackerModule Read(string text)
    {
        TrackerParse read = TextTests.Read(text);
        Assert.True(read.Module is not null, string.Join('\n', read.Issues.Select(i => $"{i.Place.Line}: {i.Code} {i.Message}")));
        return read.Module;
    }

    private static TrackerWriteOptions Options(JsonElement one) => new(
        FormatOf(one.Str("target")),
        one.TryGetProperty("flavour", out JsonElement f) ? f.GetString()! : "auto",
        one.TryGetProperty("sequence", out JsonElement s) ? s.GetInt32() : 0);

    private static TrackerModule Back(byte[] file)
    {
        TrackerReadResult read = TrackerFormats.Read(file, TrackerLimits.Default, CancellationToken.None);
        Assert.NotNull(read.Module);
        return read.Module;
    }

    private static bool IsRules(string what) =>
        what.StartsWith("The module is played by the rules of", StringComparison.Ordinal) || what.StartsWith("Rules of the old program that", StringComparison.Ordinal);

    private static string PlaceOf(JsonElement wanted, TrackerPlace found)
    {
        List<string> parts = [];
        foreach (JsonProperty p in wanted.EnumerateObject())
        {
            string value = p.Name switch
            {
                "sequence" => $"{found.Sequence}",
                "pattern" => $"{found.Pattern}",
                "row" => $"{found.Row}",
                "channel" => $"{found.Channel}",
                "field" => found.Field ?? "",
                _ => found.Chunk ?? "",
            };
            parts.Add($"{p.Name} {value}");
        }

        return string.Join(", ", parts);
    }

    private static string PlaceOf(JsonElement wanted) => string.Join(", ", wanted.EnumerateObject().Select(p => $"{p.Name} {p.Value}"));

    [Theory]
    [MemberData(nameof(Cases))]
    [Trait("Matrix", "KF-22 KF-23 KF-05 KF-20 KF-21")]
    public void An_export_says_what_it_loses(string name)
    {
        JsonElement one = Case(name);
        TrackerModule module = Read(one.Str("text"));
        TrackerWriteOptions options = Options(one);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
        if (one.TryGetProperty("refusals", out JsonElement refusals))
        {
            JsonElement[] wanted = [.. refusals.EnumerateArray()];
            Assert.Equal(wanted.Select(r => $"AMP7071 {r[0]} {PlaceOf(r[1])}"), plan.Refusals.Zip(wanted, (i, r) => $"{i.Code} {i.Message} {PlaceOf(r[1], i.Place)}"));
            Assert.Equal(wanted.Length, plan.Refusals.Count);
            Assert.Equal(0, plan.Bytes);
            Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None));
            return;
        }

        Assert.True(plan.Refusals.Count == 0, string.Join('\n', plan.Refusals.Select(r => $"{r.Code} {r.Message}")));
        CheckLosses(one, plan);
        if (one.TryGetProperty("chosen", out JsonElement chosen)) Assert.Equal(chosen.GetString(), plan.Flavour);
        byte[] file = TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None);
        Assert.Equal(plan.Bytes, file.Length);
        TrackerModule back = Back(file);
        Assert.Equal(options.Target, back.Profile.Format);
        if (one.TryGetProperty("expect", out JsonElement expect))
        {
            foreach (JsonProperty p in expect.EnumerateObject()) TrackerFixtures.AssertIs(p.Value, TrackerFixtures.Dig(back, p.Name), p.Name);
        }

        if (one.TryGetProperty("bytes", out JsonElement bytes))
        {
            foreach (JsonProperty p in bytes.EnumerateObject())
            {
                byte[] wanted = Convert.FromHexString(p.Value.GetString()!);
                Assert.Equal(p.Value.GetString(), Convert.ToHexString(file.AsSpan(Convert.ToInt32(p.Name, 16), wanted.Length)));
            }
        }

        if (one.TryGetProperty("same", out _)) Assert.Empty(Differences(module, back));
        // a list of losses that says the same is not the same plan
        string[] others = one.TryGetProperty("not_plan_of", out JsonElement names) ? [.. names.EnumerateArray().Select(n => n.GetString()!)] : [];
        foreach (JsonElement other in others.Select(Case))
        {
            TrackerWritePlan seen = TrackerFormats.PlanWrite(Read(other.Str("text")), Options(other), CancellationToken.None);
            Assert.Equal(plan.Losses.Select(l => (l.What, l.Count, l.ChangesSound)), seen.Losses.Select(l => (l.What, l.Count, l.ChangesSound)));
            Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module, options, seen.PlanId, CancellationToken.None));
        }
    }

    private static void CheckLosses(JsonElement one, TrackerWritePlan plan)
    {
        TrackerLoss[] found = [.. plan.Losses.Where(l => !IsRules(l.What))];
        Assert.All(plan.Losses, l => Assert.Equal("AMP7070", l.Code));
        if (one.TryGetProperty("rules", out JsonElement rules))
        {
            string said = string.Join(' ', plan.Losses.Where(l => IsRules(l.What)).Select(l => l.What));
            foreach (JsonElement word in rules.EnumerateArray()) Assert.Contains(word.GetString()!, said, StringComparison.Ordinal);
        }

        if (one.TryGetProperty("has", out JsonElement has))
        {
            foreach (JsonElement l in has.EnumerateArray())
            {
                string what = l[0].GetString()!;
                TrackerLoss loss = Assert.Single(found, f => f.What == what);
                Assert.Equal(Line(l), Line(loss, l[3]));
            }
        }

        if (!one.TryGetProperty("losses", out JsonElement losses)) return;
        JsonElement[] wanted = [.. losses.EnumerateArray()];
        Assert.Equal(wanted.Select(l => l[0].GetString()), found.Select(l => l.What));
        for (int i = 0; i < wanted.Length; i++) Assert.Equal(Line(wanted[i]), Line(found[i], wanted[i][3]));
    }

    private static string Line(JsonElement l) => $"{l[1].GetInt32()} {l[2].GetBoolean()} {PlaceOf(l[3])} {l[0]}";

    private static string Line(TrackerLoss l, JsonElement place) => $"{l.Count} {l.ChangesSound} {PlaceOf(place, l.First)} {l.What}";

    // Who made a file, and how it stores a sample, is of the file and not of the song.
    private static string[] Differences(TrackerModule a, TrackerModule b) =>
        [.. ModuleDifference.Find(a, b).Select(d => d.What).Where(w => w is not "made with" and not "saved with" && !w.EndsWith("way it is stored", StringComparison.Ordinal))];

    [Theory]
    [MemberData(nameof(Targets))]
    [Trait("Matrix", "KF-20")]
    public void Every_file_is_written_in_every_format_and_read_back(string target, string flavour)
    {
        TrackerWriteOptions options = new(FormatOf(target), flavour);
        foreach (string name in TrackerFixtures.Names)
        {
            TrackerModule module = TrackerFixtures.Module(name);
            TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
            Assert.True(plan.Refusals.All(r => r.Code == "AMP7071"), $"{name}: {string.Join("; ", plan.Refusals.Select(r => $"{r.Code} {r.Message}"))}");
            if (plan.Refusals.Count > 0) continue;
            byte[] file = TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None);

            // What was fitted once fits: nothing is lost the second time, and the bytes are the same.
            TrackerModule again = Back(file) with { Original = default };
            TrackerWritePlan second = TrackerFormats.PlanWrite(again, options, CancellationToken.None);
            Assert.True(second.Refusals.Count == 0, $"{name}: {string.Join("; ", second.Refusals.Select(r => r.Message))}");
            Assert.True(second.Losses.All(l => !l.ChangesSound), $"{name}: {string.Join("; ", second.Losses.Select(l => l.What))}");
            Assert.True(file.AsSpan().SequenceEqual(TrackerFormats.Write(again, options, second.PlanId, CancellationToken.None)), $"{name}: the second file has other bytes");
        }
    }

    [Fact]
    [Trait("Matrix", "KF-25")]
    public void An_unedited_module_is_its_own_file()
    {
        foreach (string name in TrackerFixtures.Names)
        {
            TrackerModule module = TrackerFixtures.Module(name);
            TrackerWriteOptions options = new(module.Profile.Format);
            TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
            Assert.Empty(plan.Losses);
            Assert.True(TrackerFixtures.Bytes(name).AsSpan().SequenceEqual(TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None)), name);
            Assert.True(TrackerFixtures.Bytes(name).AsSpan().SequenceEqual(module.Original.Span), name);
        }
    }

    [Theory]
    [InlineData("it-extended")]
    [InlineData("mptm-everything")]
    [InlineData("mod-tail")]
    [Trait("Matrix", "KF-21")]
    public void What_AMPLE_does_not_know_stays_after_an_edit(string name)
    {
        TrackerModule module = TrackerFixtures.Module(name);
        Assert.NotEmpty(module.Extras);
        TrackerModule edited = module with { Title = "x" };
        TrackerWriteOptions options = new(module.Profile.Format);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(edited, options, CancellationToken.None);
        TrackerModule back = Back(TrackerFormats.Write(edited, options, plan.PlanId, CancellationToken.None));
        Assert.Equal("x", back.Title);
        foreach (TrackerExtra e in module.Extras.Where(e => e.Id is not ".FSM" and not "0" and not "current sequence"))
            Assert.Contains(back.Extras, b => b.Id == e.Id && b.Place == e.Place && b.Data.Span.SequenceEqual(e.Data.Span));
    }

    [Fact]
    [Trait("Matrix", "KF-22")]
    public void Only_the_plan_that_was_seen_is_written()
    {
        TrackerModule module = Read(Case("16 bits become 8").Str("text"));
        TrackerWriteOptions options = new(TrackerFormat.Mod);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
        Assert.Equal(16, plan.PlanId.Length);
        Assert.Equal(plan.PlanId, TrackerFormats.PlanWrite(module, options, CancellationToken.None).PlanId);
        Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module, options, "", CancellationToken.None));
        Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module, new TrackerWriteOptions(TrackerFormat.Xm), plan.PlanId, CancellationToken.None));
        Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module with { Title = "x" }, options, plan.PlanId, CancellationToken.None));
    }

    [Fact]
    [Trait("Matrix", "KF-22")]
    public void The_untouched_file_and_one_that_is_written_again_are_two_plans()
    {
        TrackerModule module = TrackerFixtures.Module("it-214");
        TrackerWriteOptions copy = new(module.Profile.Format);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, copy, CancellationToken.None);
        TrackerWriteOptions again = copy with { Flavour = plan.Flavour };
        TrackerWritePlan other = TrackerFormats.PlanWrite(module, again, CancellationToken.None);
        Assert.Equal(plan.Flavour, other.Flavour);
        Assert.Empty(other.Losses);
        byte[] kept = TrackerFormats.Write(module, copy, plan.PlanId, CancellationToken.None);
        Assert.False(kept.AsSpan().SequenceEqual(TrackerFormats.Write(module, again, other.PlanId, CancellationToken.None)));
        Assert.Throws<ArgumentException>(() => TrackerFormats.Write(module, again, plan.PlanId, CancellationToken.None));
    }

    [Fact]
    [Trait("Matrix", "KF-24")]
    public void A_file_that_is_not_the_song_is_not_given()
    {
        // The volume of the first note of a MOD: the last byte of its first cell. Its C20 becomes C21.
        TrackerModule module = Read(Case("a period between two notes").Str("text"));
        TrackerWriteOptions options = new(TrackerFormat.Mod);
        Assert.Empty(WritePlanner.Make(module, options, -1, CancellationToken.None).Plan.Refusals);
        WrittenFile broken = WritePlanner.Make(module, options, 1087, CancellationToken.None);
        TrackerIssue said = Assert.Single(broken.Plan.Refusals);
        Assert.Equal("AMP7079", said.Code);
        Assert.Empty(broken.Bytes);
        Assert.Equal(0, broken.Plan.Bytes);
    }

    /// <summary>Sounds for the compression of IT.</summary>
    public static TheoryData<string, int> Sounds
    {
        get
        {
            TheoryData<string, int> all = [];
            foreach (string kind in new[] { "noise", "silence", "saw", "extremes" })
            {
                foreach (int frames in new[] { 1, 2, 1000, 0x4000, 0x4001, 0x8000, 0x8001 }) all.Add(kind, frames);
            }

            return all;
        }
    }

    [Theory]
    [MemberData(nameof(Sounds))]
    [Trait("Matrix", "KF-16")]
    public void Unpacking_a_packed_sample_gives_the_sample(string kind, int frames)
    {
        foreach (bool wide in new[] { false, true })
        {
            int top = wide ? 32767 : 127;
            uint seed = 7;
            for (int channels = 1; channels <= 2; channels++)
            {
                short[] data = new short[frames * channels];
                for (int i = 0; i < data.Length; i++)
                {
                    seed = seed * 1664525 + 1013904223;
                    data[i] = (short)(kind switch
                    {
                        "noise" => (int)(seed >> 16) % (2 * top + 2) - top - 1,
                        "silence" => 0,
                        "saw" => i * 5 % (2 * top + 2) - top - 1,
                        _ => i % 3 == 0 ? top : -top - 1,
                    });
                }

                foreach (bool twice in new[] { false, true })
                {
                    List<byte> packed = [];
                    for (int c = 0; c < channels; c++) packed.AddRange(ItCompression.Pack(data, c, channels, frames, wide, twice, CancellationToken.None));
                    DecodedSample back = ItCompression.Unpack(TrackerFixtures.Context([.. packed]), 0, frames, channels, wide, twice);
                    Assert.True(data.AsSpan().SequenceEqual(back.Data), $"{kind} {frames} frames, {channels} channels, wide {wide}, twice {twice}");
                    if (kind == "silence" && frames > 1000) Assert.True(packed.Count < frames * channels / 4, "silence is packed");
                }
            }
        }
    }

    [Theory]
    [InlineData("s3m", "scream-tracker-3-gus")]
    [InlineData("s3m", "s3m-openmpt")]
    [InlineData("it", "schism")]
    [InlineData("mptm", "openmpt-legacy")]
    [InlineData("xm", "milkytracker")]
    [Trait("Matrix", "KF-20")]
    public void A_file_of_AMPLE_names_the_program_whose_rules_it_has(string format, string profile)
    {
        string text = $"tracker 1\nformat {format}\nprofile {profile}\nchannel 1\nsample 1 file \"s/small.wav\" rate 8363 volume 64\npattern 0 rows 64 {{ 0 1 C-5 01 }}\nsequence 1 {{ 0 }}\n";
        TrackerModule module = Read(text);
        TrackerWriteOptions options = new(module.Profile.Format);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
        byte[] file = TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None);
        Assert.Equal(profile, Back(file).Profile.Name);
        Assert.Equal(profile, TrackerFormats.Sniff(file)?.Profile);
    }

    [Fact]
    [Trait("Matrix", "KF-22")]
    public void A_plugin_slot_stands_in_the_file_as_OpenMPT_writes_it()
    {
        TrackerModule module = Read("tracker 1\nformat it\nchannel 1 plugin 1\nsample 1 file \"s/small.wav\" rate 8363 volume 64\nplugin 1 \"wave\" {\n  id 54504D4F 204F464C\n"
            + "  data { AQID }\n  dry 0.5\n  program 3\n}\npattern 0 rows 64 { 0 1 C-5 01 }\nsequence 1 { 0 }\n");
        TrackerWriteOptions options = new(TrackerFormat.It);
        byte[] file = TrackerFormats.Write(module, options, TrackerFormats.PlanWrite(module, options, CancellationToken.None).PlanId, CancellationToken.None);

        // SaveMixPlugins (Load_it.cpp 2126-2168): 128 bytes, the length of the data and the data, and then the length of the parts that follow before those
        byte[] slot = file[file.AsSpan().IndexOf("FX00"u8)..];
        Assert.Equal(128 + 4 + 3 + 4 + 16, BitConverter.ToInt32(slot, 4));
        Assert.Equal([3, 0, 0, 0, 1, 2, 3, 16, 0, 0, 0, .. "DWRT"u8, 0, 0, 0, 0x3F, .. "PROG"u8, 3, 0, 0, 0], slot[(8 + 128)..(8 + 155)]);
    }

    [Theory]
    [InlineData("it", "it-openmpt")]
    [InlineData("mptm", "openmpt")]
    [Trait("Matrix", "KF-20")]
    public void A_file_of_AMPLE_is_not_put_right_as_one_of_an_old_OpenMPT(string format, string profile)
    {
        string text = $"tracker 1\nformat {format}\nprofile {profile}\nchannel 1\nsample 1 file \"s/small.wav\" rate 8363 volume 64\npattern 0 rows 64 {{ 0 1 C-5 01 }}\nsequence 1 {{ 0 }}\n";
        TrackerModule module = Read(text);
        TrackerWriteOptions options = new(module.Profile.Format);
        TrackerWritePlan plan = TrackerFormats.PlanWrite(module, options, CancellationToken.None);
        TrackerModule back = Back(TrackerFormats.Write(module, options, plan.PlanId, CancellationToken.None));
        Assert.Equal(module.Profile.Quirks.Bits.ToArray(), back.Profile.Quirks.Bits.ToArray());
        Assert.Equal(module.Profile.Mix, back.Profile.Mix);
    }
}
