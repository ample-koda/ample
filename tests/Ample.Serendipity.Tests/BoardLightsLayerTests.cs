using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Serendipity.Tests;

/// <summary>The play lights keep their look while their cut-out of the cards is made once per change instead of on every frame.</summary>
public sealed class BoardLightsLayerTests
{
    [Fact]
    public void The_cut_out_of_the_cards_has_the_shape_the_combined_geometry_had()
    {
        WpfThread.Run(() =>
        {
            Rect[] cards = [new(10, 10, 200, 80), new(300, 40.5, 200, 120), new(150, 60, 200, 80)];
            Geometry made = BoardLightsLayer.WireClip(cards);
            Assert.True(made.IsFrozen);

            // the clip as the layer made it on every frame before
            GeometryGroup group = new();
            foreach (Rect r in cards) group.Children.Add(new RectangleGeometry(r, 6, 6));
            CombinedGeometry before = new(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(-1e6, -1e6, 2e6, 2e6)), group);
            int differ = 0, inside = 0;
            for (double x = 0; x <= 520; x += 0.75)
            {
                for (double y = 0; y <= 180; y += 0.75)
                {
                    Point p = new(x, y);
                    bool was = before.FillContains(p, 0.01, ToleranceType.Absolute);
                    if (was != made.FillContains(p, 0.01, ToleranceType.Absolute) && !NearEdge(p, cards)) differ++;
                    if (!was) inside++;
                }
            }

            Assert.True(inside > 10000, $"only {inside} points lie in the cards");
            Assert.Equal(0, differ);
            Assert.False(made.FillContains(new Point(110, 50)));   // inside a card: no wire
            Assert.True(made.FillContains(new Point(10.5, 10.5)));   // in the round corner, outside the card: the wire shows
            Assert.True(made.FillContains(new Point(250, 20)));
        });
    }

    // a point within a hundredth of a pixel of an edge may fall either way
    private static bool NearEdge(Point p, Rect[] cards)
    {
        foreach (Rect r in cards)
        {
            Rect outer = r, inner = r;
            outer.Inflate(0.05, 0.05);
            inner.Inflate(-0.05, -0.05);
            if (outer.Contains(p) && !inner.Contains(p)) return true;
            if (outer.Contains(p) && (Near(p.X, r.Left + 6) || Near(p.X, r.Right - 6))) return true;   // the round corners
        }

        return false;
    }

    [Fact]
    public void Live_is_a_red_lamp_on_the_card() => WpfThread.Run(() =>
    {
        BlockGraph graph = BlockGraph.From(
            Ample.Language.Parser.Parse(
                "composition \"t\" { ample 4  tempo 100  master-seed 1 }\n\nsynth lead at 1 for 4 {\n  notes 1:0:1:60:100\n}\n\nmaster main {\n  from lead.audio -> audio\n}\n",
                Spec), Spec);
        BlockGraphView board = new() { Width = 700, Height = 400 };
        board.Show(graph);
        board.SetFuseStates(new Dictionary<string, FuseKind> { ["lead"] = FuseKind.Realtime, ["main"] = FuseKind.Approximation });
        board.Measure(new Size(700, 400));
        board.Arrange(new Rect(0, 0, 700, 400));
        board.UpdateLayout();
        System.Windows.Media.Imaging.RenderTargetBitmap picture = new(1400, 800, 192, 192, PixelFormats.Pbgra32);
        picture.Render(board);
        if (Environment.GetEnvironmentVariable("KODA_SHOTS") is { } folder)
        {
            System.Windows.Media.Imaging.PngBitmapEncoder png = new();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(picture));
            using System.IO.FileStream file = System.IO.File.Create(System.IO.Path.Combine(folder, "live-lamp.png"));
            png.Save(file);
        }

        byte[] pixels = new byte[1400 * 800 * 4];
        picture.CopyPixels(pixels, 1400 * 4, 0);
        int red = 0;
        for (int i = 0; i < pixels.Length; i += 4) if (pixels[i + 2] > 130 && pixels[i + 1] < 60 && pixels[i] < 60) red++;
        Assert.True(red > 200, $"{red} red pixels");
    });

    private static readonly Ample.Language.SpecData Spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    private static bool Near(double a, double b) => Math.Abs(a - b) < 6.05;

    [Fact]
    public void The_lights_follow_the_frames_only_while_they_are_in_view()
    {
        WpfThread.Run(() =>
        {
            (_, BoardLightsLayer lights, Grid host) = BoardLightsFrameTimeTests.LitBoard(BoardLightsFrameTimeTests.FortyCards());
            Assert.False(lights.FollowsFrames);   // lit, and on no window yet
            Window window = new() { Width = 600, Height = 400, Content = host };
            window.Show();
            Assert.Equal(SystemParameters.ClientAreaAnimation, lights.FollowsFrames);
            host.Visibility = Visibility.Collapsed;   // another view of the song is in front
            Assert.False(lights.FollowsFrames);
            host.Visibility = Visibility.Visible;
            Assert.Equal(SystemParameters.ClientAreaAnimation, lights.FollowsFrames);
            window.Close();   // while the song plays
            Assert.False(lights.FollowsFrames);
        });
    }

    [Fact]
    public void The_lit_wires_stay_out_of_the_cards_and_show_between_them()
    {
        WpfThread.Run(() =>
        {
            (BlockGraphView board, BoardLightsLayer lights, _) = BoardLightsFrameTimeTests.LitBoard(BoardLightsFrameTimeTests.FortyCards());
            RenderTargetBitmap picture = new(1600, 1000, 96, 96, PixelFormats.Pbgra32);
            picture.Render(lights);
            byte[] px = new byte[1600 * 1000 * 4];
            picture.CopyPixels(px, 1600 * 4, 0);
            bool[] card = new bool[1600 * 1000];
            int cardsInView = 0, litInCards = 0;
            for (int i = 0; i < 40; i++)
            {
                if (board.CardRectInView("r" + i) is not { } r) continue;
                Rect near = r;
                near.Inflate(18, 18);   // the glow round a card reaches about 17 pixels out at this level
                Mark(card, near);
                r.Inflate(-3, -3);   // the edge light lies just outside the card; inside it only a wire could draw
                if (r.Width <= 0 || r.Height <= 0 || r.Right <= 0 || r.Bottom <= 0 || r.Left >= 1600 || r.Top >= 1000) continue;
                cardsInView++;
                litInCards += Lit(px, r);
            }

            int litOutside = 0;
            for (int i = 0; i < card.Length; i++)
            {
                if (!card[i] && px[(i * 4) + 3] > 0) litOutside++;
            }

            Assert.True(cardsInView >= 4, $"only {cardsInView} cards in view");
            Assert.Equal(0, litInCards);   // the wires pass under the cards
            Assert.True(litOutside > 200, $"only {litOutside} lit pixels between the cards: the wires are not drawn");
        });
    }

    [Fact]
    public void A_card_dragged_over_a_lit_wire_hides_it_at_its_new_place()
    {
        WpfThread.Run(() =>
        {
            (BlockGraphView board, BoardLightsLayer lights, Grid host) = BoardLightsFrameTimeTests.LitBoard(BoardLightsFrameTimeTests.FortyCards());

            // the cards stand in one row with short wires between them; r2 moves down so the lit wire r1 -> r2 sweeps across open board
            Rect r2 = board.CardRectInView("r2") ?? throw new InvalidOperationException("no card r2");
            board.DragCardForTest("r2", Centre(r2), new Point(150, 680));
            host.UpdateLayout();
            GraphLink link = BlockGraph.From(BoardLightsFrameTimeTests.FortyCards(), BoardLightsFrameTimeTests.Spec).Links.First(l => l.From == "r1" && l.To == "r2");
            Geometry wire = board.LinkCurve(link.From, link.Output, link.To, link.Input) ?? throw new InvalidOperationException("no curve r1 -> r2");
            Point target = board.BoardTransform.Transform(Middle(wire));
            Rect size = board.CardRectInView("r5") ?? throw new InvalidOperationException("no card r5");
            Rect drop = new(target.X - (size.Width / 2), target.Y - (size.Height / 2), size.Width, size.Height);
            Assert.True(Lit(Picture(lights), Inner(drop)) > 0, $"no lit wire at {target} before the card comes: the test proves nothing");

            board.DragCardForTest("r5", Centre(size), target);   // the mouse path of the board, not let go
            host.UpdateLayout();
            Rect after = board.CardRectInView("r5")!.Value;
            Assert.True(after.Contains(target), $"the card did not move onto the wire: {after} against {target}");
            for (int i = 0; i < 40; i++)
            {
                // the glow of a card reaches about 18 px out and lies over its neighbours (as on main): keep every other card further away
                if (i == 5 || board.CardRectInView("r" + i) is not { } other) continue;
                other.Inflate(20, 20);
                Assert.False(other.IntersectsWith(after), $"r5 at {after} lies within 20 px of r{i}");
            }

            Assert.Equal(0, Lit(Picture(lights), Inner(after)));   // the cut-out followed the card: the wire under it is hidden
        });
    }

    // the point halfway along the board's wire curve (one cubic Bezier; the flattened path of an unfilled figure is empty, so it is worked out here)
    private static Point Middle(Geometry wire)
    {
        PathGeometry path = PathGeometry.CreateFromGeometry(wire);
        Assert.True(path.Figures.Count == 1 && path.Figures[0].Segments.Count == 1, "the wire is not one curve");
        Point a = path.Figures[0].StartPoint;
        (Point b, Point c, Point d) = path.Figures[0].Segments[0] switch
        {
            BezierSegment s => (s.Point1, s.Point2, s.Point3),
            PolyBezierSegment p when p.Points.Count == 3 => (p.Points[0], p.Points[1], p.Points[2]),
            var other => throw new InvalidOperationException("the wire is a " + other.GetType().Name),
        };
        return new Point((a.X + (3 * b.X) + (3 * c.X) + d.X) / 8, (a.Y + (3 * b.Y) + (3 * c.Y) + d.Y) / 8);
    }

    private static Point Centre(Rect r) => new(r.X + (r.Width / 2), r.Y + (r.Height / 2));

    private static Rect Inner(Rect r)
    {
        r.Inflate(-3, -3);
        return r;
    }

    private static byte[] Picture(BoardLightsLayer lights)
    {
        RenderTargetBitmap picture = new(1600, 1000, 96, 96, PixelFormats.Pbgra32);
        picture.Render(lights);
        byte[] px = new byte[1600 * 1000 * 4];
        picture.CopyPixels(px, 1600 * 4, 0);
        return px;
    }

    private static void Mark(bool[] mask, Rect r)
    {
        for (int y = Math.Max(0, (int)r.Top); y < Math.Min(1000, (int)Math.Ceiling(r.Bottom)); y++)
        {
            for (int x = Math.Max(0, (int)r.Left); x < Math.Min(1600, (int)Math.Ceiling(r.Right)); x++) mask[(y * 1600) + x] = true;
        }
    }

    private static int Lit(byte[] px, Rect r)
    {
        int n = 0;
        for (int y = Math.Max(0, (int)Math.Ceiling(r.Top)); y < Math.Min(1000, (int)r.Bottom); y++)
        {
            for (int x = Math.Max(0, (int)Math.Ceiling(r.Left)); x < Math.Min(1600, (int)r.Right); x++)
            {
                if (px[(((y * 1600) + x) * 4) + 3] > 0) n++;
            }
        }

        return n;
    }
}
