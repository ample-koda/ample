using System.Globalization;
using System.Windows.Threading;
using Ample.Docs;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// Perf review #9: a turn of the mouse wheel over a pan knob of the mixer is one change of the song, written 400 ms after the last notch, and the change
/// replaces only the part of the text that differs (the caret and the foldings of the editor stay).
/// </summary>
public sealed class MixerWheelTests
{
    private const string Song = """
        composition "t" { ample 1  tempo 100  master-seed 5 }

        midi-clip c at 1 for 2 {
          notes "1:0:1:60:100"
        }

        synth a {
          from c.notes -> notes
        }

        synth b {
          from c.notes -> notes
        }

        mixer mix {
          from a.audio -> audio1
          from b.audio -> audio2
        }

        master master {
          from mix.audio -> audio
        }
        """;

    [Theory]
    [InlineData("pan c c", "pan c c", 0, 0, "")]
    [InlineData("pan c c", "pan 3 c", 4, 1, "3")]
    [InlineData("pan c c", "pan c c r", 7, 0, " r")]
    [InlineData("a\r\nb\r\nc", "a\r\nx\r\nc", 3, 1, "x")]
    [InlineData("a\r\n", "a\r\nb\r\n", 3, 0, "b\r\n")]
    [InlineData("a\n", "a\r\n", 1, 1, "\r\n")]
    [InlineData("x🎵y", "x🎶y", 1, 2, "🎶")]
    [InlineData("aaa", "aa", 2, 1, "")]
    [InlineData("", "abc", 0, 0, "abc")]
    public void The_changed_span_is_the_part_that_differs_and_never_splits_a_line_break_or_a_pair(string before, string after, int start, int length, string insert)
    {
        (int s, int l, string i) = ChangedSpan.Of(before, after);
        Assert.Equal((start, length, insert), (s, l, i));
        Assert.Equal(after, before[..s] + i + before[(s + l)..]);
    }

    [Fact]
    public void Applying_the_changed_span_gives_the_new_text_for_many_random_pairs()
    {
        Random random = new(7);
        const string Letters = "ab\r\n c🎵";
        for (int n = 0; n < 2000; n++)
        {
            string before = new([.. Enumerable.Range(0, random.Next(12)).Select(_ => Letters[random.Next(Letters.Length)])]);
            string after = new([.. Enumerable.Range(0, random.Next(12)).Select(_ => Letters[random.Next(Letters.Length)])]);
            (int s, int l, string i) = ChangedSpan.Of(before, after);
            Assert.Equal(after, before[..s] + i + before[(s + l)..]);
        }
    }

    private static void Pump(int ms)
    {
        DispatcherFrame frame = new();
        DispatcherTimer t = new(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(ms) };
        t.Tick += (_, _) => { t.Stop(); frame.Continue = false; };
        t.Start();
        Dispatcher.PushFrame(frame);
    }

    [Fact]
    public void A_turn_of_the_wheel_is_written_once_after_the_last_notch_and_a_song_that_comes_meanwhile_waits()
    {
        Exception? failure = null;
        WpfThread.Run(() =>
        {
            try
            {
                SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
                MixerView mixer = new();
                AmpleDocument doc = Parser.Parse(Song, spec);
                mixer.Show(doc);
                List<(string Block, string Name, string Value)> raised = [];
                mixer.ParameterChanged += (block, name, value) => raised.Add((block, name, value));

                for (int i = 0; i < 5; i++) mixer.TurnPan(0, 120, fine: true);
                Assert.Empty(raised);   // nothing is written while the wheel turns
                int turned = mixer.StripStates[0].Pan;
                Assert.NotEqual(0, turned);

                mixer.Show(Parser.Parse(Song.Replace("mixer mix {", "mixer mix {\n  gains 0 -3", StringComparison.Ordinal), spec));   // a check of the song arrives
                Assert.Equal(turned, mixer.StripStates[0].Pan);   // the knob keeps the turn

                Pump(700);
                Assert.Single(raised);
                Assert.Equal(turned, mixer.StripStates[0].Pan);   // the older song is not shown over the turn
                Assert.Equal(("mix", "pan"), (raised[0].Block, raised[0].Name));
                Assert.StartsWith(turned.ToString(CultureInfo.InvariantCulture), raised[0].Value.Trim('"'), StringComparison.Ordinal);

                // a click writes a turn that still waits at once
                mixer.TurnPan(1, -120, fine: true);
                mixer.FlushWheel();
                Assert.Equal(2, raised.Count);
                Pump(600);
                Assert.Equal(2, raised.Count);
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
