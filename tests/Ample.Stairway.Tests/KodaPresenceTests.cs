using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Ample.Stairway.Tests;

/// <summary>R3: muted Koda (the tape, its question and its peel), Koda at the edge (the web's presence rules), and the four other emotions.</summary>
public sealed class KodaPresenceTests
{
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
        if (failure is not null) throw new InvalidOperationException("STA body failed", failure);
    }

    [Fact]
    public void The_presence_follows_the_rules_of_the_web()
    {
        KodaPresence p = KodaPresence.Initial(hidden: false, muted: false);
        Assert.True(p.MayOpenBubble);
        p = p.Hide();
        Assert.Equal(KodaPlace.Hiding, p.Place);
        Assert.Equal(KodaPlace.Hidden, p.Hid().Place);
        Assert.Equal(KodaPlace.Peeking, p.Ready().Hid().Place);   // something waits: it peeks when the slide ends
        Assert.Equal(KodaPlace.Peeking, p.Hid().Ready().Place);   // or as soon as something comes
        Assert.Equal(KodaPlace.Appearing, p.Hid().Show().Place);
        Assert.Equal(KodaPlace.Visible, p.Hid().Show().Appeared().Place);
        Assert.Equal(KodaPlace.Visible, KodaPresence.Initial(false, false).Show().Place);   // show from visible changes nothing
        Assert.False((KodaPresence.Initial(false, false) with { Muted = true }).MayOpenBubble);
        Assert.True(KodaPresence.Initial(hidden: true, muted: false).AtEdge);
        Assert.Equal((0.0, 1.0, 0.72), (KodaPresence.Initial(false, false).Push(1), KodaPresence.Initial(true, false).Push(0), KodaPresence.Initial(true, false).Ready().Push(0)));
    }

    [Fact]
    public void The_tape_asks_then_peels_with_the_web_keyframes()
    {
        Assert.Equal(new KodaTape.Frame(1, 0, 0, 0), KodaTape.At(muted: true, double.PositiveInfinity, double.PositiveInfinity, still: false));
        Assert.Equal(-14, KodaTape.At(true, KodaTape.AskSeconds * 0.4, double.PositiveInfinity, false).Rot, 6);   // k-tape-ask at 40 %
        Assert.Equal(-2, KodaTape.At(true, KodaTape.AskSeconds * 0.4, double.PositiveInfinity, false).Ty, 6);
        Assert.Equal(0, KodaTape.At(true, KodaTape.AskWindowSeconds + 0.1, double.PositiveInfinity, false).Rot, 6);   // the question is over
        Assert.Equal(-12, KodaTape.At(true, 1, double.PositiveInfinity, still: true).Rot, 6);   // reduced motion: the lifted corner, still
        KodaTape.Frame mid = KodaTape.At(false, double.PositiveInfinity, KodaTape.PeelSeconds * 0.35, false);
        Assert.Equal((1.0, -38.0, -2.0, -4.0), (Math.Round(mid.Opacity, 6), Math.Round(mid.Rot, 6), Math.Round(mid.Tx, 6), Math.Round(mid.Ty, 6)));
        Assert.Equal(0, KodaTape.At(false, double.PositiveInfinity, KodaTape.PeelSeconds, false).Opacity);   // peeled and gone
        Assert.Equal(0, KodaTape.At(false, double.PositiveInfinity, double.PositiveInfinity, false).Opacity);   // not muted: no tape
        Assert.True(KodaTape.PressPeels(1));
        Assert.False(KodaTape.PressPeels(KodaTape.AskWindowSeconds));
        Assert.False(KodaTape.PressPeels(double.PositiveInfinity));
    }

    [Fact]
    public void The_numbers_of_the_tape_are_the_ones_of_the_web_file()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "web"))) dir = Path.GetDirectoryName(dir);
        Assert.NotNull(dir);
        string css = File.ReadAllText(Path.Combine(dir, "web", "styles", "koda-layer.css"));
        Assert.Contains("tape-ask .tapeflap{animation:k-tape-ask .9s", css, StringComparison.Ordinal);
        Assert.Contains("tape-peel .tapeflap{animation:k-tape-peel .7s", css, StringComparison.Ordinal);
        Assert.Contains("40%{transform:rotate(-14deg) translateY(-2px)}", css, StringComparison.Ordinal);
        Assert.Contains("35%{transform:rotate(-38deg) translate(-2px,-4px)", css, StringComparison.Ordinal);
        Assert.Contains("4200", File.ReadAllText(Path.Combine(dir, "web", "app", "koda.js")), StringComparison.Ordinal);
    }

    [Fact]
    public void The_new_emotions_have_their_web_names_and_moves()
    {
        Assert.Equal(["excited", "love", "angry", "shy"], new[] { KodaEmotion.Excited, KodaEmotion.InLove, KodaEmotion.Grumpy, KodaEmotion.Shy }.Select(KodaMood.WebName));
        Assert.Equal(-32, KodaMotion.Body("excited", 0.55 * 0.4).Ty, 6);   // koda-hop2 at 40 %
        Assert.Equal(5, KodaMotion.Body("love", 1.1).Rot, 6);   // koda-sway at 50 %
        Assert.Equal(1.6, KodaMotion.Body("angry", 0.07).Tx, 6);   // koda-shake at 50 %
        Assert.Equal(11, KodaMotion.Body("shy", 1.5).Rot, 6);   // koda-shy at 50 %
    }

    [Fact]
    public void A_muted_Koda_draws_the_tape_and_the_mute_mark() => OnSta(() =>
    {
        int Count(bool muted)
        {
            KodaView koda = new() { Emotion = KodaEmotion.Rest, Muted = muted };
            koda.Measure(new Size(koda.Width, koda.Height));
            koda.Arrange(new Rect(0, 0, koda.Width, koda.Height));
            koda.Freeze(1);
            RenderTargetBitmap picture = new((int)koda.Width, (int)Math.Ceiling(koda.Height), 96, 96, PixelFormats.Pbgra32);
            picture.Render(koda);
            byte[] pixels = new byte[picture.PixelWidth * picture.PixelHeight * 4];
            picture.CopyPixels(pixels, picture.PixelWidth * 4, 0);
            int tape = 0;
            for (int i = 0; i < pixels.Length; i += 4) if (pixels[i + 3] > 200 && pixels[i + 2] > 190 && pixels[i + 1] > 180 && pixels[i] > 150 && pixels[i] < 200) tape++;   // the beige of the tape
            return tape;
        }

        Assert.True(Count(true) > 40, "the tape shows on a muted Koda");
        Assert.True(Count(false) < 5, "no tape when Koda may speak");
    });

    [Fact]
    public void A_draft_that_is_ready_makes_Koda_excited()
    {
        AssistantTask ready = new("t", "ready", "p", "Done.", string.Empty, string.Empty, true, [], [new AssistantChange("song.amplet", "modified", 1, 0, string.Empty, string.Empty)], [], 0);
        Assert.Equal(KodaEmotion.Excited, KodaMood.For(ready, false));
        Assert.Equal(KodaEmotion.Happy, KodaMood.For(ready with { Changes = [] }, false));
    }
}
