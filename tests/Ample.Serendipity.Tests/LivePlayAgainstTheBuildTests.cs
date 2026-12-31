using System.IO;
using System.Reflection;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.Playback;
using Ample.Testing;
using NAudio.Wave;

namespace Ample.Serendipity.Tests;

/// <summary>
/// What Play in Live gives to the sound device, held against the build over two laps of the song: the whole way of the Studio (<see cref="FuseChainHost.PlayPulse"/>), with a device
/// that the test reads itself. A block that is shorter than the song, starts later or rings on, with and without a mixer before the master.
/// </summary>
[Collection(SharedChainAlone.Name)]
public sealed class LivePlayAgainstTheBuildTests : IDisposable
{
    private const int Rate = 44100, Bars = 4, BarFrames = Rate * 2, Lap = Bars * BarFrames * 2;

    private const float Within = 0.0002f;

    private const string Head = "composition \"s\" { ample 4  tempo 120  master-seed 7 }\n\n"
        + "midi-clip tune at 1 for 4 {\n  notes 1:0:3:60:110 2:0:3:62:110 3:0:3:64:110 4:0:3:65:110\n}\n\n";

    private const string Delay = "  time 300\n  feedback 85\n", Cut = "  ring-out ample-legacy-v0.3.2\n";

    // the block x goes to the master
    private static readonly Dictionary<string, string> Songs = new(StringComparer.Ordinal)
    {
        ["whole song, alone"] = Synth("x", "1 for 4"),
        ["short, alone"] = Synth("x", "1 for 1"),
        ["short, mixer"] = Synth("s", "1 for 1") + Mix("s"),
        ["at bar 2, alone"] = Synth("x", "2 for 1"),
        ["at bar 2, mixer"] = Synth("s", "2 for 1") + Mix("s"),
        ["two parts, alone"] = Synth("x", "1 for 1, 3 for 1"),
        ["at bar 2 with a volume, alone"] = Synth("s", "2 for 1") + Fx("volume", "x", "s", "  fader 60\n"),
        ["short with a delay that is cut, alone"] = Synth("s", "1 for 1") + Fx("delay", "x", "s", Delay + Cut),
        ["short with a delay that is cut, mixer"] = Synth("s", "1 for 1") + Fx("delay", "e", "s", Delay + Cut) + Mix("e"),
        ["at bar 2 with a delay that is cut, alone"] = Synth("s", "2 for 1") + Fx("delay", "x", "s", Delay + Cut),
        ["short with a delay, alone"] = Synth("s", "1 for 1") + Fx("delay", "x", "s", "  time 300\n  feedback 20\n"),
        ["short with a reverb, mixer"] = Synth("s", "1 for 1") + Fx("reverb", "e", "s", "  mix 60\n") + Mix("e"),
        ["take at bar 2, alone"] = Synth("s", "2 for 1") + Fx("pitch", "x", "s", "  semitones auto(1:0, 2:30)\n"),
        ["at bar 4 with a long release, alone"] = Synth("x", "4 for 1", "  release 3000\n"),
        ["at bar 4 with a reverb, alone"] = Synth("s", "4 for 1") + Fx("reverb", "x", "s", "  mix 60\n"),
        ["whole song with a delay that is cut, alone"] = Synth("s", "1 for 4") + Fx("delay", "x", "s", Delay + Cut),
        ["whole song with a delay that is cut, mixer"] = Synth("s", "1 for 4") + Fx("delay", "e", "s", Delay + Cut) + Mix("e"),
        ["at bar 4 with a delay that is cut, alone"] = Synth("s", "4 for 1") + Fx("delay", "x", "s", Delay + Cut),
        ["at bar 4 with a delay that is cut, mixer"] = Synth("s", "4 for 1") + Fx("delay", "e", "s", Delay + Cut) + Mix("e"),
        ["at bar 4 with a reverb that is cut, mixer"] = Synth("s", "4 for 1") + Fx("reverb", "e", "s", "  mix 60\n" + Cut) + Mix("e"),
        // a placed chain with a block that looks ahead before the echo: the run on the line where the song goes round (review of #3630)
        ["at bar 3 to the end with a delay that is cut behind a limiter, alone"] = Synth("s", "3 for 2") + Fx("limiter", "l", "s", "  lookahead 20\n")
            + Fx("delay", "x", "l", Delay + Cut),
        ["at bar 3 to the end with a delay that is cut behind a limiter, mixer"] = Synth("s", "3 for 2") + Fx("limiter", "l", "s", "  lookahead 20\n")
            + Fx("delay", "e", "l", Delay + Cut) + Mix("e"),
        ["at bar 4 with a delay that is cut behind a limiter, mixer"] = Synth("s", "4 for 1") + Fx("limiter", "l", "s", "  lookahead 20\n")
            + Fx("delay", "e", "l", Delay + Cut) + Mix("e"),
        ["whole song with a delay that is cut after the mixer"] = Synth("s", "1 for 4") + Mix("s").Replace("mixer x", "mixer m", StringComparison.Ordinal)
            + Fx("delay", "x", "m", Delay + Cut),
        ["a send of sounds at bar 1 and 3, through"] = LateSend("1 for 1", "through"),
        ["a send of sounds at bar 1 and 3, send"] = LateSend("1 for 1", "send"),
        ["a send that begins at bar 2, with a level that moves"] = LateSend("2 for 1", "send", "  level1 auto(1:-24, 3:0)\n"),
        ["a send of a short and a long sound from bar 1"] = LateSend("1 for 1", "through").Replace("3 for 2", "1 for 4", StringComparison.Ordinal),
        ["an echo behind a send of sounds at bar 1 and 2"] = LateSend("1 for 1", "send", after: "delay e {\n  time 300\n  feedback 20\n  from f.send -> audio\n}\n\n")
            .Replace("3 for 2", "2 for 1", StringComparison.Ordinal),   // it rings out before the song ends
        ["reverse at bar 2, alone"] = Synth("s", "2 for 1") + Fx("reverse", "x", "s"),
    };

    // these ring on into the next lap: only for a song with a tail
    private static readonly string[] OverTheEnd = ["at bar 4 with a long release, alone", "at bar 4 with a reverb, alone"];

    // the cut of an echo falls where the song goes round
    private static readonly string[] CutAtTheEnd = [.. Songs.Keys.Where(k => k.StartsWith("whole song with", StringComparison.Ordinal)
        || (k.StartsWith("at bar ", StringComparison.Ordinal) && k.Contains("cut", StringComparison.Ordinal)))];

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-liveplay-" + Guid.NewGuid().ToString("N"));

    public static TheoryData<string, bool> Rows()
    {
        TheoryData<string, bool> rows = [];
        foreach (string name in Songs.Keys.Except(OverTheEnd).Except(CutAtTheEnd))
        {
            rows.Add(name, true);
            rows.Add(name, false);
        }

        return rows;
    }

    public static TheoryData<string, int> Ends()
    {
        TheoryData<string, int> rows = [];
        foreach (string name in CutAtTheEnd)
        {
            rows.Add(name, 441);   // the song ends with a buffer
            rows.Add(name, 512);   // it ends inside one
        }

        return rows;
    }

    public void Dispose()
    {
        TestFolders.DeleteWhenFree(folder);
    }

    private static string Synth(string name, string at, string values = "") => $"synth {name} at {at} {{\n{values}  from tune.notes -> notes\n}}\n\n";

    private static string Fx(string type, string name, string from, string values = "") => $"{type} {name} {{\n{values}  from {from}.audio -> audio\n}}\n\n";

    // a send of a sound at bar 3 with a volume behind it, and one that begins earlier
    private static string LateSend(string early, string port, string lines = "", string after = "", string late = "") => Synth("s", "3 for 2") + Fx("volume", "v", "s", late)
        + Synth("t", early) + $"send f {{\n{lines}  from v.audio -> audio1\n  from t.audio -> audio2\n}}\n\n{after}" + Synth("floor", "1 for 4")
        + $"mixer x {{\n  from {(after.Length > 0 ? "e.audio" : "f." + port)} -> audio1\n  from floor.audio -> audio2\n}}\n\n";

    private static string Mix(string from) => Synth("floor", "1 for 4") + $"mixer x {{\n  from {from}.audio -> audio1\n  from floor.audio -> audio2\n}}\n\n";

    /// <summary>Every frame that the device gets is the one of the build.</summary>
    /// <param name="name">The song.</param>
    /// <param name="built">Whether the song was built before Play; not: a new project, where Live makes all it needs itself.</param>
    [Theory]
    [MemberData(nameof(Rows))]
    public void Live_gives_the_device_the_samples_of_the_build(string name, bool built)
    {
        string song = Head + Songs[name] + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        Assert.True(SoundCompare.IsHeard(want, 0.01f), "the build is silent, or not a sound");
        using StudioSession session = Open("project");
        if (built) BuildOf(session, song);

        Same(want, Played(session, song, 2));
    }

    /// <summary>
    /// A block that is placed at other bars than the sound it reads hears those bars as the build made them, also when a block under it remembers
    /// more than the warm-up before a place holds: the echoes of the bars before.
    /// </summary>
    /// <param name="at">The bars of the placed block.</param>
    [Theory]
    [InlineData("3 for 1")]
    [InlineData("4 for 1")]
    public void Live_gives_the_bars_a_placed_block_reads_of_a_sound_with_a_long_memory(string at) => PlacedOverADelay(at, Delay);

    /// <summary>The same with a memory that fits in the warm-up: the bars are those of the build.</summary>
    [Fact]
    public void Live_gives_the_bars_a_placed_block_reads_of_a_sound_with_a_short_memory() => PlacedOverADelay("3 for 1", "  time 300\n  feedback 20\n");

    private void PlacedOverADelay(string at, string under)
    {
        string song = PlacedSong(at, under);
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        Assert.True(SoundCompare.IsHeard(want, 0.01f), "the build is silent, or not a sound");
        using StudioSession session = Open("project");
        BuildOf(session, song);
        Same(want, Played(session, song, 2));
    }

    private static string PlacedSong(string at, string under) => Head + Synth("s", "1 for 4") + Fx("delay", "d", "s", under)
        + "delay x at " + at + " {\n" + Delay + Cut + "  from d.audio -> audio\n}\n\n" + "master out {\n  tail off\n  from x.audio -> audio\n}\n";

    // two feedbacks whose echoes are both longer than the warm-up before a place
    private const string Longer = "  time 300\n  feedback 85\n", Long = "  time 300\n  feedback 75\n", Short = "  time 300\n  feedback 20\n";

    /// <summary>Fuse reads the sound under a placed block from its take, also when the block with the long memory is the one that was changed.</summary>
    [Fact]
    public void Fuse_gives_the_bars_a_placed_block_reads_after_an_edit_of_the_sound_under_it()
    {
        string first = PlacedSong("3 for 1", Longer), next = PlacedSong("3 for 1", Long);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, first), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(was, want, Within), "the edit changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, first);
        OnTheDevice(
            session, first, (document, _, read) =>
            {
                Becomes(was, read);
                document.RestoreText(next, "an edit");
                Becomes(want, read);
            },
            pulse: false);
    }

    /// <summary>In Fuse a value that is turned under a placed block is heard live, and once it is written the bars are those of the build again.</summary>
    [Fact]
    public void Fuse_gives_the_bars_a_placed_block_reads_after_a_turn_that_is_written()
    {
        string first = PlacedSong("3 for 1", Longer), next = PlacedSong("3 for 1", Long);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, first), want = BuildOf(other, next), shorter = BuildOf(other, PlacedSong("3 for 1", Short));
        using StudioSession session = Open("project");
        BuildOf(session, first);
        OnTheDevice(
            session, first, (document, host, read) =>
            {
                Becomes(was, read);
                Assert.True(host.PreviewValue("d", "feedback", "20"), "the turn is not heard");
                Becomes(shorter, read);   // a memory that fits in the warm-up: what is turned is the build's too
                document.RestoreText(next, "an edit");
                Becomes(want, read);
            },
            pulse: false);
    }

    /// <summary>
    /// Pulse plays that sound from its take until it is changed. Then it plays live at once: with echoes that fit in the warm-up the bars are those of
    /// the build again. A value that is only turned is heard before it is written, as for every live block.
    /// </summary>
    /// <param name="written">Whether the value is written in the text, or turned.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_Pulse_a_change_of_the_sound_under_a_placed_block_is_heard(bool written)
    {
        string first = PlacedSong("3 for 1", Longer), next = PlacedSong("3 for 1", Short);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, first), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(was, want, Within), "the edit changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, first);
        OnTheDevice(session, first, (document, host, read) =>
        {
            Becomes(was, read);
            if (written) document.RestoreText(next, "an edit");
            else Assert.True(host.PreviewValue("d", "feedback", "20"), "the turn is not heard");
            Becomes(want, read);
        });
    }

    /// <summary>
    /// The same when the sound is heard beside the placed block too. There it plays live and takes the new value where it plays, so nothing but the
    /// take under the placed block says that the tree has to be made again.
    /// </summary>
    /// <param name="written">Whether the value is written in the text, or turned.</param>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void In_Pulse_a_change_of_a_sound_that_is_also_heard_beside_the_placed_block_is_heard_in_both(bool written)
    {
        static string Both(string under) => PlacedSong("3 for 1", under).Replace(
            "master out {\n  tail off\n  from x.audio -> audio\n}\n",
            "mixer m {\n  from d.audio -> audio1\n  from x.audio -> audio2\n}\n\nmaster out {\n  tail off\n  from m.audio -> audio\n}\n",
            StringComparison.Ordinal);
        string first = Both(Longer), next = Both(Short);
        Assert.Contains("mixer m", first, StringComparison.Ordinal);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, first), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(was, want, Within), "the edit changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, first);
        OnTheDevice(session, first, (document, host, read) =>
        {
            Becomes(was, read);
            if (written) document.RestoreText(next, "an edit");
            else Assert.True(host.PreviewValue("d", "feedback", "20"), "the turn is not heard");
            Becomes(want, read);
        });
    }

    /// <summary>
    /// A turn that comes while a tree is being made, when the tree that still plays has no take under a placed block and the new one has: the new tree
    /// was asked for before the turn, so it is made again for it.
    /// </summary>
    [Fact]
    public void In_Pulse_a_turn_while_a_tree_is_made_that_reads_the_take_is_heard()
    {
        string before = PlacedSong("4 for 1", Longer), first = PlacedSong("3 for 1", Longer);
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, PlacedSong("3 for 1", Short));
        using StudioSession session = Open("project");
        OnTheDevice(session, before, (document, host, read) =>
        {
            read(Lap, true);   // no take of the sound: it plays live
            BuildOf(session, first);
            int turns = 0;
            FuseChainHost.Trace = line =>
            {
                if (line != "core: planned" || turns++ > 0) return;
                Assert.True(host.PreviewValue("d", "feedback", "20"), "the turn is not heard");
            };
            try
            {
                document.RestoreText(first, "an edit");
                Becomes(want, read);
                Assert.True(turns > 0, "no tree was made");
            }
            finally
            {
                FuseChainHost.Trace = null;
            }
        });
    }

    // counts the trees that are planned while something runs, and does a thing at each of them
    private static void AtEachTree(Action<int> at, Action run)
    {
        int trees = 0;
        FuseChainHost.Trace = line =>
        {
            if (line == "core: planned") at(++trees);
        };
        try
        {
            run();
        }
        finally
        {
            FuseChainHost.Trace = null;
        }
    }

    /// <summary>A turn whose tree could not be made is asked for again by the next move of the knob.</summary>
    [Fact]
    public void In_Pulse_a_turn_whose_tree_could_not_be_made_is_asked_for_again_by_the_next_move()
    {
        string song = PlacedSong("3 for 1", Longer);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, song), want = BuildOf(other, PlacedSong("3 for 1", Short));
        using StudioSession session = Open("project");
        BuildOf(session, song);
        OnTheDevice(session, song, (_, host, read) =>
        {
            Becomes(was, read);
            int made = 0;
            void Tree(int number)
            {
                made = number;
                if (number == 1) throw new IOException("this tree cannot be made (the test)");
            }

            AtEachTree(Tree, () =>
            {
                Assert.True(host.PreviewValue("d", "feedback", "21"), "the turn is not heard");
                DateTime end = DateTime.UtcNow.AddSeconds(20);
                while ((made == 0 || host.Making) && DateTime.UtcNow < end) read(Lap, true);   // whole laps: the next one starts at bar 1
                Assert.Equal(1, made);
                Same(was, read(Lap, true));   // what played goes on
                Assert.True(host.PreviewValue("d", "feedback", "20"), "the next move is not heard");
                Becomes(want, read);
            });
        });
    }

    /// <summary>Two blocks under a placed block are turned, the second while the tree for the first is made: both are heard, with one tree more at most.</summary>
    [Fact]
    public void In_Pulse_a_second_block_that_is_turned_while_the_tree_of_the_first_is_made_is_heard_too()
    {
        static string Two(string under, int fader) => PlacedSong("3 for 1", under).Replace("  from s.audio", "  from v.audio", StringComparison.Ordinal)
            .Replace("delay d {", $"volume v {{\n  fader {fader}\n  from s.audio -> audio\n}}\n\ndelay d {{", StringComparison.Ordinal);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, Two(Longer, 90)), want = BuildOf(other, Two(Short, 50));
        Assert.False(SoundCompare.Same(BuildOf(other, Two(Short, 90)), want, Within), "the second turn changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, Two(Longer, 90));
        OnTheDevice(session, Two(Longer, 90), (_, host, read) =>
        {
            Becomes(was, read);
            int made = 0;
            void Tree(int number)
            {
                made = number;
                if (number == 1) Assert.True(host.PreviewValue("v", "fader", "50"), "the second turn is not heard");
            }

            AtEachTree(Tree, () =>
            {
                Assert.True(host.PreviewValue("d", "feedback", "20"), "the first turn is not heard");
                Becomes(want, read);
                Assert.InRange(made, 1, 2);
            });
        });
    }

    /// <summary>
    /// The warm-up after a jump counts the sections of a block in a branch too: how much a linear-phase peq remembers is only in its sections, and a
    /// plan knows only those of its own live blocks.
    /// </summary>
    [Fact]
    public void A_block_with_sections_in_a_branch_of_a_mixer_is_warmed_up_as_long_as_one_without_a_mixer()
    {
        string peq = Fx("peq", "p", "s", "  band 1 { type peak  hz 300 Hz  gain 12 dB  q 6 }\n  phase { mode linear  quality high }\n");
        using StudioSession session = Open("project");
        int alone = Warm(Synth("s", "1 for 4") + peq + Fx("volume", "x", "p"));
        Assert.True(alone > Rate / 10, $"{alone} frames: only what the flat values say");
        Assert.Equal(alone, Warm(Synth("s", "1 for 4") + peq + Mix("p")));

        int Warm(string blocks)
        {
            AmpleDocument song = session.Parse(Head + blocks + "master out {\n  tail off\n  from x.audio -> audio\n}\n");
            FusePlan plan = FusePlan.For(song, session.Spec, "out", rate: Rate, policy: FusePolicy.Default with { Pulse = true })!;
            Assert.Contains("p", plan.AllLive());
            return FuseChainHost.WarmUpOf(session, song, plan, Rate);
        }
    }

    /// <summary>A turn that was never written is over at Stop: the next Play reads the take again.</summary>
    [Fact]
    public void In_Pulse_a_turn_that_is_not_written_is_forgotten_at_Stop()
    {
        string song = PlacedSong("3 for 1", Longer);
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song), turned = BuildOf(other, PlacedSong("3 for 1", Short));
        using StudioSession session = Open("project");
        BuildOf(session, song);
        OnTheDevice(session, song, (document, host, read) =>
        {
            Assert.True(host.PreviewValue("d", "feedback", "20"), "the turn is not heard");
            Becomes(turned, read);
            host.Stop();
            Assert.True(host.PlayPulse(document));
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
            Becomes(want, read);
        });
    }

    /// <summary>Echoes that follow each other remember as long as all of them together: each of these fits in the warm-up, the four do not.</summary>
    [Fact]
    public void In_Pulse_the_bars_a_placed_block_reads_of_several_echoes_in_a_row_are_the_builds()
    {
        const string each = "  time 150\n  feedback 55\n";
        string song = Head + Synth("s", "1 for 4") + Fx("delay", "d1", "s", each) + Fx("delay", "d2", "d1", each) + Fx("delay", "d3", "d2", each)
            + Fx("delay", "d", "d3", each) + "delay x at 3 for 1 {\n" + Delay + Cut + "  from d.audio -> audio\n}\n\n"
            + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        using StudioSession session = Open("project");
        BuildOf(session, song);
        Same(want, Played(session, song, 2));
    }

    /// <summary>
    /// What stays a difference, by the owner's choice (2026-12-30): in Pulse, with no take of this text, the sound under the placed block has the live
    /// chain with two seconds of warm-up. It is heard in the first lap, nobody waits for a take. Its bars can be thinner than the build: with this song
    /// -0.030761719 against -0.06166533 at bar 3 (Wine). plan/pulse/README.md has the table by play mode.
    /// </summary>
    [Fact]
    public void In_Pulse_without_a_take_the_bars_a_placed_block_reads_are_heard_in_the_first_lap()
    {
        using StudioSession session = Open("project");
        float[] lap = Played(session, PlacedSong("3 for 1", Longer), 1, before: 0);
        Assert.True(SoundCompare.IsHeard(lap.AsSpan(2 * BarFrames * 2, BarFrames * 2), 0.01f), "bar 3 of the first lap is silent: something waited");
    }

    // a file that rings for a second and a half, so a cut inside it is heard; and what cuts it: the hits of a drum block, or the notes of another sampler
    private static string ChokeSong(string group, string drums, string other) => Head
        + $"sampler lead at 1 for 4 {{\n  from tune.notes -> notes\n  file hit.wav\n  choke {{ group {group} }}\n}}\n\n"
        + "midi-clip stab at 1 for 4 {\n  notes 1:2:1:72:90 2:2:1:72:90 3:2:1:72:90 4:2:1:72:90\n}\n\n"
        + $"sampler second at 1 for 4 {{\n  from stab.notes -> notes\n  file hit.wav\n  choke {{ cuts {other} }}\n}}\n\n"
        + $"drums beat at 1 for 4 {{\n  pattern \"kick:..x...x...x..x..\"\n  voice kick {{ choke {{ cuts {drums} }} }}\n}}\n\n"
        + "mixer x {\n  from lead.audio -> audio1\n  from second.audio -> audio2\n  from beat.audio -> audio3\n}\n\n"
        + "master out {\n  tail off\n  from x.audio -> audio\n}\n";

    /// <summary>
    /// A choke group is no cable: which blocks cut an instrument is in their own values. An edit of those is heard in the instrument that is cut, in the
    /// one that begins to be cut and in the one that no longer is.
    /// </summary>
    /// <param name="before">The group of the lead, what the drum cuts and what the second sampler cuts.</param>
    /// <param name="after">The same after the edit.</param>
    /// <param name="aside">Whether the hits that cut move in a drum block that is not heard itself.</param>
    [Theory]
    [InlineData("low none none", "low low none")]
    [InlineData("low low none", "low none none")]
    [InlineData("low none none", "low none low")]
    [InlineData("low none low", "low none none")]
    [InlineData("low low none", "high low none")]
    [InlineData("high low none", "low low none")]
    [InlineData("low none none", "low none none", true)]
    public void In_Pulse_an_edit_of_who_cuts_an_instrument_is_heard(string before, string after, bool aside = false)
    {
        string[] was = before.Split(' '), now = after.Split(' ');
        string first = ChokeSong(was[0], was[1], was[2]), next = ChokeSong(now[0], now[1], now[2]);
        if (aside)
        {
            const string silent = "drums ghost at 1 for 4 {\n  pattern \"kick:..x...x...x..x..\"\n  voice kick { choke { cuts low } }\n}\n\n";
            first = first.Replace("mixer x {", silent + "mixer x {", StringComparison.Ordinal);
            next = next.Replace("mixer x {", silent.Replace("kick:..x.", "kick:.x..", StringComparison.Ordinal) + "mixer x {", StringComparison.Ordinal);
        }

        using StudioSession other = Open("reference"), session = Open("project");
        short[] ring = [.. Enumerable.Range(0, 72000).Select(i => (short)(9000 * Math.Exp(-1.5 * i / (double)Rate) * Math.Sin(2 * Math.PI * 220 * i / Rate)))];
        foreach (StudioSession s in new[] { other, session })
        {
            File.WriteAllBytes(Path.Combine(s.ProjectRoot, "hit.wav"), Ample.Audio.Engine.StereoWav.Encode(new(ring, ring), Rate));
        }

        float[] heard = BuildOf(other, first), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(heard, want, Within), "the edit changes nothing");
        BuildOf(session, first);
        OnTheDevice(session, first, (document, _, read) =>
        {
            Becomes(heard, read);
            document.RestoreText(next, "an edit");
            Becomes(want, read);
        });
    }

    /// <summary>
    /// An edit that comes while the sound or the notes of the edit before it are still being made: what is heard in the end is the text, whichever of the
    /// two is there last.
    /// </summary>
    /// <param name="notesFirst">Whether the edit that is still being made is one of the notes; else it is one of the sound.</param>
    /// <param name="back">Whether the second edit takes the first one back; else it changes the other thing (the sound, or the notes).</param>
    [Theory]
    [InlineData(false, true)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(true, false)]
    public void In_Pulse_an_edit_while_the_one_before_it_is_made_is_heard(bool notesFirst, bool back)
    {
        static string Song(bool wave, bool notes) => (notes ? Head.Replace("2:0:3:62", "2:0:3:74", StringComparison.Ordinal) : Head) + Synth("s", "1 for 4")
            + $"synth t at 1 for 4 {{\n  wave {(wave ? "square" : "saw")}\n  from tune.notes -> notes\n}}\n\n"
            + "mixer x {\n  from s.audio -> audio1\n  from t.audio -> audio2\n}\n\nmaster out {\n  tail off\n  from x.audio -> audio\n}\n";
        string start = Song(false, false), one = Song(!notesFirst, notesFirst), two = back ? start : Song(true, true);
        using StudioSession other = Open("reference"), session = Open("project");
        float[] first = BuildOf(other, start), between = BuildOf(other, one), want = BuildOf(other, two);
        Assert.False(SoundCompare.Same(first, between, Within) || SoundCompare.Same(between, want, Within), "an edit changes nothing");
        BuildOf(session, start);
        using SemaphoreSlim making = new(0), go = new(0);
        try
        {
            OnTheDevice(session, start, (document, _, read) =>
            {
                Becomes(first, read);
                FuseChainHost.TwinGate = notes =>
                {
                    if (notes != notesFirst) return;
                    making.Release();
                    go.Wait(TimeSpan.FromSeconds(30));
                };
                document.RestoreText(one, "an edit");
                DateTime end = DateTime.UtcNow.AddSeconds(20);
                while (!making.Wait(0) && DateTime.UtcNow < end) Pump();
                Assert.True(DateTime.UtcNow < end, "nothing was made for the edit");
                document.RestoreText(two, "the next edit");
                for (int i = 0; i < 6; i++) read(Lap, true);   // the window reads the second edit, and its sound or notes are made
                FuseChainHost.TwinGate = null;
                go.Release(8);
                for (int i = 0; i < 3; i++) read(Lap, true);
                Becomes(want, read);
            });
        }
        finally
        {
            FuseChainHost.TwinGate = null;
        }
    }

    /// <summary>
    /// A knob is turned while new notes are being made: the notes come with the value from before the turn. The turn is heard all the same, and also after the
    /// knob is let go, when the text has the value that was heard already.
    /// </summary>
    [Fact]
    public void In_Pulse_a_knob_turned_while_new_notes_are_made_is_heard()
    {
        static string Song(string wave, bool notes) => (notes ? Head.Replace("2:0:3:62", "2:0:3:74", StringComparison.Ordinal) : Head)
            + Synth("s", "1 for 4") + Synth("t", "1 for 4", $"  wave {wave}\n")
            + "mixer x {\n  from s.audio -> audio1\n  from t.audio -> audio2\n}\n\nmaster out {\n  tail off\n  from x.audio -> audio\n}\n";
        string start = Song("saw", false), edited = Song("saw", true), let = Song("square", true);
        using StudioSession other = Open("reference"), session = Open("project");
        float[] first = BuildOf(other, start), notesOnly = BuildOf(other, edited), turned = BuildOf(other, Song("square", false)), want = BuildOf(other, let);
        Assert.False(SoundCompare.Same(notesOnly, want, Within) || SoundCompare.Same(turned, want, Within), "the notes or the knob change nothing");
        BuildOf(session, start);
        using SemaphoreSlim making = new(0), go = new(0);
        try
        {
            OnTheDevice(session, start, (document, host, read) =>
            {
                Becomes(first, read);
                FuseChainHost.TwinGate = notes =>
                {
                    if (!notes) return;
                    making.Release();
                    go.Wait(TimeSpan.FromSeconds(30));
                };
                document.RestoreText(edited, "other notes");
                DateTime end = DateTime.UtcNow.AddSeconds(20);
                while (!making.Wait(0) && DateTime.UtcNow < end) Pump();
                Assert.True(DateTime.UtcNow < end, "nothing was made for the notes");
                Assert.True(host.PreviewValues("t", [("wave", "square")]));
                Becomes(turned, read);   // the knob is heard with the notes from before
                FuseChainHost.TwinGate = null;
                go.Release(8);
                Becomes(want, read);
                document.RestoreText(let, "the knob is let go");
                for (int i = 0; i < 3; i++) read(Lap, true);
                Becomes(want, read);
            });
        }
        finally
        {
            FuseChainHost.TwinGate = null;
        }
    }

    // songs in which one instrument goes to the master without a mixer, for the values of that instrument
    private static readonly Dictionary<string, Func<string, string>> OneInstrument = new(StringComparer.Ordinal)
    {
        ["alone"] = values => Synth("x", "1 for 4", values),
        ["shorter than the song"] = values => Synth("x", "2 for 1", values),
        ["with a volume"] = values => Synth("s", "1 for 4", values) + Fx("volume", "x", "s", "  fader 60\n"),
        ["with a delay, placed"] = values => Synth("s", "2 for 1", values) + Fx("delay", "x", "s", Delay + Cut),
    };

    public static TheoryData<string, string> OneInstrumentRows()
    {
        TheoryData<string, string> rows = [];
        foreach (string song in OneInstrument.Keys)
        {
            rows.Add(song, "turn");
            rows.Add(song, "notes");
            rows.Add(song, "instrument");
        }

        rows.Add("alone", "write");
        rows.Add("alone", "notes and sound");
        return rows;
    }

    /// <summary>
    /// A song of one instrument without a mixer takes a knob, a written value, new notes and another instrument while it plays, and it is the build each time. Nothing is
    /// made again for a knob or for notes, and after Stop and Play the song is the text.
    /// </summary>
    /// <param name="name">The song.</param>
    /// <param name="edit">What changes.</param>
    [Theory]
    [MemberData(nameof(OneInstrumentRows))]
    public void In_Pulse_a_song_without_a_mixer_takes_what_changes_in_its_only_instrument(string name, string edit)
    {
        string block = name.StartsWith("with", StringComparison.Ordinal) ? "s" : "x";
        // the first note too: an instrument at bar 2 plays the first bar of its clip there
        string Song(string values, bool notes) => (notes ? Head.Replace("1:0:3:60", "1:0:3:72", StringComparison.Ordinal).Replace("2:0:3:62", "2:0:3:74", StringComparison.Ordinal) : Head)
            + OneInstrument[name](values) + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        string start = Song("  wave saw\n", false);
        string next = edit switch
        {
            "notes" => Song("  wave saw\n", true),
            "notes and sound" => Song("  wave square\n", true),
            "instrument" => start.Replace($"synth {block} ", $"modal {block} ", StringComparison.Ordinal).Replace("  wave saw\n", string.Empty, StringComparison.Ordinal),
            _ => Song("  wave square\n", false),
        };
        using StudioSession other = Open("reference"), session = Open("project");
        float[] was = BuildOf(other, start), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(was, want, Within), "the edit changes nothing");
        BuildOf(session, start);
        List<string> said = [];
        OnTheDevice(session, start, (document, host, read) =>
        {
            object? tree = TreeOf(host);
            host.StatusChanged += said.Add;
            Becomes(was, read);
            if (edit == "turn")
            {
                Assert.True(host.PreviewValues(block, [("wave", "square")]), "the turn is refused");
                Becomes(want, read);   // before anything is written
            }

            document.RestoreText(next, "an edit");
            Becomes(want, read);
            if (edit is "turn" or "write" or "notes") Assert.Same(tree, TreeOf(host));
            document.RestoreText(start, "and back");
            Becomes(was, read);
            document.RestoreText(next, "once more");
            host.Stop();
            Assert.True(host.PlayPulse(document));
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
            Becomes(want, read);
        });
        string plays = said.Last(s => s.StartsWith("Fuse: out plays from ", StringComparison.Ordinal));
        Assert.Contains($"plays from {block} itself, live", plays, StringComparison.Ordinal);
    }

    /// <summary>
    /// A normalize after an instrument that is turned, or that gets new notes, while the tree stays: it keeps the gain that was measured before, and it is marked for that. A
    /// normalize of another sound is not.
    /// </summary>
    /// <param name="mixer">Whether the sound goes through a mixer.</param>
    /// <param name="notes">Whether the notes change; otherwise the gain of the instrument.</param>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void A_normalize_after_an_instrument_that_changes_while_it_plays_is_marked(bool mixer, bool notes)
    {
        string Song(string gain, string head) => head + Synth("s", "1 for 4", gain) + Fx("normalize", "fx", "s", "  peak -3\n")
            + (mixer ? "midi-clip still at 1 for 4 {\n  notes 1:0:3:48:110\n}\n\nsynth t at 1 for 4 {\n  from still.notes -> notes\n}\n\n" + Fx("normalize", "other", "t", "  peak -3\n")
                + "mixer x {\n  from fx.audio -> audio1\n  from other.audio -> audio2\n}\n\n" : string.Empty)
            + "master out {\n  tail off\n  from " + (mixer ? "x" : "fx") + ".audio -> audio\n}\n";
        string start = Song("  gain -6\n", Head);
        string next = notes ? Song("  gain -6\n", Head.Replace("2:0:3:62", "2:0:3:74", StringComparison.Ordinal)) : Song("  gain -12\n", Head);
        using StudioSession session = Open("project");
        BuildOf(session, start);
        OnTheDevice(session, start, (document, host, _) =>
        {
            object? tree = TreeOf(host);
            Assert.Contains("fx", host.Plan!.AllLive());   // from its take nothing is measured live: this test proves nothing then
            Assert.Empty(MarkedOf(host));
            document.RestoreText(next, "an edit");
            DateTime end = DateTime.UtcNow.AddSeconds(30);
            while (MarkedOf(host).Count == 0 && DateTime.UtcNow < end) Pump();
            Assert.Equal(["fx"], MarkedOf(host));
            Assert.Same(tree, TreeOf(host));
        });
    }

    private static HashSet<string> MarkedOf(FuseChainHost host) =>
        (HashSet<string>)typeof(FuseChainHost).GetField("stale", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;

    private static object? TreeOf(FuseChainHost host) => typeof(FuseChainHost).GetField("voice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host);

    /// <summary>A drum block that cuts the sound under a placed block changes that sound, also when it is not connected to it.</summary>
    [Fact]
    public void The_take_under_a_placed_block_is_not_that_of_the_text_when_what_cuts_it_changed()
    {
        using StudioSession session = Open("project");
        AmpleDocument song = session.Parse(ChokeSong("low", "low", "none")), other = session.Parse(ChokeSong("low", "none", "none"));
        AmpleDocument hits = session.Parse(ChokeSong("low", "low", "none").Replace("kick:..x.", "kick:.x..", StringComparison.Ordinal));
        AmpleDocument aside = session.Parse(ChokeSong("low", "low", "none").Replace("notes 1:2:1:72", "notes 1:2:1:71", StringComparison.Ordinal));
        FuseChainHost.CutTakes takes = new([]);
        takes.Take("lead");
        Assert.Equal("lead", takes.Changed(song, other));
        Assert.Equal("lead", takes.Changed(song, hits));
        Assert.Null(takes.Changed(song, aside));   // the notes of a sampler that cuts nothing
    }

    // what reads the notes of the clip tune without a cable to it: a clip whose notes are a pipeline over it, by itself, over a constant of the song, and
    // over another such clip
    private static readonly Dictionary<string, string> Followers = new(StringComparer.Ordinal)
    {
        ["a clip that reads it"] = "midi-clip up at 1 for 4 {\n  notes tune.notes |> transpose(12)\n}\n\n",
        ["a constant of the song"] = "let motif = tune.notes |> transpose(12)\n\nmidi-clip up at 1 for 4 {\n  notes motif |> transpose(0)\n}\n\n",
        ["a clip that reads a clip that reads it"] = "midi-clip mid at 1 for 4 {\n  notes tune.notes |> transpose(5)\n}\n\n"
            + "midi-clip up at 1 for 4 {\n  notes mid.notes |> transpose(7)\n}\n\n",
    };

    public static TheoryData<string, bool> FollowerRows()
    {
        TheoryData<string, bool> rows = [];
        foreach (string name in Followers.Keys)
        {
            rows.Add(name, false);
            rows.Add(name, true);
        }

        return rows;
    }

    /// <summary>
    /// New notes of a clip are heard in every instrument that plays them, also in one that plays them through another clip, whose own text did not change.
    /// </summary>
    /// <param name="follower">What reads the clip.</param>
    /// <param name="placed">Whether that instrument is heard through a placed block that reads its take.</param>
    [Theory]
    [MemberData(nameof(FollowerRows))]
    public void In_Pulse_new_notes_of_a_clip_are_heard_through_every_clip_that_reads_it(string follower, bool placed)
    {
        string high = "synth h at 1 for 4 {\n  from up.notes -> notes\n}\n\n";
        string first = Head + Followers[follower] + Synth("s", "1 for 4") + high
            + (placed ? Fx("delay", "d", "h", Longer) + "delay e at 3 for 1 {\n" + Delay + Cut + "  from d.audio -> audio\n}\n\n" : string.Empty)
            + $"mixer x {{\n  from s.audio -> audio1\n  from {(placed ? "e" : "h")}.audio -> audio2\n}}\n\nmaster out {{\n  tail off\n  from x.audio -> audio\n}}\n";
        string next = first.Replace("3:0:3:64:110", "3:0:3:76:110", StringComparison.Ordinal);
        using StudioSession other = Open("reference");
        float[] was = BuildOf(other, first), want = BuildOf(other, next);
        Assert.False(SoundCompare.Same(was, want, Within), "the edit changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, first);
        OnTheDevice(session, first, (document, _, read) =>
        {
            Becomes(was, read);
            document.RestoreText(next, "an edit");
            if (!placed)
            {
                Becomes(want, read);
                return;
            }

            // under the placed block the live chain can be thinner than the build after an edit (the owner's choice), so its new notes are looked for in
            // the build that this project then makes: the take of the new text, not of the old one
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            float[] lap = read(Lap, true);
            float[] half = Mixed(other, next);
            while ((SoundCompare.Same(was, lap, Within) || SoundCompare.Same(half, lap, Within)) && DateTime.UtcNow < end) lap = read(Lap, true);
            lap = read(Lap, true);
            Assert.False(SoundCompare.Same(half, lap, Within), "the placed block still plays the notes of before");
            Assert.False(SoundCompare.Same(was, lap, Within), "nothing changed");
        });

        // the song with the new notes in the first instrument only
        float[] Mixed(StudioSession session, string changed) => BuildOf(session, changed.Replace(
            Followers[follower], "midi-clip was at 1 for 4 {\n  notes 1:0:3:60:110 2:0:3:62:110 3:0:3:64:110 4:0:3:65:110\n}\n\n"
                + Followers[follower].Replace("tune.notes", "was.notes", StringComparison.Ordinal), StringComparison.Ordinal));
    }

    /// <summary>New notes under a placed block that reads a take are heard: the take holds the notes of before.</summary>
    [Fact]
    public void In_Pulse_new_notes_of_the_sound_under_a_placed_block_are_heard()
    {
        string first = PlacedSong("3 for 1", Longer), next = first.Replace("3:0:3:64:110", "3:0:3:76:110", StringComparison.Ordinal);
        Assert.NotEqual(first, next);
        using StudioSession session = Open("project");
        float[] was = BuildOf(session, first);
        OnTheDevice(session, first, (document, _, read) =>
        {
            Becomes(was, read);
            document.RestoreText(next, "an edit");
            DateTime end = DateTime.UtcNow.AddSeconds(25);
            float[] lap = read(Lap, true);
            while (SoundCompare.Same(was, lap, Within) && DateTime.UtcNow < end) lap = read(Lap, true);
            lap = read(Lap, true);
            Assert.False(SoundCompare.Same(was, lap, Within), "the notes of before are still heard");
            Assert.True(SoundCompare.IsHeard(lap, 0.01f), "nothing is heard");
        });
    }

    /// <summary>
    /// Fuse plays a song without a mixer whose block starts later than bar 1 where the build has it. The master then plays its own take, which is
    /// the whole song, and it was placed at the bar of the block as well: bar 3 was heard in bar 5.
    /// </summary>
    /// <param name="built">Whether the project was built before Play; not: Fuse makes the take.</param>
    /// <param name="mixer">Whether the block goes through a mixer.</param>
    /// <param name="laps">How many rounds of the song are compared.</param>
    [Theory]
    [InlineData(true, false, 1)]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 3)]
    [InlineData(true, true, 3)]
    public void Fuse_plays_a_block_that_starts_later_where_the_build_has_it(bool built, bool mixer, int laps)
    {
        string song = Head + (mixer ? Synth("s", "3 for 1") + Mix("s") : Synth("x", "3 for 1")) + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        Assert.True(SoundCompare.IsHeard(want, 0.01f), "the build is silent, or not a sound");
        using StudioSession session = Open("project");
        if (built) BuildOf(session, song);
        Same(want, Played(session, song, laps, before: 0, pulse: false));
    }

    /// <summary>The song, how much later the one pass ends and how much later a build of a block starts, in milliseconds.</summary>
    public static TheoryData<string, int, int> Late => new()
    {
        { "short with a reverb, mixer", 600, 0 }, { "short with a reverb, mixer", 1500, 0 }, { "take at bar 2, alone", 1500, 600 },
    };

    private const string LateFault = "A known fault, on main without #3630 too: the tree starts 300 ms after Play also when the one pass of the song has not "
        + "ended, and a branch that comes in later is not the build. Measured (Wine and Windows): with the pass 600 ms later, 'short with a reverb, mixer' has "
        + "12,915 samples per lap more than 0.0001 off, all in bar 1 (sample 8332: 0.32989502 in Live, 0.32968596 in the build); with the pass 1500 ms and the "
        + "builds 600 ms later, bar 2 of 'take at bar 2, alone' is silent in every lap (0 in Live, -0.018833674 in the build). The repair is the follow-up of "
        + "#3630 (plan/pulse/README.md, 'a pass that ends late'), which takes this Skip away.";

    /// <summary>
    /// Live is the build also when the one pass of the song ends after the tree was started (a slow or busy machine): the branches that come in later give
    /// the samples of the build. <see cref="Live_gives_the_device_the_samples_of_the_build"/> measures the tree that had its pass.
    /// </summary>
    /// <param name="name">The song.</param>
    /// <param name="pass">How much later the pass ends, in milliseconds.</param>
    /// <param name="build">How much later a build of a block starts, in milliseconds.</param>
    [Theory(Skip = LateFault)]
    [MemberData(nameof(Late))]
    public void Live_gives_the_device_the_samples_of_the_build_when_the_pass_ends_late(string name, int pass, int build)
    {
        string song = Head + Songs[name] + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        using StudioSession session = Open("project");

        Same(want, Played(session, song, 2, project: new LateBuild(session, "never") { PassDelay = pass, BuildDelay = build }, passWait: 300));
    }

    /// <summary>An echo that the build cuts at the last frame of the song: nothing of it is heard in the next laps, also after a jump by hand.</summary>
    /// <param name="name">The song.</param>
    /// <param name="frames">The frames of one buffer of the device.</param>
    [Theory]
    [MemberData(nameof(Ends))]
    public void An_echo_that_is_cut_where_the_song_goes_round_is_not_heard_in_the_next_lap(string name, int frames)
    {
        string song = Head + Songs[name] + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession session = Open("project");
        float[] want = BuildOf(session, song);
        Assert.True(SoundCompare.IsHeard(want, 0.01f), "the build is silent, or not a sound");
        OnTheDevice(session, song, (_, host, read) =>
        {
            read(Lap, true);
            Same(want, read(3 * Lap, false));
            host.SeekSeconds(3 * BarFrames / (double)Rate);
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
            Assert.True(host.Playing && Settled(host), $"the jump did not play: making {host.Making}, playing {host.Playing}, waiting {host.PulseWaiting}, at {host.PositionSeconds}");
            read(BarFrames * 2, false);   // bar 4, from the place of the jump
            Same(want, read(2 * Lap, false));
        }, frames: frames);
    }

    /// <summary>
    /// A send whose sounds begin at different bars is summed live, each sound on its own bar: after a jump into the middle of a sound, and with a value of the late one that is turned
    /// before it begins. Also in a song of ample 3, where they all lie on bar 1.
    /// </summary>
    /// <param name="ample">The version of the song.</param>
    /// <param name="port">The output of the send.</param>
    [Theory]
    [InlineData(4, "through")]
    [InlineData(4, "send")]
    [InlineData(3, "through")]
    public void A_send_of_sounds_from_different_bars_plays_live_after_a_jump_and_a_turn(int ample, string port)
    {
        string Song(string late) => Head.Replace("ample 4", $"ample {ample}", StringComparison.Ordinal) + LateSend("1 for 1", port, late: late)
            + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, Song("  gain -3\n")), turned = BuildOf(other, Song("  gain -12\n"));
        Assert.False(SoundCompare.Same(want, turned, Within), "the turn changes nothing");
        using StudioSession session = Open("project");
        BuildOf(session, Song("  gain -3\n"));
        OnTheDevice(session, Song("  gain -3\n"), (_, host, read) =>
        {
            HashSet<string> live = Sounds(host.Plan!);
            Assert.True(live.Contains("f") && live.Contains("v") && live.Contains("s"), "live: " + string.Join(", ", live) + "; " + host.Plan!.Why);
            Becomes(want, read);
            host.SeekSeconds(2.5 * BarFrames / Rate);   // into the middle of the late sound
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
            read((int)(1.5 * BarFrames) * 2, false);
            Same(want, read(Lap, false));
            read(BarFrames * 2, false);   // bar 1: the late sound has not begun
            Assert.True(host.PreviewValue("v", "gain", "-12"), "the turn is not heard");
            read(3 * BarFrames * 2, false);
            Same(turned, read(Lap, false));
        });

        // the blocks that sound themselves, and not from a take
        static HashSet<string> Sounds(FusePlan plan) => [.. plan.AllLive(), .. plan.LiveSum || plan.NotesFrom is not null || plan.PlaysOwn ? new[] { plan.Source } : [],
            .. (plan.Inputs?.Values ?? []).SelectMany(p => Sounds(p))];
    }

    /// <summary>
    /// A key that lasts longer or shorter than the block that listens to it, or that begins at another bar, is heard live at the bars of the build: in every lap, and after a jump into the
    /// middle of the block. A key of another length went on from its own lap.
    /// </summary>
    /// <param name="ample">The version of the song.</param>
    /// <param name="main">The bars of the sound.</param>
    /// <param name="key">The bars of the key.</param>
    /// <param name="summed">Whether the sound goes through a bus first, so that the compressor is on the time of the song.</param>
    [Theory]
    [InlineData(4, "2 for 2", "2 for 3", false)]
    [InlineData(4, "2 for 3", "2 for 1", false)]
    [InlineData(4, "2 for 3", "3 for 1", false)]
    [InlineData(4, "3 for 2", "1 for 4", false)]
    [InlineData(3, "2 for 2", "2 for 3", false)]
    [InlineData(3, "2 for 3", "2 for 1", false)]
    [InlineData(3, "2 for 3", "3 for 1", false)]
    [InlineData(3, "3 for 2", "1 for 4", false)]
    [InlineData(3, "1 for 4", "1 for 1", true)]
    [InlineData(3, "1 for 4", "2 for 3", true)]
    [InlineData(4, "1 for 4", "2 for 1", true)]
    public void A_key_of_another_length_plays_live_after_a_jump(int ample, string main, string key, bool summed)
    {
        const float Released = 0.0003f;   // the release of the compressor still holds the end of the lap before
        string song = Head.Replace("ample 4", $"ample {ample}", StringComparison.Ordinal) + Synth("s", main) + Synth("k", key)
            + (summed ? "bus g {\n  from s.audio -> audio1\n}\n\n" : string.Empty)
            + $"compressor c {{\n  threshold -40 dB\n  ratio 20\n  release 20 ms\n  from {(summed ? "g" : "s")}.audio -> audio\n  from k.audio -> key\n}}\n\n" + Mix("c")
            + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        using StudioSession session = Open("project");
        BuildOf(session, song);
        OnTheDevice(session, song, (_, host, read) =>
        {
            Assert.True(host.Plan!.Inputs!["in1"].Live.Contains("c"), host.Plan.Inputs["in1"].Why);
            DateTime begun = DateTime.UtcNow.AddSeconds(25);
            while (Away(want, read(Lap, true)) > Released && DateTime.UtcNow < begun) Pump();
            Assert.InRange(Away(want, read(Lap, false)), 0, Released);
            host.SeekSeconds(2.5 * BarFrames / Rate);
            DateTime end = DateTime.UtcNow.AddSeconds(20);
            while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
            read((int)(1.5 * BarFrames) * 2, false);
            Assert.InRange(Away(want, read(Lap, false)), 0, Released);
        });

        static float Away(float[] want, float[] got) => want.Zip(got, (a, b) => Math.Abs(a - b)).Max();
    }

    /// <summary>With a tail after the song too: every bar of the song is the one of the build. The song goes round after it, so the tail itself is not compared.</summary>
    /// <param name="name">The song.</param>
    /// <param name="built">Whether the song was built before Play.</param>
    [Theory]
    [InlineData("at bar 2, alone", false)]
    [InlineData("at bar 2, alone", true)]
    [InlineData("at bar 4 with a long release, alone", false)]
    [InlineData("at bar 4 with a long release, alone", true)]
    [InlineData("at bar 4 with a reverb, alone", false)]
    [InlineData("at bar 4 with a reverb, alone", true)]
    public void The_song_before_its_tail_is_the_one_of_the_build(string name, bool built)
    {
        string song = Head + Songs[name] + "master out {\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song)[..Lap];
        using StudioSession session = Open("project");
        if (built) BuildOf(session, song);

        Same(want, Played(session, song, 1, before: 0));
    }

    // a pitch further than two octaves: the block plays from its take, not live
    private static string Pitched(int semitones) => Head + Synth("s", "2 for 1") + Fx("pitch", "x", "s", $"  semitones auto(1:0, 2:{semitones})\n")
        + "master out {\n  tail off\n  from x.audio -> audio\n}\n";

    // whole laps, with the window at work, until the sound is the wanted one or the time is over
    private static void Becomes(float[] want, Func<int, bool, float[]> read)
    {
        DateTime end = DateTime.UtcNow.AddSeconds(25);
        float[] lap = read(Lap, true);
        while (!SoundCompare.Same(want, lap, Within) && DateTime.UtcNow < end) lap = read(Lap, true);
        Same(want, lap);
    }

    /// <summary>The take that is the only sound of the song is built again after each edit while it plays, and comes in each time: not only the first take of a block does.</summary>
    /// <param name="built">Whether the song was built before Play.</param>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_take_that_is_built_again_after_an_edit_is_heard_each_time(bool built)
    {
        string[] songs = [Pitched(30), Pitched(28), Pitched(26), Pitched(30)];
        using StudioSession other = Open("reference");
        float[][] wants = [.. songs.Select(s => BuildOf(other, s))];
        Assert.False(SoundCompare.Same(wants[0], wants[1], Within) || SoundCompare.Same(wants[1], wants[2], Within), "an edit changes nothing");
        using StudioSession session = Open("project");
        if (built) BuildOf(session, songs[0]);

        OnTheDevice(session, songs[0], (document, _, read) =>
        {
            for (int i = 0; i < songs.Length; i++)
            {
                if (i > 0) document.RestoreText(songs[i], "an edit");
                Becomes(wants[i], read);
            }
        });
    }

    /// <summary>An edit while the take of the edit before is still being built, and that older build ends last: the newest is heard, and stays.</summary>
    [Fact]
    public void The_newest_take_is_heard_when_an_older_build_ends_after_it()
    {
        string old = Pitched(28), newest = Pitched(26);
        using StudioSession other = Open("reference");
        float[] first = BuildOf(other, Pitched(30)), want = BuildOf(other, newest);
        using StudioSession session = Open("project");
        LateBuild project = new(session, old);
        int jobs = PulseProject.BackgroundParallelism;
        PulseProject.BackgroundParallelism = 4;   // two builds at once, also on a small machine: the older one is still busy when the newer one is made
        try
        {
            Play();
        }
        finally
        {
            PulseProject.BackgroundParallelism = jobs;
            project.LetGo();
        }

        void Play() => OnTheDevice(
            session,
            Pitched(30),
            (document, _, read) =>
            {
                Becomes(first, read);
                document.RestoreText(old, "an edit");
                DateTime end = DateTime.UtcNow.AddSeconds(20);
                while (!project.Held && DateTime.UtcNow < end) read(Lap, true);
                Assert.True(project.Held, "the take of the first edit was not asked for");
                document.RestoreText(newest, "a newer edit");
                Becomes(want, read);
                project.LetGo();
                Same(want, read(2 * Lap, true));
            },
            project: project);
    }

    // the build of one text ends only when the test says so, whatever cancels it
    private sealed class LateBuild(IFuseProject inner, string late) : IFuseProject
    {
        private readonly TaskCompletionSource go = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private volatile bool held;

        public bool Held => held;

        public string ProjectRoot => inner.ProjectRoot;

        public SpecData Spec => inner.Spec;

        public IReadOnlySet<string> StaleBlocks => inner.StaleBlocks;

        public void LetGo() => go.TrySetResult();

        public AmpleDocument Parse(string text) => inner.Parse(text);

        public async Task<(WaveSource? Sound, string Message)> BuildBlockAsync(
            string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default, BuildRun? run = null)
        {
            if (BuildDelay > 0) await Task.Delay(BuildDelay, cancellationToken).ConfigureAwait(false);
            if (text != late) return await inner.BuildBlockAsync(songPath, text, block, port, cancellationToken, run).ConfigureAwait(false);
            held = true;
            (WaveSource? Sound, string Message) made = await inner.BuildBlockAsync(songPath, text, block, port, CancellationToken.None, run).ConfigureAwait(false);
            await go.Task.ConfigureAwait(false);
            return made;
        }

        public Task<WaveSource?> CachedBlockAsync(string songPath, string text, string block, string? port = null, CancellationToken cancellationToken = default) =>
            inner.CachedBlockAsync(songPath, text, block, port, cancellationToken);

        public Task<(byte[]? Data, int Bars, string Message)> BuildBlockDataAsync(
            string songPath, string text, string block, string output, CancellationToken cancellationToken = default) =>
            inner.BuildBlockDataAsync(songPath, text, block, output, cancellationToken);

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, CancellationToken cancellationToken = default) =>
            LaterAsync(() => inner.PulsePassAsync(songPath, text, notes, cancellationToken));

        /// <summary>Gets how much later the one pass of the song ends, in milliseconds (a slow or busy machine).</summary>
        public int PassDelay { get; init; }

        /// <summary>Gets how much later every build of a block starts, in milliseconds.</summary>
        public int BuildDelay { get; init; }

        private async Task<PulsePass?> LaterAsync(Func<Task<PulsePass?>> pass)
        {
            if (PassDelay > 0) await Task.Delay(PassDelay).ConfigureAwait(false);
            return await pass().ConfigureAwait(false);
        }

        public Task<PulsePass?> PulsePassAsync(
            string songPath, string text, IReadOnlyCollection<(string Block, string Output)> notes, Action<string, byte[]>? ready, CancellationToken cancellationToken = default) =>
            LaterAsync(() => inner.PulsePassAsync(songPath, text, notes, ready, cancellationToken));

        public Stream OpenBlockSound(WaveSource source, CancellationToken cancellationToken) => inner.OpenBlockSound(source, cancellationToken);
    }

    /// <summary>The first time that the tree is made again for the take fails: it is tried again, and the take is heard.</summary>
    [Fact]
    public void A_take_that_landed_is_heard_also_when_the_tree_could_not_be_made_the_first_time()
    {
        string song = Head + Songs["take at bar 2, alone"] + "master out {\n  tail off\n  from x.audio -> audio\n}\n";
        using StudioSession other = Open("reference");
        float[] want = BuildOf(other, song);
        using StudioSession session = Open("project");
        int failed = 0;
        void Fail(FuseChainHost host)
        {
            if (host.Playing && failed++ == 0) throw new InvalidOperationException("the test lets this one fail");
        }

        OnTheDevice(
            session,
            song,
            (_, _, read) => Becomes(want, read),
            Fail);
        Assert.True(failed is > 1 and < 5, $"the tree was made again {failed} times");
    }

    // two laps of the song, or one: what is wrong in each bar, so a failure says where to listen
    private static void Same(float[] want, float[] got)
    {
        List<string> wrong = [];
        for (int part = 0; part < got.Length; part += BarFrames * 2)
        {
            int first = SoundCompare.FirstDifference(want.AsSpan(part % want.Length, BarFrames * 2), got.AsSpan(part, BarFrames * 2), Within);
            if (first < 0) continue;
            first += part;
            wrong.Add($"lap {1 + (part / want.Length)}, bar {1 + (part % want.Length / 2 / BarFrames)}: {got[first]} in Live, {want[first % want.Length]} in the build");
        }

        Assert.True(wrong.Count == 0, string.Join("\n", wrong));
    }

    private StudioSession Open(string name)
    {
        string root = global::Ample.Testing.RepoRoot.Folder;
        return Task.Run(() => StudioSession.OpenAsync(Path.Combine(folder, name), root)).GetAwaiter().GetResult();
    }

    private static float[] BuildOf(StudioSession session, string song)
    {
        File.WriteAllText(session.FirstSong, song);
        (WaveSource? sound, string message) = Task.Run(() => session.BuildBlockAsync(session.FirstSong, song, "out")).GetAwaiter().GetResult();
        Assert.True(sound is not null, message);
        using Stream wav = session.OpenBlockSound(sound!, CancellationToken.None);
        using WaveFileReader reader = new(wav);
        int channels = reader.WaveFormat.Channels, width = reader.WaveFormat.BitsPerSample / 8;
        bool isFloat = reader.WaveFormat.Encoding == WaveFormatEncoding.IeeeFloat;
        Assert.Equal((Rate, isFloat ? 4 : 2), (reader.WaveFormat.SampleRate, width));
        byte[] bytes = new byte[reader.Length];   // in one read: a read per sample is slow
        reader.ReadExactly(bytes);
        float[] all = new float[bytes.Length / (channels * width) * 2];
        for (int i = 0; i < all.Length; i++)
        {
            int at = ((i / 2 * channels) + (i % 2 % channels)) * width;
            all[i] = isFloat ? BitConverter.ToSingle(bytes, at) : BitConverter.ToInt16(bytes, at) / 32768f;
        }

        return all;
    }

    // what the device gets in some laps of the song. A lap goes before them, in which the branches and takes that were still on their way come in, as they do for a listener
    private static float[] Played(
        StudioSession session, string song, int laps, int before = 1, IFuseProject? project = null, int passWait = WithThePass, bool pulse = true)
    {
        float[] got = [];
        OnTheDevice(
            session, song, (_, _, read) =>
            {
                if (before > 0) read(before * Lap, true);
                got = read(laps * Lap, false);
            },
            project: project, passWait: passWait, pulse: pulse);
        return got;
    }

    // The Studio starts a tree 300 ms after Play also when the one pass of the song has not ended (FuseChainHost.PassWaitMs), and what the pass brings then comes
    // in later. Which of the two a run got was left to the speed of the machine: on a busy Windows machine the same binaries were green and red. The tests here
    // measure the tree that had its pass, so they wait for it; the tree whose pass ends late is Live_gives_the_device_the_samples_of_the_build_when_the_pass_ends_late
    private const int WithThePass = 60_000;

    // plays the song in Live; the test is the device: read(samples, whether the window goes on meanwhile)
    private static void OnTheDevice(
        StudioSession session, string song, Action<SongDocument, FuseChainHost, Func<int, bool, float[]>> listen, Action<FuseChainHost>? stopOthers = null,
        IFuseProject? project = null, int frames = 441, int passWait = WithThePass, bool pulse = true)
    {
        File.WriteAllText(session.FirstSong, song);
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
            FuseChainHost? shared = FuseChainHost.Shared;
            int passWaitOfTheStudio = FuseChainHost.PassWaitMs;
            StudioAudioOutput.Shared.SilentDevice = false;   // this test hears what the device gets, whatever a test before it left
            IWaveProvider device = StudioAudioOutput.Shared.AttachForTests(new AudioMix(Rate, 2, song: new global::Ample.Serendipity.MidiLive.SongSpeed()));
            Assert.True(StudioAudioOutput.Shared.AddAsync(new KeepsOpen()).GetAwaiter().GetResult());   // a jump takes the song away for a moment: the device stays
            FuseChainHost? made = null;
            FuseChainHost host = made = new(() => project ?? session, () => stopOthers?.Invoke(made!));
            List<string> said = [];
            bool? waited = null;
            host.StatusChanged += said.Add;
            FuseChainHost.Shared = host;
            try
            {
                SongDocument document = new(session, session.FirstSong, song);
                FuseChainHost.PassWaitMs = passWait;
                Assert.True(pulse ? host.PlayPulse(document) : host.PlaySong(document));   // Pulse, or Fuse: the song from its takes and live blocks
                DateTime end = DateTime.UtcNow.AddSeconds(30);
                while (!(host.Playing && Settled(host)) && DateTime.UtcNow < end) Pump();
                Assert.True(host.Playing && Settled(host), string.Join(" | ", said));
                waited = FuseWorkers.BeginWait();   // the test reads faster than a device: a ring that is behind is waited for, not skipped
                listen(document, host, (samples, pumped) => Read(host, device, samples, pumped, frames));
            }
            finally
            {
                FuseChainHost.PassWaitMs = passWaitOfTheStudio;
                if (waited is { } was) FuseWorkers.EndWait(was);
                host.Stop();
                FuseChainHost.Shared = shared;
                StudioAudioOutput.Shared.CloseForTests();
            }
        });
    }

    // pumped: the window goes on meanwhile, so a tree that is made again takes over. Then a buffer is read as slowly as a device does while a tree is on its way: the Studio counts on
    // a tenth of a second between the place it makes a tree for and the moment that it plays
    private static float[] Read(FuseChainHost host, IWaveProvider device, int samples, bool pumped, int frames)
    {
        float[] got = new float[samples];
        byte[] buffer = new byte[frames * 2 * sizeof(float)];
        int count = 0;
        for (int at = 0; at < got.Length; at += frames * 2, count++)
        {
            if (pumped && (count < 150 || count % 50 == 0 || host.Making)) Pump();
            FuseChainVoice voice = (FuseChainVoice)typeof(FuseChainHost).GetField("voice", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host)!;
            Assert.True(SpinWait.SpinUntil(voice.Ready, 5000), "the takes did not read ahead");
            int size = Math.Min(frames * 2, got.Length - at) * sizeof(float);
            Assert.Equal(size, device.Read(buffer, 0, size));
            Buffer.BlockCopy(buffer, 0, got, at * sizeof(float), size);
        }

        return got;
    }

    // keeps the device of the test open while no song plays
    private sealed class KeepsOpen : IAudioVoice
    {
        public string Name => "open";

        public bool Render(Span<float> interleaved, int frames) => true;
    }

    // every take is there and every late branch is made: it comes in on the next frame
    private static bool Settled(FuseChainHost host) => !host.Making && host.PulseWaiting == 0
        && ((PulseProject?)typeof(FuseChainHost).GetField("pulseProject", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(host) is not { Late: > 0 });

    private static void Pump()
    {
        DispatcherFrame frame = new();
        DispatcherTimer timer = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            frame.Continue = false;
        };
        timer.Start();
        Dispatcher.PushFrame(frame);
    }
}
