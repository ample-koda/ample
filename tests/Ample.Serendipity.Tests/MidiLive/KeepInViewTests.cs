using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;
using Ample.Language;
using Ample.Serendipity.MidiLive;
using Ample.Serendipity.Playback;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Keep of a take on a synth that plays elsewhere in the song: a copy of it and a new mixer come, and every view shows them.</summary>
public sealed class KeepInViewTests
{
    private const string Song = """
        composition "keep" { ample 4  tempo 128  master-seed 46 }

        synth riff at 17 for 4 {
          osc 1 { wave saw }
        }

        filter tweak {
          from riff.audio -> audio
        }

        synth pad at 1 for 4 {
          osc 1 { wave sine }
        }

        mixer low {
          from tweak.audio -> audio1
        }

        mixer all {
          from low.audio -> audio1
          from pad.audio -> audio2
        }

        master out {
          from all.audio -> audio
        }

        view {
          group keys_group {
            title "Keys"
            member riff
            member tweak
          }
        }
        """;

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public async Task A_copy_of_the_synth_and_its_new_mixer_come_into_every_view(int view)
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-keep-view-" + Guid.NewGuid().ToString("N")[..8]);
        using (StudioSession session = await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot()))
        {
            WpfThread.Run(() =>
            {
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());
                using InTheme metal = new(StudioTheme.Metal);
                SongDocument doc = new(session, Path.Combine(folder, "mine.amplet"), Song);
                Window window = new()
                {
                    Width = 1000,
                    Height = 700,
                    Content = doc,
                    ShowActivated = false,
                    ShowInTaskbar = false,
                    Left = -6000,
                    WindowStartupLocation = WindowStartupLocation.Manual,
                };
                window.Show();
                try
                {
                    doc.ApplyLayout();
                    doc.ViewIndex = view;
                    WpfThread.PumpUntilChecked(doc);
                    KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
                    panel.Takes.Settings.Connect = TakeSettings.ConnectAuto;
                    doc.SelectBlock("riff");
                    TakePart part = new(LiveTarget.Melody, "riff", [new TakeNote(0, 0.5, 60, 90, 1, [])], []) { Sound = new TakenSound("riff", "riff", null) };
                    panel.Takes.Keep(new Take([part], 0, 4, 4, 4, 4, 1, false), [], doc);
                    Assert.True(panel.ReopenTake());
                    Assert.NotEqual(string.Empty, panel.KeepReviewed());
                    WpfThread.PumpUntilChecked(doc);   // an error of a view ends the wait here
                    WpfThread.PumpUntil(() => doc.OpenedMixer is not null, 200, 20_000);
                    string[] mixers = [.. Mixers(doc.Parsed!).Except(Mixers(Parser.Parse(Song, doc.Spec)))];
                    Assert.Contains("riff-take", doc.Parsed!.Blocks.Select(b => b.Name));
                    Assert.Contains(doc.OpenedMixer, mixers);
                    panel.Closed();
                }
                finally
                {
                    window.Content = null;
                    window.Close();
                    doc.Close();
                }
            });
        }

        try { Directory.Delete(folder, true); } catch (IOException) { }
    }

    private static IEnumerable<string> Mixers(AmpleDocument doc) => doc.Blocks.Where(b => b.Type is "mixer" or "bus").Select(b => b.Name);

    // under Wine another reader of the device can take its object away while it opens; before, that error left the keys on the piano
    [Fact]
    public void A_device_that_is_taken_away_while_it_opens_is_asked_for_again_and_then_given_up()
    {
        using StudioAudioOutput output = StudioAudioOutput.ForTests();
        int tries = 0;
        output.Opening = () =>
        {
            tries++;
            throw new InvalidComObjectException("COM object that has been separated from its underlying RCW cannot be used.");
        };
        Assert.Null(output.BeginLive());
        Assert.Equal(3, tries);
    }
}
