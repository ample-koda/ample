using System.Text.Json.Nodes;
using Ample.Plugins.Glue;

namespace Ample.Plugins.Tests;

/// <summary>The sidechain of a VST3 plugin (PLA-19): the key goes to its second input, which is off as long as no key is connected.</summary>
[Collection("Glue (one plugin per process)")]
public sealed class GlueVst3KeyTests
{
    private static readonly float[] Sound = [0.1f, 0.2f, 0.3f, 0.4f], Key = [0.5f, 0.6f, 0.7f, 0.8f];
    private static readonly float[] KeyLeft = [0.5f, 0.7f], KeyRight = [0.6f, 0.8f];
    private static readonly int[] First = [0], Both = [0, 1];

    private static Vst3Backend Opened(bool keyed, params int[] widths)
    {
        nint factory = FakeVst3Plugin.Fresh();
        FakeVst3Plugin.InputWidths = widths;
        Vst3Backend glue = Vst3Backend.OpenFactory(factory);
        glue.Keyed = keyed;
        glue.Setup(44100, 64, 120);
        return glue;
    }

    [Fact]
    public void A_connected_key_is_the_second_input_of_the_plugin()
    {
        using Vst3Backend glue = Opened(true, 2, 2);
        glue.Process(2, [], Sound, Key, new float[4]);

        Assert.Equal([0, 1], FakeVst3Plugin.InputsOn);
        float[][][] heard = Assert.Single(FakeVst3Plugin.Heard);
        Assert.Equal([[0.1f, 0.3f], [0.2f, 0.4f]], heard[0]);
        Assert.Equal([[0.5f, 0.7f], [0.6f, 0.8f]], heard[1]);
    }

    [Fact]
    public void Without_a_key_the_second_input_stays_off()
    {
        using Vst3Backend glue = Opened(false, 2, 2);
        glue.Process(2, [], Sound, null, new float[4]);

        Assert.Equal([0], FakeVst3Plugin.InputsOn);
        Assert.Single(Assert.Single(FakeVst3Plugin.Heard));
    }

    [Fact]
    public void A_plugin_without_a_second_input_gets_its_sound_and_no_key()
    {
        using Vst3Backend glue = Opened(true, 2);
        glue.Process(2, [], Sound, Key, new float[4]);

        Assert.Equal([0], FakeVst3Plugin.InputsOn);
        Assert.Single(glue.Info.Buses, b => b.Direction == "in");
        Assert.Equal([[0.1f, 0.3f], [0.2f, 0.4f]], Assert.Single(Assert.Single(FakeVst3Plugin.Heard)));
    }

    // a mono input gets the left channel of the key, as a CLAP plugin does; a wider one repeats the two
    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public void An_input_of_another_width_gets_as_many_channels_as_it_has(int width)
    {
        using Vst3Backend glue = Opened(true, 2, width);
        glue.Process(2, [], Sound, Key, new float[4]);

        float[][] key = Assert.Single(FakeVst3Plugin.Heard)[1];
        Assert.Equal(width, key.Length);
        for (int c = 0; c < width; c++) Assert.Equal(c % 2 == 0 ? KeyLeft : KeyRight, key[c]);
    }

    [Fact]
    public void A_block_without_sound_on_the_key_gives_silence_and_not_the_key_of_before()
    {
        using Vst3Backend glue = Opened(true, 2, 2);
        glue.Process(2, [], Sound, Key, new float[4]);
        glue.Process(2, [], Sound, null, new float[4]);

        Assert.All(FakeVst3Plugin.Heard.Last()[1], channel => Assert.Equal([0f, 0f], channel));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_word_of_the_set_up_switches_the_input_on_and_the_answer_names_both_inputs(bool keyed)
    {
        nint factory = FakeVst3Plugin.Fresh();
        FakeVst3Plugin.InputWidths = [2, 2];
        using GlueOnPipes glue = new("vst3", () => Vst3Backend.OpenFactory(factory), keyed ? new JsonObject { ["keyed"] = true } : null);
        glue.Block([]);

        Assert.Equal(keyed ? Both : First, FakeVst3Plugin.InputsOn);
        Assert.Equal(["Input", "Sidechain"], glue.Ready["buses"]!.AsArray().Where(b => (string?)b!["direction"] == "in").Select(b => (string?)b!["name"]));
    }
}
