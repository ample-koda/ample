using System.Globalization;
using System.Numerics;
using System.Text.Json;
using Ample.Audio.Tracker;
using Ample.Language;
using Ample.Testing;
using Ample.Tracker;

namespace Ample.Core.Tests;

/// <summary>The one reader of a tracker block, against the corpus the browser twin has too (web/lib/test/tracker-settings.test.mjs).</summary>
public sealed class TrackerSettingsTests
{
    private static readonly JsonElement Corpus = JsonDocument.Parse(File.ReadAllText(Path.Combine(RepoRoot.Folder, "spec-tests", "tracker-block", "settings.json"))).RootElement;

    public static TheoryData<string> Names => new(Corpus.GetProperty("cases").EnumerateArray().Select(c => c.GetProperty("name").GetString()!));

    [Theory]
    [Trait("Tracker", "F-05")]
    [MemberData(nameof(Names))]
    public void The_corpus(string name)
    {
        CultureInfo before = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");   // a decimal comma, and an i without its dot
            Check(Corpus.GetProperty("cases").EnumerateArray().Single(c => c.GetProperty("name").GetString() == name));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    private static void Check(JsonElement c)
    {
        BlockNode block = TrackerSongs.Block([.. c.GetProperty("params").EnumerateObject().Select(p => (p.Name, p.Value.GetString()!))]);
        if (c.TryGetProperty("notes", out JsonElement notes) && notes.GetBoolean()) block.Froms.Add(new FromLine("clip", "notes", "notes", 0, "clip", "notes", "notes"));
        if (c.TryGetProperty("sections", out JsonElement sections)) block.Sections.AddRange(sections.EnumerateArray().Select(Section));
        long tempo = c.TryGetProperty("tempoMilli", out JsonElement t) ? t.GetInt64() : 125_000;
        double beats = c.TryGetProperty("beats", out JsonElement b) ? b.GetDouble() : 4;
        long frames = c.TryGetProperty("frames", out JsonElement f) ? f.GetInt64() : 0;
        TrackerLoaded loaded = TrackerSongs.Load(c.GetProperty("module").GetString()!);
        TrackerSettingsResult read = TrackerSongs.Settings(loaded, block, frames, TrackerSongs.ClockOf(tempo, beats));
        JsonElement expect = c.GetProperty("expect");
        if (!expect.TryGetProperty("problems", out _)) Assert.Empty(read.Problems);
        foreach (JsonProperty e in expect.EnumerateObject()) Assert.Equal(Tight(e.Value.ToString()), Tight(Value(read, e.Name)));
    }

    private static string Tight(string text) => text.Replace(" ", string.Empty, StringComparison.Ordinal);

    private static string Control(TrackerControlValue v)
    {
        string what = v.What switch { TrackerControl.Gain => "gain", TrackerControl.Pan => "pan", TrackerControl.Pitch => "pitch", _ => "cutoff" };
        return FormattableString.Invariant($"[{v.Channel},\"{what}\",{v.Value},{(v.Text is null ? "null" : $"\"{v.Text}\"")}]");
    }

    private static SectionNode Section(JsonElement s)
    {
        SectionNode section = new() { Kind = s.GetProperty("kind").GetString()!, Label = s.GetProperty("label").GetString() };
        section.Parameters.AddRange(s.GetProperty("params").EnumerateObject().Select(p => new Parameter(p.Name, p.Value.GetString()!, 0)));
        return section;
    }

    // the field as the corpus writes it (the text of its JSON)
    private static string Value(TrackerSettingsResult r, string name)
    {
        static string List(object value) => JsonSerializer.Serialize(value, JsonSerializerOptions.Default);
        TrackerPlayOptions o = r.Options;
        return name switch
        {
            "sequence" => List(o.Sequence),
            "start" => List(new[] { o.StartOrder, o.StartRow }),
            "end" => List(new[] { o.EndOrder, o.EndRow }),
            "repeats" => List(o.Repeats),
            "maxFrames" => List(o.MaxFrames),
            "tail" => o.Tail == TrackerTail.Cut ? "cut" : "ring",
            "tailSeconds" => List(o.TailSeconds),
            "profile" => o.Profile,
            "interpolation" => List((int)o.Interpolation),
            "ramping" => List((int)o.Ramping),
            "ticks" => List((int)o.Ticks),
            "separation" => List(o.StereoSeparation),
            "seed" => o.Seed.ToString(CultureInfo.InvariantCulture),
            "tempoFactor" => TrackerSongs.Show(o.TempoFactor),
            "pitchFactor" => TrackerSongs.Show(o.PitchFactor),
            "patterns" => o.PlayPatterns.ToString(CultureInfo.InvariantCulture),
            "silent" => List(TrackerSongs.Numbers(o.SilentInstruments)),
            "muted" => List(TrackerSongs.Numbers(o.MutedChannels)),
            "solo" => List(TrackerSongs.Numbers(o.SoloChannels)),
            "lanes" => List(o.LaneOfChannel),
            "insLanes" => List(o.LaneOfInstrument),
            "gain" => List(r.Gain),
            "gainCurve" => (r.GainText is not null).ToString(CultureInfo.InvariantCulture),
            "placement" => r.Placement == TrackerPlacement.Restart ? "restart" : "continue",
            "firstTempo" => r.FirstTempo,
            "instrument" => List(r.Instrument),
            "controls" => "[" + string.Join(',', r.Controls.Select(Control)) + "]",
            "plugins" => List(r.Plugins.Select(p => p.Slot)),
            "mono" => r.Mono.ToString(CultureInfo.InvariantCulture),
            "silentWhenMissing" => r.SilentWhenMissing.ToString(CultureInfo.InvariantCulture),
            "pluginsOn" => r.PluginsOn.ToString(CultureInfo.InvariantCulture),
            "problems" => List(r.Problems.Select(p => new[] { p.Code, p.Parameter })),
            "warnings" => List(r.Warnings.Select(p => p.Code)),
            _ => throw new InvalidOperationException($"the corpus has a field this test does not know: {name}"),
        };
    }

    [Fact]
    [Trait("Tracker", "F-03")]
    public void A_tempo_out_of_reach_names_the_range()
    {
        TrackerSettingsResult read = TrackerSongs.Settings(TrackerSongs.Load("two"), TrackerSongs.Block(("tempo", "20")));
        Ample.Core.Abstractions.AmpleException error = Assert.Throws<Ample.Core.Abstractions.AmpleException>(read.ThrowIfWrong);
        Assert.Equal("AMP5813", error.DiagnosticCode);
        Assert.Contains("31.25 to 500 bpm", error.Message, StringComparison.Ordinal);
        Assert.Contains("125 bpm", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "F-06")]
    public void A_problem_of_the_lists_stops_a_render_with_its_code_in_the_sentence()
    {
        TrackerSettingsResult read = TrackerSongs.Settings(TrackerSongs.Load("subs"), TrackerSongs.Block(("subsong", "7")));
        Ample.Core.Abstractions.AmpleException error = Assert.Throws<Ample.Core.Abstractions.AmpleException>(read.ThrowIfWrong);
        Assert.Equal("AMP5810", error.DiagnosticCode);
        Assert.Contains("(AMP7106)", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Tracker", "F-04")]
    public void A_tempo_change_keeps_its_ratio()
    {
        TrackerLoaded turns = TrackerSongs.Load("turns");
        TrackerPlayOptions options = TrackerSongs.Settings(turns, TrackerSongs.Block(("tempo", "song")), clock: TrackerSongs.ClockOf(250_000, 4)).Options;
        TrackerPlan plan = TrackerPlayer.Prepare(turns.Module, options, TrackerLimits.Default, CancellationToken.None);
        IReadOnlyList<TrackerRowTime> rows = TrackerTimeline.Rows(plan, CancellationToken.None);
        Assert.Equal(2_646, rows[1].Frame - rows[0].Frame);
        Assert.Equal(2_205, rows[9].Frame - rows[8].Frame);
        Assert.Equal((8 * 2_646) + (8 * 2_205), plan.SongFrames);
    }

    [Fact]
    [Trait("Tracker", "L-02")]
    public void Every_default_written_out_is_the_same_music()
    {
        TemplateSpec template = SpecOf().Templates["tracker"];
        TrackerLoaded tiny = TrackerSongs.Load("tiny");
        string plain = TrackerSongs.Settings(tiny, TrackerSongs.Block()).Options.Identity;
        foreach ((string name, string? value) in template.Parameters)
        {
            if (name is "file" or "source" or "samples") continue;
            TrackerSettingsResult read = TrackerSongs.Settings(tiny, TrackerSongs.Block((name, value ?? string.Empty)));
            Assert.True(read.Problems.Count == 0 && read.Warnings.Count == 0, name);
            Assert.True(plain == read.Options.Identity, name);
            Assert.True(read is { Gain: 0, GainText: null, Controls.Count: 0, Mono: false, Instrument: 1 }, name);
        }
    }

    [Theory]
    [Trait("Tracker", "F-08")]
    [InlineData("interpolation")]
    [InlineData("ramping")]
    [InlineData("ticks")]
    [InlineData("profile")]
    public void Every_word_of_a_choice_reaches_the_core(string parameter)
    {
        TrackerLoaded tiny = TrackerSongs.Load("tiny");
        IReadOnlyList<string> words = SpecOf().Templates["tracker"].ParameterSpecs[parameter].Options!;
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (string word in words)
        {
            TrackerPlayOptions o = TrackerSongs.Settings(tiny, TrackerSongs.Block((parameter, word))).Options;
            seen.Add(parameter switch { "interpolation" => o.Interpolation.ToString(), "ramping" => o.Ramping.ToString(), "ticks" => o.Ticks.ToString(), _ => o.Profile });
        }

        Assert.Equal(words.Count, seen.Count);   // a word the reader does not know gives the first choice, twice
    }

    [Fact]
    [Trait("Tracker", "F-14")]
    public void Ticks_of_OpenMPT_say_how_far_they_run_ahead_and_the_modern_tempo_does_not()
    {
        TrackerLoaded two = TrackerSongs.Load("two");
        BlockNode block = TrackerSongs.Block(("ticks", "openmpt"), ("tempo", "song"));
        TrackerRoutingProblem said = Assert.Single(TrackerSongs.Settings(two, block, clock: TrackerSongs.ClockOf(137_000, 4)).Warnings);
        Assert.Equal(("AMP7117", "ticks"), (said.Code, said.Parameter));
        Assert.Contains("0.09 % ahead", said.Message, StringComparison.Ordinal);   // 804 frames of 804.74 a tick
        TrackerLoaded modern = two with { Module = two.Module with { Profile = two.Module.Profile with { Tempo = TempoMode.Modern } } };
        Assert.Empty(TrackerSongs.Settings(modern, block, clock: TrackerSongs.ClockOf(137_000, 4)).Warnings);
        // unset is the identity of before there was a choice, so every take stays
        Assert.DoesNotContain("ticks", TrackerSongs.Settings(two, TrackerSongs.Block()).Options.Identity, StringComparison.Ordinal);
        Assert.Contains("; ticks 1; ", TrackerSongs.Settings(two, block).Options.Identity, StringComparison.Ordinal);
    }

    [Fact]
    public void A_fraction_over_the_bound_is_the_nearest_one_inside_it()
    {
        Assert.Equal(new Rational(1, 3), TrackerTempo.Fit(5_000_000_000, 15_000_000_000));
        // pi with twelve decimals: the steps of its continued fraction are 3, 22/7, 333/106, 355/113, ...
        Rational pi = TrackerTempo.Fit(3_141_592_653_590, 1_000_000_000_000);
        Assert.InRange(Math.Abs(pi.Value - 3.14159265359), 0, 1e-12);
        Rational small = TrackerTempo.Fit(1, BigInteger.Pow(10, 12));
        Assert.Equal(Rational.One, small);   // nothing inside the bound is near it; the range check has refused it before
    }

    [Fact]
    [Trait("Tracker", "N-10")]
    public void The_controls_give_the_core_factors_places_and_cents()
    {
        TrackerControlValue[] values =
        [
            new(0, TrackerControl.Pitch, null, 1_250, -2_400, 2_400),
            new(1, TrackerControl.Gain, "auto(1: 0, 2: -20)", 0, -6_000, 1_200),
            new(1, TrackerControl.Pan, null, -5_000, -10_000, 10_000),
            new(2, TrackerControl.Pitch, null, 1_250, -240_000, 240_000),
            new(9, TrackerControl.Gain, null, 100, -6_000, 1_200),        // a channel the module does not have
        ];
        TrackerControls controls = new(values, 4, TrackerSongs.Clock);
        float[] got = new float[3];
        controls.Fill(0, TrackerControl.Pitch, 0, got);
        Assert.Equal([1_250f, 1_250f, 1_250f], got);
        controls.Fill(2, TrackerControl.Pitch, 0, got);
        Assert.Equal(12.5f, got[0]);
        controls.Fill(1, TrackerControl.Pan, 500, got);
        Assert.Equal(-0.5f, got[2]);
        controls.Fill(1, TrackerControl.Gain, 0, got);
        Assert.Equal(1f, got[0]);
        controls.Fill(1, TrackerControl.Gain, TrackerSongs.Bar, got);
        Assert.Equal(0.1f, got[0]);
        controls.Offset = TrackerSongs.Bar;   // a second placement that starts the module again
        controls.Fill(1, TrackerControl.Gain, 0, got);
        Assert.Equal(0.1f, got[0]);
        Assert.False(controls.Has(9, TrackerControl.Gain));
        Assert.False(controls.Has(2, TrackerControl.Gain));
        Assert.True(controls.Has(0, TrackerControl.Pitch));
    }

    private static SpecData SpecOf()
    {
        string spec = Path.Combine(RepoRoot.Folder, "spec");
        return SpecData.FromFiles(Directory.GetFiles(spec, "*.json", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(spec, f).Replace('\\', '/'), File.ReadAllText));
    }
}
