using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ample.Serendipity.Plugins;

namespace Ample.Serendipity.Tests;

/// <summary>The approval list of the Plugins window: groups, several files at once, and a picture of both states in both looks.</summary>
public sealed class ApprovalRowsTests : IDisposable
{
    private readonly string file = Path.Combine(Path.GetTempPath(), "ample-rows-" + Guid.NewGuid().ToString("N") + ".json");

    public void Dispose() => File.Delete(file);

    private static string Hash(char c) => new(c, 64);

    [Fact]
    public void Files_that_wait_come_first_and_an_approved_hash_never_waits()
    {
        PluginApprovals approvals = new(file);
        approvals.Approve("clap", Hash('a'), "Zed.clap");
        List<ApprovalRow> rows = ApprovalRows.Build(
            [("vst3", Hash('c'), "Beta.vst3"), ("clap", Hash('a'), "Zed.clap"), ("clap", Hash('b'), "Alpha.clap")], approvals.Read());
        Assert.Equal(["Alpha.clap", "Beta.vst3", "Zed.clap"], rows.Select(r => r.Name));
        Assert.Equal([false, false, true], rows.Select(r => r.Approved));
        Assert.Equal("Waiting for approval", rows[0].Group);
        Assert.Equal("Approved", rows[2].Group);
    }

    [Fact]
    public void Several_files_are_approved_and_revoked_together_and_each_button_leaves_the_other_state_alone()
    {
        PluginApprovals approvals = new(file);
        approvals.Approve("clap", Hash('d'), "Old.clap");
        List<ApprovalRow> rows = ApprovalRows.Build([("clap", Hash('a'), "A.clap"), ("vst3", Hash('b'), "B.vst3")], approvals.Read());
        Assert.Equal(2, ApprovalRows.Approve(approvals, rows));
        Assert.True(approvals.Allows("clap", Hash('a')) && approvals.Allows("vst3", Hash('b')) && approvals.Allows("clap", Hash('d')));
        Assert.Equal(3, ApprovalRows.Revoke(approvals, ApprovalRows.Build([], approvals.Read())));
        Assert.False(approvals.Allows("clap", Hash('a')) || approvals.Allows("vst3", Hash('b')) || approvals.Allows("clap", Hash('d')));
        // a row of the other state is not touched
        Assert.Equal(0, ApprovalRows.Revoke(approvals, rows.Where(r => !r.Approved)));
        Assert.Equal(0, ApprovalRows.Approve(approvals, [new ApprovalRow(true, "clap", Hash('e'), "X.clap")]));
        Assert.False(approvals.Allows("clap", Hash('e')));
    }

    [ShotFact]
    public void The_list_is_drawn_in_both_looks_when_a_picture_folder_is_set()
    {
        string dir = Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")!;   // ShotFact skips the test when it is not set
        Directory.CreateDirectory(dir);
        List<ApprovalRow> rows =
        [
            new(false, "clap", Hash('1'), "Surge XT.clap"), new(false, "legacy", Hash('2'), "Delay Lama.dll"), new(false, "vst3", Hash('3'), "Agjpqy ÉÅ.vst3"),
            new(true, "clap", Hash('4'), "Vital.clap"), new(true, "standard", Hash('5'), "eu.miauw.cat 1.0.0"),
        ];
        foreach (string look in new[] { Ample.Storage.Projects.ProjectLooks.Default, Ample.Storage.Projects.ProjectLooks.Metal })
        {
            foreach ((string name, int[] picked) in new[] { ("waiting", new[] { 0, 1 }), ("approved", new[] { 3, 4 }) })
            {
                WpfThread.Run(() =>
                {
                    StudioTheme.Apply(Application.Current.Resources, Environment.GetEnvironmentVariable("AMPLE_SHOT_THEME"));
                    EditorButtons.ApplyApp(look);
                    PluginManagerWindow window = new(rows);
                    window.SelectRows(picked);
                    UIElement content = (UIElement)window.Content;
                    window.Content = null;
                    System.Windows.Controls.Border host = new() { Child = content, Width = 640, Height = 560 };
                    host.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "Back");
                    host.Measure(new Size(640, 560));
                    host.Arrange(new Rect(0, 0, 640, 560));
                    host.UpdateLayout();
                    RenderTargetBitmap bmp = new(640, 560, 96, 96, PixelFormats.Pbgra32);
                    bmp.Render(host);
                    PngBitmapEncoder png = new();
                    png.Frames.Add(BitmapFrame.Create(bmp));
                    using FileStream stream = File.Create(Path.Combine(dir, $"plugins-window-{look}-{name}.png"));
                    png.Save(stream);
                    EditorButtons.ApplyApp(Ample.Storage.Projects.ProjectLooks.Default);
                });
            }
        }
    }
}
