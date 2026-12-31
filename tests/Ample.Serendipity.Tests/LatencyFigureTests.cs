using System.Text.Json;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>M25, UX part 6: each latency figure says whether it is set, estimated or measured, and no number passes for another.</summary>
public sealed class LatencyFigureTests
{
    private static IReadOnlyList<LatencyFigure> Figures(double measured, double? keys = 5, double? pads = null) =>
        LatencyFigure.Of(new OutputLatencyReport(OutputShare.Shared, 3, 3, 6, measured, 0, 0), keys, pads);

    private static (string Label, string Value, string How)[] Rows(IReadOnlyList<LatencyFigure> figures) => [.. figures.Select(f => (f.Label, f.Value, f.How))];

    // the queue of 6 is not shown as an output latency, and the total says what is missing: a buffer of 3 and effects of 5
    [Fact]
    public void Before_the_device_gave_a_figure_the_total_says_that_it_is_missing() => Assert.Equal(
        [
            ("Buffer", "3.0 ms", "set"), ("Effects on the keys", "5.0 ms", "estimated"), ("Output", "-", "not measured"),
            ("Total", "over 8 ms", "estimated, without the output"),
        ],
        Rows(Figures(0)));

    [Fact]
    public void A_measured_output_is_in_the_total_which_stays_an_estimate() => Assert.Equal(
        [("Buffer", "3.0 ms", "set"), ("Effects on the keys", "5.0 ms", "estimated"), ("Output", "7.5 ms", "measured"), ("Total", "15.5 ms", "estimated")],
        Rows(Figures(7.5)));

    [Theory]
    [InlineData(5, 10, "given by the device (asked: 5 ms)", "given")]
    [InlineData(0, 3, "given by the device (asked: the smallest)", "given")]
    [InlineData(10, 10, "set", "set")]
    public void What_was_asked_and_what_the_device_gave_are_told_apart(double asked, double given, string how, string word)
    {
        LatencyFigure buffer = LatencyFigure.Of(new OutputLatencyReport(OutputShare.Shared, asked, given, 6, 0, 0, 0), null, null)[0];
        Assert.Equal((how, word), (buffer.How, buffer.Word));
    }

    [Fact]
    public void One_word_says_how_a_number_is_known_and_no_number_has_none()
    {
        Assert.Equal(["set", "estimated", "measured", "estimated"], Figures(7.5).Select(f => f.Word));
        Assert.All(LatencyFigure.Of(null, null, null), f => Assert.Equal(string.Empty, f.Word));
    }

    [Fact]
    public void The_pads_have_their_own_effects_and_total() =>
        Assert.Equal(["Buffer", "Effects on the keys", "Effects on the pads", "Output", "Total, keys", "Total, pads"], Figures(0, 5, 1).Select(f => f.Label));

    [Fact]
    public void Nothing_is_claimed_while_nothing_is_played_live() =>
        Assert.All(LatencyFigure.Of(null, null, null), f => Assert.Equal(("-", true), (f.Value, f.How is "not measured" or "not known yet")));

    private static readonly Ample.Plugins.Standard.PluginLiveCount[] Plugins = [new("the-lead-of-somebody", 3, 1, 0, 0), new("bass", 4, 0, 64, 0)];

    [Fact]
    public void The_line_for_the_metrics_has_no_names_and_leaves_out_what_is_not_known()
    {
        const string device = "{0.0.0.00000000}.{speakers-of-somebody}";
        LoopbackNote note = new()
        {
            RoundTripMs = 21.4,
            SpreadMs = 0.3,
            DeviceId = device,
            Mode = "small",
            BufferMs = 3,
            Version = LoopbackNote.Newest,
            Share = OutputShare.Shared,
            QueueMs = 6,
            Rate = 48000,
        };
        JsonElement Line(OutputShare share) => JsonDocument.Parse(AudioMetrics.Line(
            new OpenOutput(1, device, 48000, true, false, false, new(share, 0, 3, 6, 0, 2, 1)), Figures(0), note, "small", DateTimeOffset.UnixEpoch, Plugins)).RootElement;
        JsonElement line = Line(OutputShare.Shared);
        Assert.DoesNotContain("somebody", line.GetRawText(), StringComparison.Ordinal);
        Assert.Equal(8, line.GetProperty("device").GetString()!.Length);
        JsonElement values = line.GetProperty("values"), kinds = line.GetProperty("kinds");
        Assert.Equal((3.0, 5.0, 21.4, 2), (values.GetProperty("buffer_ms").GetDouble(), values.GetProperty("effects_keys_ms").GetDouble(),
            values.GetProperty("round_trip_ms").GetDouble(), values.GetProperty("dropouts").GetInt32()));
        Assert.Equal(("set", "estimated", "measured"), (kinds.GetProperty("buffer_ms").GetString(), kinds.GetProperty("effects_keys_ms").GetString(),
            kinds.GetProperty("round_trip_ms").GetString()));
        Assert.Equal((2, 7, 1, 64), (values.GetProperty("plugin_blocks").GetInt32(), values.GetProperty("plugin_underruns").GetInt32(),
            values.GetProperty("plugin_restarts").GetInt32(), values.GetProperty("plugin_missed_frames").GetInt32()));
        Assert.False(values.TryGetProperty("output_ms", out _));
        Assert.False(values.TryGetProperty("total_keys_ms", out _));   // a part is missing: no total for a comparison
        Assert.False(Line(OutputShare.Exclusive).GetProperty("values").TryGetProperty("round_trip_ms", out _));   // measured in another mode
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(-3)]
    [InlineData(5000)]
    public void A_round_trip_from_a_file_that_cannot_be_one_is_dropped(double ms)
    {
        PlaybackSettings settings = new() { LastLoopback = new LoopbackNote { RoundTripMs = ms } };
        settings.Normalize();
        Assert.Null(settings.LastLoopback);
    }
}
