using System.IO;
using Ample.Serendipity.Playback;
using Xunit.Abstractions;

namespace Ample.Serendipity.Tests;

/// <summary>A knob of a block under a mixer, through the same twins and the same <c>Turn</c> the Studio uses.</summary>
public sealed class FuseKnobTreeTests(ITestOutputHelper output)
{
    private const int Rate = 44100;

    [Fact]
    public async Task A_knob_under_a_mixer_is_heard_without_making_the_tree_again()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-knob-" + Guid.NewGuid().ToString("N"));
        const string song = """
            composition "knob" { ample 1  tempo 120  master-seed 7 }

            midi-clip melody at 1 for 4 {
              notes 1:0:1:60:110 2:0:1:67:100 3:0:1:64:90 4:0:1:62:100
            }

            synth lead {
              from melody.notes -> notes
            }

            delay echo {
              time 300 ms
              feedback 60 %
              from lead.audio -> audio
            }

            mixer mix {
              inputs 1
              from echo.audio -> audio1
            }

            master final {
              from mix.audio -> audio
            }
            """;
        using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
        Ample.Language.AmpleDocument parsed = session.ParseForPlay(song);
        int rate = FuseChainHost.ChainRate(parsed);
        FusePlan plan = FusePlan.For(parsed, session.Spec, "final")!;
        output.WriteLine("live: " + string.Join(", ", plan.AllLive()) + "; on the main chain: " + string.Join(", ", plan.Live));
        Assert.Contains("echo", plan.AllLive());
        Assert.DoesNotContain("echo", plan.Live);

        List<Stream> opened = [];
        FuseChainVoice? voice = await FuseChainHost.SubVoiceAsync(session, session.FirstSong, song, parsed, plan, rate, 2, opened);
        Assert.NotNull(voice);
        // the test pulls far faster than real time, off the audio thread: the ring of the branch under the mixer is waited for, never an underrun
        bool waiting = FuseWorkers.BeginWait();
        try
        {
            Assert.Contains(voice.Tree(), v => v.Makers.ContainsKey("echo"));
            float[] buffer = new float[2 * 441];
            for (int k = 0; k < 100; k++) voice.Render(buffer, 441);
            Ample.Language.BlockNode node = session.ParseForPlay(song.Replace("feedback 60 %", "feedback 85 %", StringComparison.Ordinal)).Blocks.First(b => b.Name == "echo");
            Assert.True(voice.Turn(node, FuseParameters.Of(node, session.Spec), "auto"), "the turn did not reach the block");
            float peak = 0;
            for (int k = 0; k < 5; k++)
            {
                Array.Clear(buffer);
                voice.Render(buffer, 441);
                peak = Math.Max(peak, buffer.Max(Math.Abs));
            }

            // the echo of the first note rings on through the turn: the first buffers after it sound
            Assert.True(peak > 0, "nothing sounds after the turn");

            // a mixer level that is dragged: the value is not in the text yet, and it is heard all the same
            Ample.Language.BlockNode mixer = session.ParseForPlay(song).Blocks.First(b => b.Name == "mix");
            Assert.True(voice.Turn(mixer, FuseParameters.Of(mixer, session.Spec, [("mutes", "on")]), "auto"), "the turn did not reach the mixer");
            float after = 0;
            for (int k = 0; k < 20; k++)
            {
                Array.Clear(buffer);
                voice.Render(buffer, 441);
                if (k >= 2) after = Math.Max(after, buffer.Max(Math.Abs));
            }

            Assert.Equal(0, after);
        }
        finally
        {
            FuseWorkers.EndWait(waiting);
            voice.RetireAll();
            foreach (Stream s in opened) s.Dispose();
        }
    }

    private static string RepoRoot()
    {
        for (DirectoryInfo? d = new(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Ample.sln"))) return d.FullName;
        }

        throw new InvalidOperationException("no repository root");
    }
}
