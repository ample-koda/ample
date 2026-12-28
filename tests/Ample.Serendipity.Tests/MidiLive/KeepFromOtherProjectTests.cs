using System.IO;
using System.Windows.Threading;
using Ample.Serendipity.MidiLive;

namespace Ample.Serendipity.Tests.MidiLive;

/// <summary>Keep of a take that was played on an instrument of another project: its effects and its files come along. No window is shown.</summary>
public sealed class KeepFromOtherProjectTests : IDisposable
{
    private const string Own = "ample 3\n\ngm lead {\n  program 6\n}\n";
    private const string Far = "ample 3\n\nsampler keys {\n  file sounds/hit.wav\n}\n\nreverb room {\n  from keys.audio -> audio\n}\n\nmaster master {\n  from room.audio -> audio\n}\n";
    private readonly string far = Directory.CreateTempSubdirectory("ample-keep-far-").FullName;
    private readonly string own = Path.Combine(Path.GetTempPath(), "ample-keep-own-" + Guid.NewGuid().ToString("N")[..8]);

    public KeepFromOtherProjectTests()
    {
        Put(far, ".ample/project.json", "{}");
        Put(far, "x.amplet", Far);
        Put(far, "sounds/hit.wav", "one");
    }

    public void Dispose()
    {
        foreach (string folder in new[] { far, own })
        {
            try
            {
                Directory.Delete(folder, true);
            }
            catch (IOException)
            {
                // the session writes its last file a moment after it closed; the folder is temporary
            }
        }
    }

    [Fact]
    public Task Keep_copies_the_file_and_writes_the_instrument_with_its_effect_as_one_step_of_Undo() => WithPanel((doc, panel) =>
    {
        Open(panel, doc);
        Assert.Equal(string.Empty, panel.KeepReviewed());   // the files are read first, then copied
        Assert.Equal(Own, doc.Text);
        Read(panel);
        Assert.Equal(string.Empty, panel.KeepReviewed());
        WpfThread.PumpUntil(() => doc.Text != Own, 0, 30_000);
        Assert.Contains("file sounds/hit.wav", doc.Text, StringComparison.Ordinal);
        Assert.Contains("reverb room", doc.Text, StringComparison.Ordinal);
        Assert.Contains("midi-clip played-notes", doc.Text, StringComparison.Ordinal);
        Assert.Equal("one", File.ReadAllText(Path.Combine(own, "sounds", "hit.wav")));
        WpfThread.PumpUntil(() => panel.Takes.Pending is null, 0, 30_000);

        // the same instrument again: the block that came is used, no second one. The song with that block is read first, so no file is asked for
        WpfThread.PumpUntilChecked(doc);
        Assert.True(panel.ReopenTake());
        Read(panel);
        doc.Undo();
        Assert.Equal(Own, doc.Text);
        Assert.Equal("one", File.ReadAllText(Path.Combine(own, "sounds", "hit.wav")));
        WpfThread.PumpUntilChecked(doc);
        Assert.Equal(string.Empty, panel.KeepReviewed());   // the block is gone again: its files are read first, as the first time
        Read(panel);
        panel.KeepReviewed();   // the file is there: only looked at once more
        Finish(panel);
        Assert.True(doc.Text.Contains("file sounds/hit.wav", StringComparison.Ordinal), panel.Said);
        Assert.Single(Directory.GetFiles(Path.Combine(own, "sounds")));
    });

    [Fact]
    public Task A_name_that_is_taken_by_another_file_gives_the_copy_a_free_one() => WithPanel((doc, panel) =>
    {
        Put(own, "sounds/hit.wav", "mine");
        Open(panel, doc);
        Read(panel);
        panel.KeepReviewed();
        WpfThread.PumpUntil(() => doc.Text != Own, 0, 30_000);
        Assert.Contains("file sounds/hit-2.wav", doc.Text, StringComparison.Ordinal);
        Assert.Equal("mine", File.ReadAllText(Path.Combine(own, "sounds", "hit.wav")));
        string[] two = ["hit-2.wav", "hit.wav"];
        Assert.Equal(two, Names());
        WpfThread.PumpUntil(() => panel.Takes.Pending is null, 0, 30_000);

        // Undo and Keep again: the copy of before is used, no third file
        doc.Undo();
        WpfThread.PumpUntil(() => doc.Parsed?.Blocks.Count == 1, 0, 30_000);
        Assert.True(panel.ReopenTake());
        Read(panel);
        panel.KeepReviewed();
        WpfThread.PumpUntil(() => doc.Text != Own, 0, 30_000);
        Assert.Contains("file sounds/hit-2.wav", doc.Text, StringComparison.Ordinal);
        Assert.Equal(two, Names());
    });

    // the height that the panel gets in a window of 1280 x 800, without its title and tabs
    [Theory]
    [InlineData(900, 176)]
    [InlineData(480, 180)]
    [InlineData(360, 260)]
    public Task What_Keep_brings_and_what_the_keys_left_out_is_read_without_scrolling(double wide, double high) => WithPanel((doc, panel) =>
    {
        panel.Opened();   // from here on the text follows what was read
        Open(panel, doc);
        Read(panel);
        WpfThread.PumpUntil(() => panel.KeepLines.Differs.Contains("room", StringComparison.Ordinal), 0, 30_000);
        for (int i = 0; i < 3; i++)   // the panel answers its size
        {
            panel.Measure(new System.Windows.Size(wide, high));
            panel.Arrange(new System.Windows.Rect(0, 0, wide, high));
            panel.UpdateLayout();
        }

        Assert.True(panel.PlanIsInView);
        Assert.Contains(panel.KeepLines.Differs, panel.KeepTips, StringComparison.Ordinal);   // cut off with an ellipsis, whole in the tip
    });

    [Fact]
    public Task Keep_while_the_song_closes_waits_for_the_files_and_then_copies_them() => WithPanel((doc, panel) =>
    {
        Open(panel, doc);
        panel.Takes.Files.Forget();   // nothing was read yet
        Assert.Contains("Reading the files of keys", panel.Takes.KeepIn(doc, 2), StringComparison.Ordinal);
        Assert.Equal(Own, doc.Text);
        Assert.False(Directory.Exists(Path.Combine(own, "sounds")));
        Read(panel);
        Assert.Null(panel.Takes.KeepIn(doc, 2));
        Assert.Contains("file sounds/hit.wav", doc.Text, StringComparison.Ordinal);
        Assert.Contains("reverb room", doc.Text, StringComparison.Ordinal);
        Assert.Equal(["hit.wav"], Names());
    });

    [Fact]
    public Task A_file_that_changed_after_it_was_read_keeps_the_take_and_the_song_as_they_were() => WithPanel((doc, panel) =>
    {
        Take take = Open(panel, doc);
        Read(panel);
        Put(far, "sounds/hit.wav", "two");
        panel.KeepReviewed();
        WpfThread.PumpUntil(() => panel.Said.Contains("changed", StringComparison.Ordinal), 0, 30_000);
        Assert.Equal(Own, doc.Text);
        Assert.Same(take, panel.Takes.Pending);
        Assert.False(Directory.Exists(Path.Combine(own, "sounds")));
    });

    // the file is in this project already, so nothing is copied; it changes between the plan and Keep
    [Theory]
    [InlineData("two")]      // the same size
    [InlineData("longer than before")]
    [InlineData(null)]       // gone
    public Task A_file_of_this_project_that_changed_after_it_was_compared_keeps_the_take_and_the_song_as_they_were(string? now) => WithPanel((doc, panel) =>
    {
        Put(own, "sounds/hit.wav", "one");
        Take take = Open(panel, doc);
        Read(panel);
        string mine = Path.Combine(own, "sounds", "hit.wav");
        if (now is null) File.Delete(mine);
        else File.WriteAllText(mine, now);
        panel.KeepReviewed();
        Finish(panel);
        Assert.Contains("sounds/hit.wav changed", panel.Said, StringComparison.Ordinal);
        Assert.Equal(Own, doc.Text);
        Assert.Same(take, panel.Takes.Pending);
        if (now is not null) Assert.Equal(now, File.ReadAllText(mine));

        // the disk is read again: the next Keep gives the copy a free name, or the old place when it is free
        Assert.Equal(string.Empty, panel.KeepReviewed());
        Read(panel);
        panel.KeepReviewed();
        Finish(panel);
        Assert.Contains(now is null ? "file sounds/hit.wav" : "file sounds/hit-2.wav", doc.Text, StringComparison.Ordinal);
        Assert.Equal("one", File.ReadAllText(Path.Combine(own, "sounds", now is null ? "hit.wav" : "hit-2.wav")));
    });

    [Fact]
    public Task What_is_chosen_while_the_files_are_copied_does_not_change_what_was_kept() => WithPanel((doc, panel) =>
    {
        // the same Keep, once undisturbed and once with other choices made while its files are on their way
        string Kept(Action? meanwhile)
        {
            Open(panel, doc);
            Read(panel);
            panel.AfterCopy = meanwhile;
            panel.KeepReviewed();
            Finish(panel);
            panel.AfterCopy = null;
            string text = doc.Text;
            Assert.NotEqual(Own, text);
            doc.Undo();
            Assert.Equal(Own, doc.Text);
            Directory.Delete(Path.Combine(own, "sounds"), true);
            panel.Takes.Files.Forget();
            WpfThread.PumpUntil(() => doc.Parsed?.Blocks.Count == 1, 0, 30_000);
            return text;
        }

        string plain = Kept(null);
        double wheel = panel.WheelRange;
        string changed = Kept(() =>
        {
            panel.Takes.Settings.Grid = 1;
            panel.Takes.Settings.StrengthPercent = 100;
            panel.Takes.Settings.SwingPercent = 66;
            panel.Takes.Settings.Replace = !panel.Takes.Settings.Replace;
            panel.Takes.Settings.Connect = TakeSettings.ConnectOff;
            panel.WheelRange = wheel + 5;
            panel.ChooseBars(1, 2);
        });
        Assert.Equal(plain, changed);
    });

    [Theory]
    [InlineData("edit")]
    [InlineData("discard")]
    [InlineData("throw")]
    public Task A_Keep_that_is_overtaken_while_its_files_are_copied_leaves_nothing_behind(string what) => WithPanel((doc, panel) =>
    {
        Take take = Open(panel, doc);
        Read(panel);
        string expected = Own;
        panel.AfterCopy = () =>
        {
            Assert.True(File.Exists(Path.Combine(own, "sounds", "hit.wav")));
            if (what == "edit") doc.RestoreText(expected = Own + "\n# later\n", "test");
            else if (what == "discard") panel.DiscardReviewed();
            else throw new InvalidOperationException("no");
        };
        panel.KeepReviewed();
        Finish(panel);
        Assert.Equal(expected, doc.Text);
        Assert.False(Directory.Exists(Path.Combine(own, "sounds")));
        if (what == "discard") return;
        Assert.Same(take, panel.Takes.Pending);
        Assert.Contains("still here", panel.Said, StringComparison.Ordinal);
    });

    [Fact]
    public Task The_plan_says_that_the_keys_left_the_effect_out() => WithPanel((doc, panel) =>
    {
        Open(panel, doc);
        Read(panel);
        TakeSounds sounds = panel.Takes.SoundsFor(TakeSettings.ConnectAuto, doc)!;
        IReadOnlyList<KeptPart> parts = TakeEdit.Keep(panel.Takes.Pending!, new TakeChoice());
        Assert.Null(doc.StuckOnTake(parts, null, sounds));
        Assert.Contains("The song adds room: the keys left out that effect.", doc.PlansOfTake(parts, null, sounds)[0].Plan.Differs, StringComparison.Ordinal);
    });

    private IEnumerable<string> Names() => Directory.GetFiles(Path.Combine(own, "sounds")).Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal);

    private static void Put(string root, string relative, string text)
    {
        string path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    // the plan that the review shows starts the reading
    private static void Read(KeyboardPanel panel)
    {
        Assert.True(panel.IsReviewing);
        WpfThread.PumpUntil(() => panel.Takes.Files.Reading.IsCompleted, 0, 30_000);
    }

    private static void Finish(KeyboardPanel panel)
    {
        WpfThread.PumpUntil(() => panel.Copying.IsCompleted, 0, 30_000);
        Assert.True(panel.Copying.IsCompletedSuccessfully);
    }

    private Take Open(KeyboardPanel panel, SongDocument doc)
    {
        TakePart part = new(LiveTarget.Melody, "keys", [new TakeNote(0, 0.5, 60, 90, 1, [])], []) { Sound = new TakenSound("keys", "keys", null) { SetPath = Path.Combine(far, "x.amplet") } };
        Take take = new([part], 0, 4, 4, 4, 4, 2, false);
        panel.Takes.Keep(take, [], doc);
        Assert.True(panel.ReopenTake());
        return take;
    }

    private async Task WithPanel(Action<SongDocument, KeyboardPanel> body)
    {
        using StudioSession session = await StudioSession.OpenAsync(own, StudioSession.FindAmpleRoot());
        WpfThread.Run(() =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext());   // as in the Studio; WpfThread puts the old one back
            SongDocument doc = new(session, Path.Combine(own, "mine.amplet"), Own);
            WpfThread.PumpUntil(() => doc.Parsed is not null, 0, 60_000);
            KeyboardPanel panel = new(new KeyboardHost(() => doc) { Router = _ => { } });
            panel.Takes.Settings.Connect = TakeSettings.ConnectAuto;
            body(doc, panel);
            panel.Closed();
            doc.Close();
        });
    }
}
