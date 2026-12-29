using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Storage.Projects;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The mixer and the lanes at the heights a small screen gives (2026-12-23: a strip lower than 156 px drew a box of a negative height and the whole view broke; the names, the pan and the
/// faders were cut off, while every test that clicked was green). These measure what is drawn. MIXER_SHOTS=folder keeps the pictures.
/// </summary>
[Collection(WorkflowAlone.Name)]
public sealed class MixerHeightTests : IDisposable
{
    private const string LongName = "a_very_long_name_for_one_channel";

    // the height of the three parts together in the window of the first start: 1280 x 820 and 1366 x 768
    private const double LanesAt820 = 589, LanesAt768 = 537;

    private readonly string folder = Path.Combine(Path.GetTempPath(), "ample-mixerheight-" + Guid.NewGuid().ToString("N")[..8]);

    public void Dispose()
    {
        StudioBehaviour.Attach(null);
        KeyMap.ActiveProfile = KeyMap.ProfileVisualStudio;
        SongDocument.Lanes = new LanesLayout();
        if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
    }

    private static readonly int[] Counts = [3, 20];

    [Fact]
    public void Strips_of_one_instrument_have_names_that_tell_them_apart() => WpfThread.Run(() =>
    {
        const string song = "composition \"t\" { ample 4  tempo 120  master-seed 1 }\n\nsynth lead {\n}\nsynth bass {\n}\nreverb space {\n  from lead.audio -> audio\n}\n"
            + "reverb hall {\n  from bass.audio -> audio\n}\nsequencer sq at 1 for 2 {\n  lanes lane1=low lane2=high\n}\n"
            + "mixer mix {\n  from lead.audio -> audio1\n  from space.audio -> audio2\n  from hall.audio -> audio3\n"
            + "  from sq.lane1 -> audio4\n  from sq.lane2 -> audio5\n}\nmaster out {\n  from mix.audio -> audio\n}\n";
        Ample.Language.SpecData spec = Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();
        MixerView view = new() { Spec = spec };
        view.Show(Ample.Language.Parser.Parse(song, spec));
        Assert.Equal(["lead", "space", "bass", "sq lane1", "sq lane2"], view.StripLabels.Take(5));
        Assert.Equal(["lead", "lead", "bass", "sq", "sq"], view.StripPlaces.Take(5).Select(s => s.Title));   // the name that finds it stays that of the instrument
    });

    public static TheoryData<double> Heights => [0, 1, 12, 90, 128, 155, 156, 195, 196, 400];

    [Theory]
    [MemberData(nameof(Heights))]
    public void Every_box_of_a_strip_can_be_drawn_and_lies_in_the_strip_from_the_least_height_on(double height)
    {
        MixerStripPlan plan = new(height);
        foreach (bool master in new[] { false, true })
        {
            List<(string Name, StripBox Box)> boxes = [.. plan.Boxes(master)];
            Assert.All(boxes, b => Assert.True(b.Box is { X: >= 0, Y: >= 0, Width: >= 0, Height: >= 0 }, $"{b.Name} at {height}: {b.Box}"));
            if (height < MixerStripPlan.LeastHeight) continue;
            Assert.All(boxes, b => Assert.True(b.Box.Right <= MixerStripPlan.StripWidth && b.Box.Bottom <= height && b.Box.Width >= 8 && b.Box.Height >= 8, $"{b.Name} at {height}: {b.Box}"));
            for (int i = 0; i < boxes.Count; i++)
            {
                for (int k = i + 1; k < boxes.Count; k++)
                {
                    // the button that clears the solos stands in the meter of a high master, as it always did
                    if (!plan.Low && boxes[i].Name == "meter" && boxes[k].Name == "clear solo") continue;
                    StripBox a = boxes[i].Box, b = boxes[k].Box;
                    double wide = Math.Min(a.Right, b.Right) - Math.Max(a.X, b.X), high = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Y, b.Y);
                    Assert.False(wide > 0 && high > 2, $"{boxes[i].Name} and {boxes[k].Name} lie over each other at {height}");
                }
            }
        }
    }

    [Theory]
    [InlineData(100, 112)]
    [InlineData(130, 112)]
    [InlineData(183, 112)]
    [InlineData(280, 112)]
    [InlineData(300, 230)]
    [InlineData(700, 112)]
    public void The_strips_keep_their_height_and_nothing_stays_empty(double room, double effects)
    {
        (double strips, double under) = MixerStripPlan.Share(room, effects);
        Assert.True(strips >= MixerStripPlan.LeastHeight);
        Assert.True(under >= effects);
        Assert.True(strips + under >= room - 0.001);
        if (strips + under > room + 0.001) Assert.Equal(effects, under, 3);   // it scrolls only for what does not fit
        if (room >= 400) Assert.Equal(room - MixerStripPlan.EffectsHeight, strips, 3);   // a high mixer is as it was
    }

    [Theory]
    [InlineData(LanesAt820)]
    [InlineData(LanesAt768)]
    [InlineData(900)]
    [InlineData(420)]
    public void The_start_gives_whole_strips_whole_rows_and_three_lines(double height)
    {
        double room = height - 10;
        (double playlist, double rack, double mixer) = new LanesLayout().Start(room, SongRackView.RowHeight, 36);
        Assert.Equal(room, playlist + rack + mixer, 3);
        Assert.True(mixer >= MixerStripPlan.LeastHeight + 2, $"the mixer has {mixer}");
        Assert.Equal(0, (rack - 36) % SongRackView.RowHeight, 3);
        if (height < LanesAt768) return;   // test-pattern-ok: a lower window promises only the whole strips and rows checked above
        Assert.True(rack >= 36 + (5 * SongRackView.RowHeight), $"the rack has {rack}");
        Assert.True(playlist >= 218, $"the playlist has {playlist}");
    }

    [Fact]
    public void Heights_that_a_person_chose_are_not_the_ones_of_the_start()
    {
        LanesLayout lanes = new();
        Assert.True(lanes.IsStart);
        lanes.MixerShare = 0.5;
        lanes.Normalize();
        Assert.False(lanes.IsStart);
        Assert.Equal(0.5, lanes.MixerShare);
    }

    [Theory]
    [MemberData(nameof(Heights))]
    public void The_mixer_draws_at_any_height(double height) => WpfThread.Run(() =>
    {
        foreach (int count in Counts)
        {
            MixerView mixer = new() { Spec = Spec };
            mixer.Show(Ample.Language.Parser.Parse(Song(count), Spec));
            mixer.SetMasterLevel(0.5f);
            Place(mixer, 1900, height);
            if (height >= 1) new RenderTargetBitmap(1900, (int)Math.Ceiling(height), 96, 96, PixelFormats.Pbgra32).Render(mixer);
            if (height >= MixerStripPlan.LeastHeight) Whole(mixer);
        }
    });

    [Theory]
    [InlineData(100)]
    [InlineData(512)]
    public void A_mixer_with_many_inputs_draws_every_strip_and_does_not_break(int count) => WpfThread.Run(() =>
    {
        List<string> names = [.. Enumerable.Range(1, count).Select(i => "part" + i)];
        string song = "composition \"many\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n"
            + string.Concat(names.Select(n => $"synth {n} {{\n  from riff.notes -> notes\n}}\n\n"))
            + $"mixer mix {{\n  inputs {count}\n" + string.Concat(names.Select((f, i) => $"  from {f}.audio -> audio{i + 1}\n")) + "}\n\nmaster out {\n  from mix.audio -> audio\n}\n";
        MixerView mixer = new() { Spec = Spec };
        mixer.Show(Ample.Language.Parser.Parse(song, Spec));
        mixer.SetMasterLevel(0.5f);
        Place(mixer, 1900, 400);
        new RenderTargetBitmap(1900, 400, 96, 96, PixelFormats.Pbgra32).Render(mixer);
        // a strip for every input, or one for its group when there are many (ManyLinesViewTests draws them all open)
        int inputs = mixer.LanesInView.Count + mixer.FoldStrips.Sum(f => f.Inputs);
        Assert.True(inputs == count, $"{inputs} inputs have a place, of {count}");
    });

    [Theory]
    [InlineData("start", 1280, LanesAt820)]
    [InlineData("start", 1366, LanesAt768)]
    [InlineData("3", 1280, LanesAt820)]
    [InlineData("20", 1280, LanesAt820)]
    [InlineData("20", 1366, LanesAt768)]
    public async Task The_lanes_at_the_size_of_the_first_start_cut_nothing_off(string what, double width, double height)
    {
        using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), StudioSession.FindAmpleRoot());
        string text = what == "start" ? SongTemplates.Text(SongTemplates.BeatId, "song", SongTemplates.Find(SongTemplates.BeatId).Tempo, 1)
            : Song(int.Parse(what, System.Globalization.CultureInfo.InvariantCulture));
        WpfThread.Run(() =>
        {
            // the first check starts in the constructor: without the context of this thread it goes on beside it, and stops before the mixer and the playlist are made
            SynchronizationContext.SetSynchronizationContext(new System.Windows.Threading.DispatcherSynchronizationContext(System.Windows.Threading.Dispatcher.CurrentDispatcher));
            StudioBehaviour.Attach(new StudioSettings());
            StudioBehaviour.Choose(Workflow.Nectar);
            SongDocument.Lanes = new LanesLayout();
            SongDocument doc = new(session, Path.Combine(folder, "project", "height.amplet"), text) { Width = width, Height = height + 40 };
            Window window = new() { SizeToContent = SizeToContent.WidthAndHeight, Content = doc, ShowActivated = false };
            window.Show();
            try
            {
                WpfThread.PumpUntil(() => doc.Parsed is not null && doc.ViewsAreCurrent, 0, 60_000);
                doc.ApplyLayout();
                Drawn(window);
                doc.Height += height - doc.LanesHeight;   // the three parts have the height they have in the window of the Studio
                Drawn(window);
                Drawn(window);
                Assert.Equal(height, doc.LanesHeight, 1);

                if (Environment.GetEnvironmentVariable("MIXER_SHOTS") is { Length: > 0 } shots) Keep(doc, Path.Combine(shots, $"lanes-{width}-{height}-{what}.png"));
                MixerPage page = Find<MixerPage>(doc).Single();
                MixerView mixer = Find<MixerView>(page).Single();
                Whole(mixer);
                Assert.True(mixer.ActualHeight >= MixerStripPlan.LeastHeight && mixer.ActualHeight <= page.ViewportHeight + 0.5, $"the strips are {mixer.ActualHeight} high in {page.ViewportHeight}");
                Assert.True(page.ExtentHeight >= page.ViewportHeight - 0.5, "the bottom of the mixer is empty");

                SongRackView rack = Find<SongRackView>(doc).Single();
                ScrollViewer around = Up<ScrollViewer>(rack);
                // on the smallest screen a song with more mixers gives one row of the rack to the choice of the mixer, so that the strips stay whole
                int rows = mixer.HasChoice && height < LanesAt820 ? 4 : 5;
                Assert.True(around.ViewportHeight >= (rows * SongRackView.RowHeight) - 0.5, $"the rack shows {around.ViewportHeight} px");
                double part = around.ViewportHeight % SongRackView.RowHeight;
                Assert.True(part < 1.5 || part > SongRackView.RowHeight - 0.5, $"a row of the rack is cut off at {part} px");
                Assert.True(Find<PlaylistView>(doc).Single().ActualHeight >= 40 + (2 * 22) + (3 * 36) - 0.5, "the playlist shows fewer than three lines");
            }
            finally
            {
                window.Close();
            }
        });
    }

    [Theory]
    [InlineData(5)]
    [InlineData(12)]
    public void The_roll_and_a_wave_draw_in_a_place_lower_than_their_ruler(double height) => WpfThread.Run(() =>
    {
        Place(new PianoRollView(), 400, height);
        Place(new Controls.FaderControl(), 36, height);
    });

    // every fault in the message, not only the first five
    private static void Whole(MixerView mixer)
    {
        List<string> wrong = Faults(mixer);
        Assert.True(wrong.Count == 0, $"{mixer.ActualHeight} px high: {string.Join("; ", wrong)}");
    }

    // what of the text of the mixer lies outside its strip or over another text, in words
    private static List<string> Faults(MixerView mixer)
    {
        List<string> wrong = [];
        List<(int Strip, Rect Box, string Text)> texts = [];
        List<(string Title, double Left, bool Master)> strips = [.. mixer.StripPlaces];
        void Walk(Drawing drawing, Matrix to)
        {
            if (drawing is DrawingGroup group)
            {
                if (group.Transform is { } t) to = t.Value * to;
                foreach (Drawing child in group.Children) Walk(child, to);
                return;
            }

            if (drawing is not GlyphRunDrawing run) return;
            // the outline of the letters: Bounds is a pixel wider on every side, and a text such as "-60" is drawn in two parts, which then lie over each other
            Rect ink = run.GlyphRun.BuildGeometry().Bounds;
            if (ink.IsEmpty) return;   // spaces
            Rect box = Rect.Transform(ink, to);
            string text = run.GlyphRun.Characters is { Count: > 0 } letters ? new([.. letters]) : "…";
            int strip = strips.FindLastIndex(s => s.Left <= box.Left + 1);
            if (strip < 0 || box.Right > strips[strip].Left + MixerStripPlan.StripWidth + 0.5) wrong.Add($"\"{text}\" lies outside its strip: {box}");
            else texts.Add((strip, box, text));
            if (box.Top < -0.5 || box.Bottom > mixer.ActualHeight + 0.5) wrong.Add($"\"{text}\" is cut off: {box} in {mixer.ActualHeight}");
        }

        Assert.True(strips.Count > 1, "no strips");
        Walk(VisualTreeHelper.GetDrawing(mixer), Matrix.Identity);
        Assert.NotEmpty(texts);
        for (int i = 0; i < texts.Count; i++)
        {
            for (int k = i + 1; k < texts.Count; k++)
            {
                if (texts[i].Strip != texts[k].Strip) continue;
                Rect both = Rect.Intersect(texts[i].Box, texts[k].Box);
                if (!both.IsEmpty && both.Width > 0.5 && both.Height > 0.5) wrong.Add($"\"{texts[i].Text}\" lies over \"{texts[k].Text}\"");
            }
        }

        return wrong;
    }

    private static void Place(FrameworkElement view, double width, double height)
    {
        view.Width = width;
        view.Height = height;
        view.Measure(new Size(width, height));
        view.Arrange(new Rect(0, 0, width, height));
        view.UpdateLayout();
    }

    private static void Drawn(Window window)
    {
        window.UpdateLayout();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle);
    }

    private static void Keep(FrameworkElement view, string file)
    {
        RenderTargetBitmap picture = new((int)view.ActualWidth, (int)view.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(view);
        PngBitmapEncoder encoder = new();
        encoder.Frames.Add(BitmapFrame.Create(picture));
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        using FileStream stream = File.Create(file);
        encoder.Save(stream);
    }

    private static IEnumerable<T> Find<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            DependencyObject child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (T inner in Find<T>(child)) yield return inner;
        }
    }

    private static T Up<T>(DependencyObject from)
        where T : DependencyObject
    {
        DependencyObject? at = VisualTreeHelper.GetParent(from);
        while (at is not null and not T) at = VisualTreeHelper.GetParent(at);
        return Assert.IsAssignableFrom<T>(at);
    }

    private static readonly Ample.Language.SpecData Spec = global::Ample.Docs.SpecRoot.At(global::Ample.Testing.RepoRoot.Folder).LoadSpecData();

    // a song with this many inputs on two mixers, and one very long name
    private static string Song(int count)
    {
        List<string> names = [.. Enumerable.Range(1, count).Select(i => i == 1 ? LongName : "part" + i)];
        int first = Math.Min(count, 12);
        string Mixer(string name, IEnumerable<string> from) => $"mixer {name} {{\n  inputs 16\n" + string.Concat(from.Select((f, i) => $"  from {f}.audio -> audio{i + 1}\n")) + "}\n\n";
        return "composition \"heights\" { ample 4  tempo 120  master-seed 1 }\n\nmidi-clip riff at 1 for 4 {\n  notes \"1:0:1:60:100\"\n}\n\n"
            + string.Concat(names.Select(n => $"synth {n} {{\n  from riff.notes -> notes\n}}\n\n"))
            + (count > first ? Mixer("side", names.Skip(first)) : string.Empty)
            + Mixer("mix", count > first ? names.Take(first).Append("side") : names)
            + "master out {\n  from mix.audio -> audio\n}\n";
    }
}
