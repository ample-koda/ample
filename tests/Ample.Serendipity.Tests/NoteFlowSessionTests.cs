using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The note pipelines a check of the Studio worked out are kept by the session, so a knob write does not work them out again; a session keeps its own and
/// never shares them with another project.
/// </summary>
public sealed class NoteFlowSessionTests : IDisposable
{
    private readonly List<string> folders = [];

    private static string Song(int drive) =>
        "composition \"x\" { ample 3  tempo 120  master-seed 1 }\n\n"
        + "midi-clip a at 1 for 1 {\n  notes \"1:0:1:60:100 1:1:1:62:100\"\n}\n\n"
        + "midi-clip b at 2 for auto {\n  notes a.notes |> transpose(+3)\n}\n\n"
        + $"distortion d at 1 for 1 {{\n  drive {drive}\n}}\n";

    public void Dispose()
    {
        foreach (string folder in folders)
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private async Task<StudioSession> OpenAsync()
    {
        string folder = Path.Combine(Path.GetTempPath(), "ample-noteflow-" + Guid.NewGuid().ToString("N")[..8]);
        folders.Add(folder);
        return await StudioSession.OpenAsync(folder, StudioSession.FindAmpleRoot());
    }

    [Fact]
    public async Task A_check_after_a_knob_write_takes_the_pipelines_of_the_check_before()
    {
        using StudioSession session = await OpenAsync();
        session.Check(Song(12));
        long computed = session.NoteFlow.Computed;
        Assert.True(computed > 0);
        IReadOnlyList<Ample.Language.Diagnostic> knob = session.Check(Song(13));
        Assert.Equal(computed, session.NoteFlow.Computed);
        Assert.True(session.NoteFlow.Reused > 0);
        using StudioSession fresh = await OpenAsync();
        Assert.Equal(
            string.Join("\n", fresh.Check(Song(13)).Select(d => $"{d.Code}|{d.Line}|{d.Message}")),
            string.Join("\n", knob.Select(d => $"{d.Code}|{d.Line}|{d.Message}")));
    }

    [Fact]
    public async Task The_model_for_the_views_and_the_parse_for_play_take_them_too()
    {
        using StudioSession session = await OpenAsync();
        // each path takes what its own earlier parse made (the model of the views and the parse for play read the song in another form than the check, so their
        // first parse works out its own pipelines)
        session.Parse(Song(12));
        long reused = session.NoteFlow.Reused;
        session.Parse(Song(13));
        Assert.True(session.NoteFlow.Reused > reused);
        session.ParseForPlay(Song(12));
        reused = session.NoteFlow.Reused;
        session.ParseForPlay(Song(14));
        Assert.True(session.NoteFlow.Reused > reused);
    }

    [Fact]
    public async Task Two_sessions_share_no_pipeline()
    {
        using StudioSession one = await OpenAsync();
        using StudioSession two = await OpenAsync();
        Assert.NotSame(one.NoteFlow, two.NoteFlow);
        one.Check(Song(12));
        one.Check(Song(13));
        Assert.True(one.NoteFlow.Reused > 0);
        two.Check(Song(13));
        Assert.Equal(0, two.NoteFlow.Reused);
        Assert.True(two.NoteFlow.Computed > 0);
    }
}
