using System.Diagnostics;
using System.IO;
using System.Windows;

namespace Ample.Stairway.Tests;

/// <summary>
/// The lines of Koda to what Koda looks at (<c>web/lib/koda-strand.mjs</c>, <c>web/app/koda-gaze.js</c>): the cord is the web's spring, the end is the web's nearest point,
/// and the lines live and fade as on the web.
/// </summary>
public sealed class KodaGazeTests
{
    [Fact]
    public void The_cord_sways_exactly_as_the_web_cord_and_ends_where_the_web_ends_it()
    {
        string web = Path.Combine(StudioSession.FindAmpleRoot(), "web", "lib", "koda-strand.mjs");
        if (!File.Exists(web)) return;   // a packaged Studio has no web folder
        string script = $$"""
            import { newStrand, stepStrand, nearestOnRect } from {{System.Text.Json.JsonSerializer.Serialize(new Uri(web).AbsoluteUri)}};
            const s = newStrand({ x: 900, y: 600 }, { x: 300, y: 200 });
            const out = [];
            for (let i = 0; i < 90; i++) {
              const a = { x: 900 + Math.sin(i / 6) * 20, y: 600 }, b = { x: 300, y: 200 + (i > 45 ? 80 : 0) };
              stepStrand(s, a, b, 16 + (i % 3), i % 2 ? 0.2 : 0.12);
              out.push(s.x, s.y);
            }
            const r = { left: 100, top: 100, right: 300, bottom: 160 };
            for (const p of [{ x: 900, y: 600 }, { x: 0, y: 130 }, { x: 200, y: 10 }, { x: 200, y: 130 }]) { const q = nearestOnRect(r, p); out.push(q.x, q.y); }
            const row = { left: 0, top: 100, right: 600, bottom: 120 };
            const q = nearestOnRect(row, { x: 300, y: 900 }); out.push(q.x, q.y);
            console.log(JSON.stringify(out));
            """;
        string file = Path.Combine(Path.GetTempPath(), "koda-strand-parity-" + Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, script);
        try
        {
            ProcessStartInfo start = new("node") { RedirectStandardOutput = true, UseShellExecute = false };
            start.ArgumentList.Add(file);
            using Process node = Process.Start(start)!;
            double[] theirs = System.Text.Json.JsonSerializer.Deserialize<double[]>(node.StandardOutput.ReadToEnd())!;
            node.WaitForExit(30000);
            List<double> mine = [];
            KodaStrand s = new(new Point(900, 600), new Point(300, 200));
            for (int i = 0; i < 90; i++)
            {
                Point a = new(900 + (Math.Sin(i / 6.0) * 20), 600), b = new(300, 200 + (i > 45 ? 80 : 0));
                s.Step(a, b, 16 + (i % 3), i % 2 == 1 ? 0.2 : 0.12);
                mine.Add(s.X);
                mine.Add(s.Y);
            }

            Rect r = new(100, 100, 200, 60);
            foreach (Point p in new[] { new Point(900, 600), new Point(0, 130), new Point(200, 10), new Point(200, 130) })
            {
                Point q = KodaStrand.NearestOnRect(r, p);
                mine.Add(q.X);
                mine.Add(q.Y);
            }

            Point onRow = KodaStrand.NearestOnRect(new Rect(0, 100, 600, 20), new Point(300, 900));
            mine.Add(onRow.X);
            mine.Add(onRow.Y);
            Assert.Equal(theirs.Length, mine.Count);
            for (int i = 0; i < mine.Count; i++) Assert.True(Math.Abs(mine[i] - theirs[i]) < 1e-9, $"number {i} is {mine[i]}, the web has {theirs[i]}");
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Theory]
    [InlineData("ample_block bass", "bass")]
    [InlineData("reading bass, then lead.", "bass,lead")]
    [InlineData("sub-bass and bass2", "")]
    [InlineData("the mix bus", "")]
    public void Only_a_name_that_stands_alone_is_a_block_koda_glances_at(string text, string expected) =>
        Assert.Equal(expected, string.Join(",", KodaStrand.NamedBlocks(text, ["bass", "lead", "mixer"])));

    [Fact]
    public void A_look_stays_while_koda_looks_and_fades_after_it_and_a_glance_fades_by_itself() => OnSta(() =>
    {
        KodaGaze gaze = new() { Head = () => new Point(900, 600) };
        bool looking = true;
        gaze.Look(() => new Rect(100, 100, 200, 60), () => looking);
        for (int i = 0; i < 30; i++) gaze.Advance(16);
        (string kind, Point from, Point to, double opacity) = Assert.Single(gaze.Drawn);
        Assert.Equal(("look", new Point(900, 600), new Point(200, 160)), (kind, from, to));   // from the head to the middle of the side of the card that faces it (here the bottom)
        Assert.Equal(1, opacity, 6);
        looking = false;
        for (int i = 0; i < 40; i++) gaze.Advance(16);
        Assert.Equal(0, gaze.Count);   // faded in 450 ms and gone

        for (int i = 0; i < 9; i++) gaze.Glance(() => new Rect(i * 10, 0, 50, 20), lifeMs: 300);
        Assert.Equal(6, gaze.Count);   // a few at a time, never a web of lines
        for (int i = 0; i < 60; i++) gaze.Advance(16);
        Assert.Equal(0, gaze.Count);   // 300 ms of life, then 500 ms to fade

        gaze.Look(() => null, () => true);   // the thing is out of sight: the line waits, unseen
        for (int i = 0; i < 10; i++) gaze.Advance(16);
        Assert.Empty(gaze.Drawn);
        Assert.Equal(1, gaze.Count);
        gaze.Clear();
        for (int i = 0; i < 40; i++) gaze.Advance(16);
        Assert.Equal(0, gaze.Count);
    });

    private static void OnSta(Action body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try { body(); }
            catch (Exception exception) { failure = exception; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new InvalidOperationException("The check on the STA thread failed.", failure);
    }
}
