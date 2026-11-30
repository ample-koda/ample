using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>Clear solo on the master strip of the mixer (plan/native-studio-gaps.md E2): every solo goes off, each written back to its block.</summary>
public sealed class MixerClearSoloTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        sequencer sq at 1 for 4 {
          lanes lane1=bass lane2=lead
          sequence {
            sequencer 1
            channel bass bass vol=-6
            channel lead notes wave=triangle vol=-10
            pattern verse bars=2
              bass 1:0:1:45:100
              lead 1:0:1:69:96
            playlist
              clip verse track=1 at=1 for=2
          }
        }

        mixer mix {
          from sq.lane1 -> audio1
          from sq.lane2 -> audio2
          solos "on on"
        }

        master master {
          from mix.audio -> audio
        }
        """;

    [Fact]
    public void Clear_solo_takes_every_solo_away_and_writes_each_back_to_its_block()
    {
        // a drawn control needs a thread of its own that is STA
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { ClearSolo(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }

    private static void ClearSolo()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        MixerView mixer = new();
        mixer.Show(Parser.Parse(Song, spec));
        List<(string Block, string Name, string Value)> raised = [];
        mixer.ParameterChanged += (block, name, value) => raised.Add((block, name, value));
        mixer.ClearSolo();
        Assert.NotEmpty(raised);
        Assert.All(raised, r => Assert.Equal(("mix", "solos"), (r.Block, r.Name)));
        Assert.DoesNotContain("on", raised[^1].Value.Split(' ', '"'));   // the last write has no solo left
        raised.Clear();
        mixer.ClearSolo();   // nothing is soloed now: nothing is written
        Assert.Empty(raised);
    }
}
