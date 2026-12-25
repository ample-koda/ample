using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>A channel that has no sound yet plays nothing, so its card says it: a mark in the place of the type, and a tip.</summary>
public sealed class SequencerSilentChannelTests
{
    private const string Sequence = "sequencer 1\nchannel new drum\nchannel kick drum sample=samples/kick.wav\nchannel hum loop\nchannel lead notes\n"
        + "pattern a bars=1\n  new x...x...\nplaylist\n  clip a track=1 at=1 for=1\n";

    [Fact]
    public async Task The_card_of_a_channel_without_a_sound_is_marked_and_the_others_are_not()
    {
        (StudioSession session, string folder) = await SequencerPlayFrameTimeTests.Project();
        try
        {
            WpfThread.Run(() =>
            {
                SequencerView view = new(session, Path.Combine(session.ProjectRoot, "sequences", "big.seq"));
                view.Show(Sequence);
                Grid host = new() { Width = 900, Height = 600 };
                host.Children.Add(view);
                host.Measure(new Size(900, 600));
                host.Arrange(new Rect(0, 0, 900, 600));
                host.UpdateLayout();
                SequencerView.RackView rack = view.RackForTest;
                Point Card(int row) => new(60, ((row + 0.5) * SequencerView.RackView.RowHeight));
                Assert.Equal("new has no sample yet, so it is silent.", rack.TipAt(Card(0)));
                Assert.Null(rack.TipAt(Card(1)));
                Assert.Equal("hum has no file yet, so it is silent.", rack.TipAt(Card(2)));
                Assert.Null(rack.TipAt(Card(3)));
                Assert.Null(rack.TipAt(new Point(SequencerView.RackView.CardWidth + 20, 10)));   // the steps have no tip of their own
                Assert.Equal([true, false, true, false], Enumerable.Range(0, 4).Select(row => Marked(rack, row)));
            });
        }
        finally
        {
            session.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    // whether the place of the type on a card holds ink of the warning colour (red well over blue)
    private static bool Marked(SequencerView.RackView rack, int row)
    {
        RenderTargetBitmap picture = new((int)Math.Ceiling(rack.ActualWidth), (int)Math.Ceiling(rack.ActualHeight), 96, 96, PixelFormats.Pbgra32);
        picture.Render(rack);
        const int Left = 100, Width = 52, Height = 18;
        byte[] pixels = new byte[Width * Height * 4];
        picture.CopyPixels(new Int32Rect(Left, (int)(row * SequencerView.RackView.RowHeight) + 6, Width, Height), pixels, Width * 4, 0);
        return Enumerable.Range(0, Width * Height).Any(i => pixels[(i * 4) + 2] > pixels[i * 4] + 80);
    }
}
