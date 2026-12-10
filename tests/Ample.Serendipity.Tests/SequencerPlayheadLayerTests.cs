using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>While the sequencer plays, only the playhead layer of its playlist moves; the playlist itself is not drawn again.</summary>
public sealed class SequencerPlayheadLayerTests
{
    [Fact]
    public async Task Playing_moves_the_playhead_line_without_drawing_the_playlist_again()
    {
        (StudioSession session, string folder) = await SequencerPlayFrameTimeTests.Project();
        try
        {
            WpfThread.Run(() =>
            {
                SequencerView view = SequencerPlayFrameTimeTests.View(session);
                SequencerView.PlaylistView playlist = view.PlaylistForTest;
                view.ShowPlayheadForPicture(1);
                view.UpdateLayout();
                int full = playlist.FullRenders;
                for (int f = 0; f < 60; f++)
                {
                    view.ShowPlayheadForPicture(1 + (f / 30.0));
                    view.UpdateLayout();
                }

                Assert.Equal(full, playlist.FullRenders);

                view.ShowPlayheadForPicture(9.5);
                view.UpdateLayout();
                int w = (int)Math.Ceiling(playlist.ActualWidth), h = (int)Math.Ceiling(playlist.ActualHeight);
                RenderTargetBitmap picture = new(w, h, 96, 96, PixelFormats.Pbgra32);
                picture.Render(playlist);
                int x = (int)Math.Round(playlist.XOfBar(9.5));
                Assert.True(x + 15 < w, $"bar 9.5 at {x} lies outside the playlist ({w} wide)");
                double at = Column(picture, x, 2, Math.Min(h - 2, 400)), beside = Column(picture, x + 15, 2, Math.Min(h - 2, 400));
                Assert.True(at > beside + 40, $"no playhead line at bar 9.5: column {at:0} against {beside:0} beside it");
            });
        }
        finally
        {
            session.Dispose();
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    // the mean brightness of one column of pixels
    internal static double Column(BitmapSource picture, int x, int top, int bottom)
    {
        byte[] px = new byte[(bottom - top) * 4];
        picture.CopyPixels(new Int32Rect(x, top, 1, bottom - top), px, 4, 0);
        double sum = 0;
        for (int i = 0; i < px.Length; i += 4) sum += (px[i] + px[i + 1] + px[i + 2]) / 3.0;
        return sum / (px.Length / 4);
    }
}
