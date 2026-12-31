using System.IO;
using System.Windows.Threading;
using Ample.Engine.Library;

namespace Ample.Serendipity.Tests;

/// <summary>Tools, Sound packs (issue 60): the packs of AMPLE's own list, the licence before the download, one download at a time, and Stop. The
/// fetch is a stand-in: no test uses the network.</summary>
public sealed class PacksWindowTests
{
    private static readonly PackOffer Drums = new("a-drums", "A drums", "Drums.", 50L * 1024 * 1024, "CC0", "CC0 1.0", "Somebody", false, false, false);
    private static readonly PackOffer Piano = new("b-piano", "B piano", "Piano.", 12L * 1024 * 1024, "Credit needed", "CC BY 4.0", "Another", true, false, false);

    // as a press on the button: from the message loop, so what follows an await comes back to the window's thread
    private static Task Press(PacksWindow window, PackOffer pack) => Dispatcher.CurrentDispatcher.InvokeAsync(() => window.GetAsync(pack)).Task.Unwrap();

    [Fact]
    public void The_licence_is_told_before_anything_is_fetched_and_a_credit_is_named()
    {
        Assert.Equal("Licence: CC0. CC0 1.0; by Somebody.", PacksWindow.LicenceLine(Drums));
        Assert.Equal("Licence: Credit needed. CC BY 4.0; by Another. A song made with it credits the author.", PacksWindow.LicenceLine(Piano));
    }

    [Fact]
    public void The_pack_the_song_misses_comes_first_and_one_that_is_here_has_no_button() => WpfThread.Run(() =>
    {
        PackNeed need = new(Piano.Id, Piano.Title, Piano.Bytes, true, ["keys"], Piano.LicenseLabel);
        PacksWindow window = new(Path.GetTempPath(), [need], () => [Drums, Piano, Drums with { Id = "c", Title = "C kit", Here = true }]);
        Assert.Equal(["Get B piano", "Get A drums"], window.Gets);
        PacksWindow old = new(Path.GetTempPath(), null, () => [Drums with { Here = true, Outdated = true }]);
        Assert.Equal(["Update A drums"], old.Gets);
    });

    [Fact]
    public void A_pack_is_fetched_by_its_name_once_and_is_then_on_this_computer() => WpfThread.Run(() =>
    {
        List<string> asked = [];
        bool here = false;
        TaskCompletionSource<string?> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        PacksWindow window = new(Path.GetTempPath(), null, () => [Drums with { Here = here }], (pack, home, progress, token) =>
        {
            asked.Add(pack);
            progress(40, "A drums: 20 of 50 MB");
            return answer.Task;
        });
        int read = 0;
        window.PacksRead += () => read++;
        Task first = Press(window, Drums), second = Press(window, Drums);
        WpfThread.PumpUntil(() => second.IsCompleted, 0, 60_000);   // one download at a time: the second press does nothing
        Assert.False(first.IsCompleted);
        Assert.Equal(0, read);
        WpfThread.PumpUntil(() => window.Said == "A drums: 20 of 50 MB (40 %)", 0, 60_000);
        here = true;
        answer.SetResult(null);
        WpfThread.PumpUntil(() => first.IsCompleted, 0, 60_000);
        Assert.Equal(["a-drums"], asked);
        Assert.Equal(1, read);   // the keys look again
        Assert.StartsWith("A drums is installed and checked.", window.Said, StringComparison.Ordinal);
        Assert.Empty(window.Gets);
    });

    [Fact]
    public void A_download_that_is_refused_says_why_and_can_be_tried_again() => WpfThread.Run(() =>
    {
        PacksWindow window = new(Path.GetTempPath(), null, () => [Drums], (_, _, _, _) => Task.FromResult<string?>("the zip exceeds its size bound."));
        Task fetch = Press(window, Drums);
        WpfThread.PumpUntil(() => fetch.IsCompleted, 0, 60_000);
        Assert.Equal("A drums is not installed: the zip exceeds its size bound.", window.Said);
        Assert.Equal(["Get A drums"], window.Gets);
    });

    [Fact]
    public void Closing_the_window_stops_the_download() => WpfThread.Run(() =>
    {
        PacksWindow window = new(Path.GetTempPath(), null, () => [Drums], (_, _, _, token) =>
        {
            TaskCompletionSource<string?> never = new(TaskCreationOptions.RunContinuationsAsynchronously);
            token.Register(() => never.TrySetCanceled(token));
            return never.Task;
        });
        Task fetch = Press(window, Drums);
        WpfThread.PumpUntil(() => window.Said == "Starting…", 0, 60_000);
        window.Close();
        WpfThread.PumpUntil(() => fetch.IsCompleted, 0, 60_000);
        Assert.Equal("Stopped; nothing half-done was kept.", window.Said);
    });

    [Fact]
    public async Task A_name_that_is_not_on_the_list_is_refused_before_any_connection()
    {
        string home = Path.Combine(Path.GetTempPath(), "ample-packs-" + Guid.NewGuid().ToString("N"));
        List<string> told = [];
        Assert.NotNull(await PackDownloads.InstallAsync("https://example.org/x", home, (_, text) => told.Add(text), CancellationToken.None));
        Assert.Empty(told);
        Assert.False(Directory.Exists(home));
        IReadOnlyList<PackOffer> all = PackDownloads.List(home, null, Path.GetTempPath());
        Assert.NotEmpty(all);
        Assert.All(all, p => Assert.False(string.IsNullOrWhiteSpace(p.LicenseLabel) || string.IsNullOrWhiteSpace(p.License)));
    }
}
