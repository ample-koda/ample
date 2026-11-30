using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Docs;
using Ample.Language;

namespace Ample.Stairway.Tests;

/// <summary>
/// Koda looks and moves as the web Koda (plan/pet/README.md): the ribbon tail is the web's physics (checked against <c>web/lib/koda-tail.mjs</c> run by node on the same input),
/// the body follows the web's keyframes and timing functions, every emotion draws, and Koda explains a block or the song from the documentation without any assistant.
/// </summary>
public sealed partial class KodaArtTests
{
    private static readonly string[] Emotions = ["neutral", "think", "sad", "happy", "confused", "sleepy", "asking", "surprised"];

    // the same steps in C# and in the web file: a base that moves a little, a turn, a jump of the window, and the time of 60 frames a second
    private static (double Bx, double By, double Rot, double T, double Dx, double Dy) Input(int i) =>
        (124 + (Math.Sin(i / 9.0) * 3), 52 + (Math.Cos(i / 7.0) * 2), 0.05 * Math.Sin(i / 11.0), i * 16.67, i == 40 ? 5 : 0, i == 60 ? -3 : 0);

    private const int Steps = 120;

    [Fact]
    public void The_tail_moves_exactly_as_the_web_tail_for_every_emotion()
    {
        string root = StudioSession.FindAmpleRoot();
        string web = Path.Combine(root, "web", "lib", "koda-tail.mjs");
        if (!File.Exists(web)) return;   // a packaged Studio has no web folder: nothing to compare with
        string script = $$"""
            import { createTail, stepTail, TAILS } from {{System.Text.Json.JsonSerializer.Serialize(new Uri(web).AbsoluteUri)}};
            const out = {};
            for (const e of {{System.Text.Json.JsonSerializer.Serialize(Emotions)}}) {
              const tail = createTail(124, 52);
              let path = '';
              for (let i = 0; i < {{Steps}}; i++) {
                const step = { bx: 124 + Math.sin(i / 9) * 3, by: 52 + Math.cos(i / 7) * 2, rot: 0.05 * Math.sin(i / 11), t: i * 16.67 };
                path = stepTail(tail, { ...step, dx: i === 40 ? 5 : 0, dy: i === 60 ? -3 : 0, cfg: TAILS[e], still: false });
              }
              out[e] = path;
            }
            console.log(JSON.stringify(out));
            """;
        string file = Path.Combine(Path.GetTempPath(), "koda-tail-parity-" + Guid.NewGuid().ToString("N")[..8] + ".mjs");
        File.WriteAllText(file, script);
        try
        {
            ProcessStartInfo start = new("node") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            start.ArgumentList.Add(file);
            using Process node = Process.Start(start)!;
            string output = node.StandardOutput.ReadToEnd();
            node.WaitForExit(30000);
            Assert.Equal(0, node.ExitCode);
            Dictionary<string, string> paths = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(output)!;
            foreach (string emotion in Emotions)
            {
                KodaTail tail = new(124, 52);
                for (int i = 0; i < Steps; i++)
                {
                    (double bx, double by, double rot, double t, double dx, double dy) = Input(i);
                    tail.Step(bx, by, rot, t, dx, dy, KodaTail.Shapes[emotion], still: false);
                }

                double[] mine = Numbers(tail.OutlinePath());
                double[] theirs = Numbers(paths[emotion]);
                Assert.Equal(theirs.Length, mine.Length);
                for (int k = 0; k < mine.Length; k++) Assert.True(Math.Abs(mine[k] - theirs[k]) <= 0.11, $"{emotion}: number {k} is {mine[k]}, the web has {theirs[k]}");
            }
        }
        finally
        {
            File.Delete(file);
        }
    }

    [Fact]
    public void The_power_of_a_middle_model_leaves_the_tail_shape_as_the_table_has_it_and_reduced_motion_has_no_wave()
    {
        Assert.Equal(KodaTail.Shapes["think"], KodaTail.ShapeOf("think", 0.5));
        Assert.Equal(KodaTail.Shapes["neutral"], KodaTail.ShapeOf("no such emotion", 0.5));
        KodaTail a = new(124, 52), b = new(124, 52);
        for (int i = 0; i < 60; i++)
        {
            a.Step(124, 52, 0, i * 16.67, 0, 0, KodaTail.Shapes["excited"], still: true);
            b.Step(124, 52, 0, (i * 16.67) + 500, 0, 0, KodaTail.Shapes["excited"], still: true);
        }

        Assert.Equal(a.OutlinePath(), b.OutlinePath());   // without the wave the time does not matter
    }

    [Theory]
    [InlineData(0.5, 0.8024)]   // CSS ease at the middle
    [InlineData(0.25, 0.4094)]
    [InlineData(0.0, 0.0)]
    [InlineData(1.0, 1.0)]
    public void Css_ease_is_solved_as_a_browser_does(double t, double expected) => Assert.Equal(expected, CubicBezier.Ease.At(t), 3);

    [Fact]
    public void The_body_follows_the_web_keyframes()
    {
        KodaPose start = KodaMotion.Body("neutral", 0);
        Assert.Equal((0.0, 1.03, 0.97), (start.Ty, start.Sx, start.Sy));
        KodaPose top = KodaMotion.Body("neutral", 1.2);   // half of koda-bob's 2.4 s
        Assert.Equal(-9, top.Ty, 6);
        Assert.Equal(0.98, top.Sx, 6);
        Assert.Equal(-22, KodaMotion.Body("happy", 0.35).Ty, 6);   // koda-bounce at 35 %
        Assert.Equal(6, KodaMotion.Body("confused", 0.8).Rot, 6);   // koda-tilt at 50 %
        Assert.Equal(7, KodaMotion.Body("sleepy", 3.6 * 0.5).Rot, 6);   // koda-nod holds between 45 and 55 %
        Assert.Equal(start, KodaMotion.Body("neutral", 1.2, still: true));   // reduced motion stands still
        Assert.Equal(0.08, KodaMotion.Blink(3.8 * 0.96), 6);
        Assert.Equal(1, KodaMotion.Blink(1.0), 6);
        Assert.Equal(-16, KodaMotion.Hop(0.2), 6);
        Assert.Equal(-16, KodaMotion.Hop(0.6, 0.4), 6);   // the second head, 0.4 s later
        Matrix m = KodaView.BodyMatrix("neutral", 0, still: false);
        Point origin = m.Transform(new Point(KodaMotion.OriginX, KodaMotion.OriginY));
        Assert.Equal((130.0, 214.0), (Math.Round(origin.X, 6), Math.Round(origin.Y, 6)));   // the body squashes around the web's transform-origin
    }

    [Fact]
    public void Every_emotion_draws_in_the_web_size_without_an_error() => OnSta(() =>
    {
        foreach (KodaEmotion emotion in Enum.GetValues<KodaEmotion>())
        {
            KodaView koda = new() { Emotion = emotion };
            koda.Measure(new Size(koda.Width, koda.Height));
            koda.Arrange(new Rect(0, 0, koda.Width, koda.Height));
            koda.Freeze(2.5);
            RenderTargetBitmap picture = new((int)koda.Width, (int)Math.Ceiling(koda.Height), 96, 96, PixelFormats.Pbgra32);
            picture.Render(koda);
            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            int teal = 0;
            for (int i = 0; i < pixels.Length; i += 4) if (pixels[i + 1] > 180 && pixels[i + 2] < 60 && pixels[i + 3] > 200) teal++;   // BGRA: much green, little red
            Assert.True(teal > 500, $"{emotion}: only {teal} teal pixels");
            Assert.False(koda.Animating);   // never shown: the frame loop does not run
        }

        Assert.Equal(150, new KodaView().Width);
    });

    [Fact]
    public void Koda_explains_a_block_from_the_documentation_and_the_song_without_an_assistant()
    {
        SpecData spec = SpecRoot.At(StudioSession.FindAmpleRoot()).LoadSpecData();
        string text = File.ReadAllText(Path.Combine(StudioSession.FindAmpleRoot(), "docs", "clientside-preview", "demo", "advanced", "sequencer.amplet"));
        AmpleDocument song = Parser.Parse(text, spec);
        KodaLocalAnswer mix = KodaExplain.Local(new KodaSubject("song.amplet", "mix", string.Empty), song, spec)!;
        Assert.StartsWith("mix is a ", mix.Title, StringComparison.Ordinal);
        Assert.Contains("It reads from sq, space.", mix.Text, StringComparison.Ordinal);
        Assert.Contains("It feeds master.", mix.Text, StringComparison.Ordinal);
        Assert.Contains(spec.Templates["mixer"].Description, mix.Text, StringComparison.Ordinal);
        KodaLocalAnswer reverb = KodaExplain.Local(new KodaSubject("song.amplet", "space", string.Empty), song, spec)!;
        Assert.Contains("mix (25)", reverb.More, StringComparison.Ordinal);   // a written parameter with its documentation
        KodaLocalAnswer inside = KodaExplain.Local(new KodaSubject("song.amplet", string.Empty, "mix 25"), song, spec)!;
        Assert.Equal("This is in space", inside.Title);
        KodaLocalAnswer whole = KodaExplain.Local(new KodaSubject("song.amplet", string.Empty, string.Empty), song, spec)!;
        Assert.Equal("The song Local sequencer preview", whole.Title);
        Assert.Contains("Tempo: 104 BPM.", whole.Text, StringComparison.Ordinal);
        Assert.Null(KodaExplain.Local(new KodaSubject("song.amplet", string.Empty, "text that is not in the song"), song, spec));
        Assert.Null(KodaExplain.Local(new KodaSubject(string.Empty, string.Empty, string.Empty), null, spec));
    }

    private static double[] Numbers(string path) => [.. NumberPattern().Matches(path).Select(m => double.Parse(m.Value, CultureInfo.InvariantCulture))];

    [GeneratedRegex(@"-?\d+(\.\d+)?")]
    private static partial Regex NumberPattern();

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
