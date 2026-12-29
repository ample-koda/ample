using System.IO;
using Ample.Docs;
using Ample.Language;
using Ample.Serendipity.Playback;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>M and S of the Playlist while the song plays: the input of a line in the live mixer goes silent and comes back, without a build.</summary>
public sealed class SilentLinesTests
{
    private const int Rate = 44100;
    private static readonly SpecData Spec = SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private const string Song = """
        composition "s" { ample 4  tempo 120  master-seed 1 }

        import-audio one at 1 for 4 {
          file a.wav
        }

        import-audio two at 1 for 4 {
          file b.wav
        }

        import-audio three at 1 for 4 {
          file c.wav
        }

        mixer sum {
          from one.audio -> audio1
          from two.audio -> audio2
          from three.audio -> audio3
        }

        master out {
          from sum.audio -> audio
        }
        """;

    private static FuseChainVoice Steady(short value)
    {
        byte[] bytes = new byte[Rate * 4];
        for (int i = 0; i < bytes.Length; i += 2) BitConverter.TryWriteBytes(bytes.AsSpan(i), value);
        return new FuseChainVoice(new TakeStream(new RawSourceWaveStream(new MemoryStream(bytes), new WaveFormat(Rate, 16, 2)), Rate, 2) { FedByBranch = true }, []);
    }

    private static BlockNode Block(string type, params (string Name, string Value)[] values)
    {
        BlockNode node = new() { Type = type, Name = "sum" };
        foreach ((string name, string value) in values) node.Parameters.Add(new Parameter(name, value, 0));
        return node;
    }

    private static Dictionary<string, FuseChainVoice> Inputs() => new() { ["in1"] = Steady(1000), ["in2"] = Steady(300) };

    // the first and the last sample of the left side of a pull
    private static (int First, int Last) Pull(IFuseInput input)
    {
        int[] into = new int[1024];
        bool was = FuseWorkers.BeginWait();
        try
        {
            Assert.Equal(512, input.Pull(into, 512));
        }
        finally
        {
            FuseWorkers.EndWait(was);
        }

        return (into[0], into[1022]);
    }

    [Fact]
    public void A_line_that_goes_silent_fades_in_one_pull_and_comes_back()
    {
        SilentPorts silent = new();
        MixSource mix = new(Block("mixer", ("gains", "0 0")), Inputs(), silent: silent);
        Assert.Equal((1300, 1300), Pull(mix));
        silent.Now = 1u;   // input 1
        (int first, int last) = Pull(mix);
        Assert.InRange(first, 1290, 1300);   // no click
        Assert.Equal(300, last);
        Assert.Equal((300, 300), Pull(mix));
        silent.Now = SilentSet.None;
        (first, last) = Pull(mix);
        Assert.InRange(first, 300, 310);
        Assert.Equal(1300, last);
        Assert.Equal((1300, 1300), Pull(mix));
    }

    [Fact]
    public void A_mixer_that_is_made_later_has_the_marks_from_its_first_sample()
    {
        SilentPorts silent = new() { Now = 2u };
        Assert.Equal((1000, 1000), Pull(new MixSource(Block("mixer", ("gains", "0 0")), Inputs(), silent: silent)));
    }

    [Fact]
    public void A_line_into_a_send_is_silent_in_both_outputs()
    {
        foreach (bool output in new[] { true, false })
        {
            SilentPorts silent = new();
            SendSource send = new(Block("send", ("levels", "0 0")), Inputs(), output, silent: silent);
            (_, int both) = Pull(send);
            silent.Now = 1u;
            Pull(send);
            (int first, int last) = Pull(send);
            Assert.Equal(first, last);
            Assert.InRange(both, 1290, 1300);
            Assert.InRange(last, 298, 300);
        }
    }

    [Fact]
    public void The_marks_say_which_inputs_are_silent()
    {
        AmpleDocument doc = Parser.Parse(Song, Spec);
        PlaylistLayout layout = PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines));
        string Line(string block) => layout.Lines.First(l => l.Blocks.Contains(block)).Id;
        SilentSet Ports(string[] muted, string[] solo) => SilentLines.PortsOf(doc, layout, muted.Select(Line).ToHashSet(), solo.Select(Line).ToHashSet()).GetValueOrDefault("sum") ?? SilentSet.None;
        Assert.Equal(SilentSet.None, Ports([], []));
        Assert.Equal<SilentSet>(0b010u, Ports(["two"], []));
        Assert.Equal<SilentSet>(0b101u, Ports([], ["two"]));
        Assert.Equal<SilentSet>(0b100u, Ports([], ["one", "two"]));
        Assert.Equal<SilentSet>(0b111u, Ports(["two"], ["two"]));
    }

    [Fact]
    public void A_set_of_silent_inputs_holds_up_to_512_and_is_equal_by_value()
    {
        SilentSet set = SilentSet.None.With(1).With(33).With(500).With(512);
        int[] silent = [1, 33, 500, 512], heard = [0, 2, 32, 34, 64, 65, 499, 501, 511, 513, -1, 100000];
        Assert.All(silent, p => Assert.True(set.Has(p), "port " + p));
        Assert.All(heard, p => Assert.False(set.Has(p), "port " + p));
        Assert.Equal([1, 33, 500, 512], set.Ports().ToArray());
        Assert.Equal(set, SilentSet.None.With(512).With(500).With(33).With(1));
        Assert.Equal(set.GetHashCode(), SilentSet.None.With(512).With(500).With(33).With(1).GetHashCode());
        Assert.NotEqual(set, SilentSet.None.With(33).With(500));
        Assert.Same(set, set.With(33));   // it is silent already: the same set
        Assert.Same(set, set.With(513));   // no such input
        Assert.True(SilentSet.None.IsEmpty);
        Assert.Equal<SilentSet>(0b101u, SilentSet.None.With(1).With(3));   // a mask of 32 bits is the first 32 inputs
        Assert.Same(SilentSet.None, (SilentSet)0u);
    }

    [Fact]
    public void The_marks_say_which_inputs_beyond_the_32nd_are_silent()
    {
        const int Count = 500;
        string song = "composition \"s\" { ample 4  tempo 120  master-seed 1 }\n\n"
            + string.Concat(Enumerable.Range(1, Count).Select(i => $"import-audio l{i} at 1 for 4 {{\n  file a.wav\n}}\n\n"))
            + "mixer sum {\n" + string.Concat(Enumerable.Range(1, Count).Select(i => $"  from l{i}.audio -> audio{i}\n")) + "}\n\nmaster out {\n  from sum.audio -> audio\n}\n";
        AmpleDocument doc = Parser.Parse(song, Spec);
        PlaylistLayout layout = PlaylistModel.Derive(doc, Spec, [], PlaylistViewLines.Read(doc.Lines));
        string Line(string block) => layout.Lines.First(l => l.Blocks.Contains(block)).Id;
        SilentSet Ports(string[] muted, string[] solo) => SilentLines.PortsOf(doc, layout, muted.Select(Line).ToHashSet(), solo.Select(Line).ToHashSet()).GetValueOrDefault("sum") ?? SilentSet.None;
        Assert.Equal([33, 500], Ports(["l33", "l500"], []).Ports().ToArray());
        SilentSet heard = Ports([], ["l33", "l500"]);
        Assert.Equal(Count - 2, heard.Ports().Count());
        Assert.False(heard.Has(33) || heard.Has(500));
        Assert.True(heard.Has(32) && heard.Has(34) && heard.Has(499));
        Assert.Equal([500], Ports(["l500"], ["l33", "l500"]).Ports().Intersect([500]).ToArray());   // a mute wins over a solo
        Assert.Equal(Ports(["l33"], []), Ports(["l33"], []));
    }

    [Fact]
    public void A_mixer_of_a_hundred_inputs_hears_a_mark_on_the_hundredth_and_the_seventieth()
    {
        const int Count = 100;
        Dictionary<string, FuseChainVoice> inputs = Enumerable.Range(1, Count).ToDictionary(k => "in" + k, _ => Steady(1));
        BlockNode mixer = Block("mixer", ("inputs", "100"), ("mutes", "\"" + string.Join(' ', Enumerable.Range(1, Count).Select(k => k == 50 ? "on" : "off")) + "\""));
        SilentPorts silent = new();
        MixSource mix = new(mixer, inputs, silent: silent);
        Assert.Equal((99, 99), Pull(mix));   // every input gives 1, input 50 is muted
        silent.Now = SilentSet.None.With(70).With(100);
        (int first, int last) = Pull(mix);
        Assert.InRange(first, 97, 99);   // the two go down in a ramp over the pull
        Assert.Equal(97, last);
        Assert.Equal((97, 97), Pull(mix));
        silent.Now = SilentSet.None;
        Assert.Equal(99, Pull(mix).Last);
    }

    [Fact]
    public void The_marks_of_a_song_leave_another_song_alone_and_go_when_they_are_taken_away()
    {
        SilentLines lines = new();
        SilentPorts mine = lines.At("a.amplet", "sum"), other = lines.At("b.amplet", "sum");
        lines.Set("a.amplet", new Dictionary<string, SilentSet> { ["sum"] = 5u });
        Assert.Equal<SilentSet>(5u, mine.Now);
        Assert.Equal(SilentSet.None, other.Now);
        Assert.Same(mine, lines.At("a.amplet", "sum"));
        lines.Set("a.amplet", new Dictionary<string, SilentSet>());
        Assert.Equal(SilentSet.None, mine.Now);
    }

    [Fact]
    public void The_playlist_says_that_a_mark_changed_by_hand_or_with_the_song()
    {
        List<bool> said = [];
        WpfThread.Run(() =>
        {
            AmpleDocument doc = Parser.Parse(Song, Spec);
            PlaylistView view = new();
            view.MarksChanged += said.Add;
            view.Show(doc, Spec, []);
            view.Derive();
            view.ToggleSolo(view.Layout.Lines[0].Id);
            view.Show(doc, Spec, []);   // the song was read again
            view.ClearPreview();
            view.ClearPreview();
            view.Show(doc, Spec, []);
        });
        Assert.Equal([true, false, true], said);
    }
}
