using System.Windows;
using System.Windows.Controls;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests;

/// <summary>The meters of the mixer in the window while a song plays live: nothing is built, so they follow the tree and the output (issue 3309).</summary>
[Collection("Studio settings (process-wide AMPLE_STUDIO_SETTINGS)")]
public sealed class MixerLiveMetersTests
{
    // two notes with a rest after them: the meters rise and fall
    private const string Song = """
        composition "live" { ample 4  tempo 120  master-seed 7 }

        midi-clip melody at 1 for 8 {
          notes 1:0:3:60:110 3:0:3:62:110 5:0:3:60:110 7:0:3:62:110
        }

        synth lead at 1 for 8 {
          from melody.notes -> notes
        }

        mixer mix {
          inputs 2
          from lead.audio -> audio1
        }

        master final {
          from mix.audio -> audio
        }
        """;

    private static IEnumerable<TabItem> Tabs(DependencyObject root)
    {
        foreach (DependencyObject child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            if (child is TabItem tab) yield return tab;
            foreach (TabItem inner in Tabs(child)) yield return inner;
        }
    }

    // a note, and the rest after it
    private static bool RoseAndFell(IEnumerable<float> levels)
    {
        float top = 0;
        foreach (float level in levels)
        {
            if (top > 0.05f && level < top / 4) return true;
            top = Math.Max(top, level);
        }

        return false;
    }

    [AudioDeviceFact]
    public void The_strips_and_the_master_strip_move_while_a_song_plays_in_Pulse_and_go_dark_at_Stop()
    {
        FuseChainHost? before = FuseChainHost.Shared;
        FuseChainHost.Shared = null;   // the window makes its own
        try
        {
            MainWindowRig.Check(rig =>
            {
                StudioAudioOutput.Shared.SilentDevice = true;
                try
                {
                    rig.Song.RestoreText(Song, "The song of the test.");
                    WpfThread.PumpUntilChecked(rig.Song);
                    TabItem tab = Tabs(rig.Song).Single(t => t.Header is "Mixer");
                    tab.IsSelected = true;   // the mixer works its strips out only while somebody sees it
                    WpfThread.PumpUntil(() => tab.IsSelected, 200);
                    List<string> said = [];
                    FuseChainHost.Shared!.Logged += (level, text, block) => said.Add($"{level} {block}: {text}");
                    Assert.True(FuseChainHost.Shared.PlayPulse(rig.Song));
                    List<(float Strip, float Master)> seen = [];
                    try
                    {
                        WpfThread.PumpUntil(
                            () =>
                            {
                                seen.Add((rig.Song.LaneLevel("mix", 0), rig.Song.MasterLevel));
                                return RoseAndFell(seen.Select(s => s.Strip)) && RoseAndFell(seen.Select(s => s.Master));
                            },
                            0);
                    }
                    catch (TimeoutException)
                    {
                        FuseChainHost host = FuseChainHost.Shared;
                        Assert.Fail($"highest strip {seen.Max(s => s.Strip)}, master {seen.Max(s => s.Master)}; plays {host.Playing} at {host.PositionSeconds:0.0} s, the output has "
                            + $"{StudioAudioOutput.Shared.Peak}, the tree {FuseChainHost.LaneMeter("mix", 0)?.PeakOut}; the log: {string.Join(" | ", said)}");
                    }

                    Assert.Equal(0f, rig.Song.LaneLevel("mix", 1));   // nothing plays into it
                    System.Windows.Input.ApplicationCommands.Stop.Execute(null, rig.Window);
                    Assert.Equal((0f, 0f), (rig.Song.LaneLevel("mix", 0), rig.Song.MasterLevel));
                }
                finally
                {
                    FuseChainHost.Shared?.Stop();
                    StudioAudioOutput.Shared.SilentDevice = false;
                }
            });
        }
        finally
        {
            FuseChainHost.Shared = before;
        }
    }
}
