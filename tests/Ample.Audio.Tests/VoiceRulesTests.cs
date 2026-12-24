using System.Text.Json;
using Ample.Audio.Engine;
using Ample.Audio.Voice;
using Ample.Core.Abstractions;
using Ample.Testing;

namespace Ample.Audio.Tests;

/// <summary>What a new note does to the notes before it, and the loop of a held key: the shared table that web/lib/test/voice-rules.test.mjs reads too.</summary>
public sealed class VoiceRulesTests
{
    private const int Release = 100;   // the release of the table in frames, at a rate of 1000

    private static JsonElement Table { get; } =
        JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "voice-rules", "cases.json")));

    private static VoiceRules Rules(JsonElement e) => VoiceRules.Of(
        "b", e.GetProperty("newNote").GetString()!, e.GetProperty("duplicate").GetString()!, e.GetProperty("action").GetString()!, e.GetProperty("fadeOutMs").GetDouble(), "poly", [])!;

    private static long Big(long v) => v == long.MaxValue ? -1 : v;

    private static List<VoiceEvent> Events(JsonElement e) => [.. e.EnumerateArray().Select(x => new VoiceEvent(
        x.GetProperty("frame").GetInt64(),
        x.GetProperty("kind").GetString() == "on" ? VoiceEventKind.On : VoiceEventKind.Off,
        x.GetProperty("note").GetInt32(),
        x.TryGetProperty("velocity", out JsonElement v) ? v.GetInt32() : 0,
        x.GetProperty("channel").GetInt32(),
        x.GetProperty("id").GetInt32()))];

    public static TheoryData<string> Allocations() => Ids("allocations");

    public static TheoryData<string> Holds() => Ids("holds");

    private static TheoryData<string> Ids(string part)
    {
        TheoryData<string> ids = [];
        foreach (JsonElement c in Table.GetProperty(part).EnumerateArray()) ids.Add(c.GetProperty("id").GetString()!);
        return ids;
    }

    private static JsonElement Case(string part, string id) => Table.GetProperty(part).EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);

    [Theory, Trait("Tracker", "FN-07")]
    [MemberData(nameof(Allocations))]
    public void A_new_note_meets_the_notes_of_its_channel(string id)
    {
        JsonElement c = Case("allocations", id);
        VoiceRules rules = Rules(c.GetProperty("rules"));
        VoiceSettings settings = new(8, ReleaseFrames: Release, Rules: rules, FadeFrames: (long)rules.FadeOutMs);
        IReadOnlyList<VoiceSegment> got = VoiceAllocator.Allocate(Events(c.GetProperty("events")), settings);
        string expected = string.Join('|', c.GetProperty("segments").EnumerateArray().Select(s => string.Join(',', s.EnumerateArray().Select(x => x.GetRawText()))));
        string actual = string.Join('|', got.Select(s => $"{s.Slot},{s.Start},{Big(s.End)},{Big(s.GateOff)},{s.Note},{(s.Cut ? "true" : "false")},{Big(s.FadeAt)}"));
        Assert.Equal(expected, actual);

        // the voices that sound, looked at every 10 frames (10 ms)
        (long From, int Voices)[] sounding = [.. c.GetProperty("sounding").EnumerateArray().Select(s => (s[0].GetInt64(), s[1].GetInt32()))];
        for (long frame = 0; frame < 1300; frame += 10)
        {
            int voices = got.Count(s => s.Start <= frame && frame < Math.Min(s.End, Math.Min(After(s.GateOff, Release), After(s.FadeAt, settings.FadeFrames))));
            Assert.Equal((frame, sounding.Last(s => s.From <= frame).Voices), (frame, voices));
        }

        static long After(long at, long frames) => at == long.MaxValue ? at : at + frames;
    }

    [Fact, Trait("Tracker", "FN-07")]
    public void A_list_of_notes_that_is_known_whole_meets_itself_the_same_way()
    {
        (int Channel, int Note, int Sample, long Start)[] notes =
            [.. Table.GetProperty("notes").EnumerateArray().Select(n => (n[0].GetInt32(), n[1].GetInt32(), n[2].GetInt32(), n[3].GetInt64()))];
        foreach (JsonElement c in Table.GetProperty("meetings").EnumerateArray())
        {
            VoiceMeetings meetings = new(Rules(c.GetProperty("rules")), notes);
            for (int i = 0; i < notes.Length; i++)
            {
                (long off, long cut, long fade) = meetings.Of(notes[i].Channel, notes[i].Note, notes[i].Sample, notes[i].Start);
                long[] expected = [.. c.GetProperty("expected")[i].EnumerateArray().Select(v => v.GetInt64())];
                Assert.True(expected.SequenceEqual([Big(off), Big(cut), Big(fade)]), $"{c.GetProperty("id").GetString()}, note {i}: {Big(off)} {Big(cut)} {Big(fade)}");
            }
        }
    }

    [Theory, Trait("Tracker", "FN-06")]
    [MemberData(nameof(Holds))]
    public void A_held_key_reads_its_own_loop_and_goes_on_from_there(string id)
    {
        JsonElement c = Case("holds", id), hold = c.GetProperty("hold"), loop = c.GetProperty("loop");
        short[] part = [.. Enumerable.Range(0, 400).Select(i => (short)i)];
        List<short> expected = [];
        foreach (JsonElement run in c.GetProperty("runs").EnumerateArray())
        {
            int from = run[0].GetInt32(), to = run[1].GetInt32(), step = to >= from ? 1 : -1;
            for (int i = from; i != to + step; i += step) expected.Add((short)i);
        }

        expected.AddRange(new short[c.GetProperty("zeros").GetInt32()]);
        SampleLoopSpec? after = loop.ValueKind == JsonValueKind.Null ? null : new SampleLoopSpec(
            loop.GetProperty("mode").GetString()!, loop.GetProperty("startMs").GetDouble(), loop.GetProperty("endMs").GetDouble(), loop.GetProperty("crossfadeMs").GetDouble(),
            loop.GetProperty("release").GetString()!);
        short[] got = SampleLoop.Hold(
            part, new SustainLoopSpec(hold.GetProperty("pingPong").GetBoolean(), hold.GetProperty("startMs").GetDouble(), hold.GetProperty("endMs").GetDouble()), after, 1000,
            c.GetProperty("length").GetInt64(), c.GetProperty("gate").GetInt64());
        Assert.Equal(expected, got);
    }

    [Fact, Trait("Tracker", "FN-07")]
    public void Nothing_that_changes_nothing_is_a_rule_and_mono_refuses_one()
    {
        Assert.Null(VoiceRules.Of("b", "continue", "off", "fade", 500, "poly", ["new-note", "duplicate"]));
        Assert.Null(VoiceRules.Of("b", "continue", "off", "cut", 0, "mono", []));
        Assert.Null(VoiceRules.Of("b", "continue", "off", "cut", 0, "legato", ["duplicate"]));
        foreach (string mode in new[] { "mono", "legato" })
        {
            AmpleException refused = Assert.Throws<AmpleException>(() => VoiceRules.Of("lead", "cut", "off", "cut", 0, mode, ["new-note"]));
            Assert.Equal("AMP5810", refused.DiagnosticCode);
            Assert.Contains("(AMP7135)", refused.Message, StringComparison.Ordinal);
            Assert.Throws<AmpleException>(() => VoiceRules.Of("lead", "continue", "note", "cut", 0, mode, ["duplicate"]));
        }
    }
}
