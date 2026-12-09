using System.Text.Json.Nodes;
using Ample.Audio.Engine;

namespace Ample.Audio.Tests;

/// <summary>External review 5, finding 9: a tied piece goes on with the piece of its own channel.</summary>
public sealed class SamplerTieChannelTests
{
    [Fact]
    public void A_tied_piece_goes_on_with_the_piece_of_its_own_channel_when_two_channels_play_one_pitch()
    {
        List<JsonObject> notes =
        [
            new() { ["pitch"] = 60, ["channel"] = 0 },
            new() { ["pitch"] = 60, ["channel"] = 1 },
            new() { ["pitch"] = 60, ["channel"] = 0, ["tie"] = true },
            new() { ["pitch"] = 60, ["channel"] = 1, ["tie"] = true },
        ];
        List<(long Start, long End)> spans = [(1000, 2000), (1000, 2000), (2000, 3000), (2000, 3000)];
        Assert.Equal([0, 1, 0, 1], OneShotSamplerRenderer.TieHeads(notes, spans));
    }

    [Fact]
    public void A_tied_piece_without_channels_still_goes_on_with_the_note_of_its_pitch()
    {
        List<JsonObject> notes = [new() { ["pitch"] = 60 }, new() { ["pitch"] = 62 }, new() { ["pitch"] = 60, ["tie"] = true }];
        List<(long Start, long End)> spans = [(1000, 2000), (1000, 2000), (2000, 3000)];
        Assert.Equal([0, 1, 0], OneShotSamplerRenderer.TieHeads(notes, spans));
    }
}
