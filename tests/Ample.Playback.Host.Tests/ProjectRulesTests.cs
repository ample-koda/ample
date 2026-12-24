using Ample.Playback.Host.Protocol;
using Ample.Testing;

namespace Ample.Playback.Host.Tests;

/// <summary>The player says what the project does not allow, in the words of the editor and the build (one factory of parse options for every host).</summary>
public sealed class ProjectRulesTests : IDisposable
{
    private readonly string work = Fakes.TempFolder();

    public void Dispose() => Fakes.Delete(work);

    private static bool Says(string text, (int Line, string Code, string Says) p) =>
        text.Contains($"line {p.Line}: {p.Code} ", StringComparison.Ordinal) && text.Contains(p.Says, StringComparison.Ordinal);

    private async Task<(PlaybackSession Session, List<string> Logged)> Open(string song)
    {
        List<string> logged = [];
        PlaybackOpenRequest request = new(song, PlaybackMode.Exact) { TempRoot = Path.Combine(work, "stage") };
        PlaybackSession session = await PlaybackSession.OpenAsync(
            request,
            line =>
            {
                lock (logged) logged.Add(line);
            },
            CancellationToken.None);
        return (session, logged);
    }

    // it said only "a: its notes could not be made"
    [Fact]
    public async Task A_song_that_cannot_start_under_the_rules_of_its_project_says_the_same_problems_as_every_host()
    {
        string song = RuledProject.Create(Path.Combine(work, "project"));
        PlaybackException refused = await Assert.ThrowsAsync<PlaybackException>(() => Open(song));
        Assert.Equal(WireError.OpenFailed, refused.Code);
        Assert.All(RuledProject.Problems, p => Assert.True(Says(refused.Message, p), refused.Message));
    }

    [Fact]
    public async Task A_song_that_still_plays_over_a_limit_of_its_project_warns_and_logs_it()
    {
        string folder = Path.Combine(work, "project"), song = RuledProject.Create(folder);
        RuledProject.WriteSettings(folder, "\"limits\": { \"oscillators\": \"2\" }");
        (PlaybackSession session, List<string> logged) = await Open(song);
        using (session)
        {
            Assert.Contains(session.Info.Warnings, w => Says(w, RuledProject.Problems[1]));
            lock (logged) Assert.Contains(logged, w => Says(w, RuledProject.Problems[1]));
        }
    }

    [Fact]
    public async Task The_same_song_in_a_project_without_rules_opens_without_problems()
    {
        string folder = Path.Combine(work, "project"), song = RuledProject.Create(folder);
        RuledProject.WriteSettings(folder, string.Empty);
        (PlaybackSession session, _) = await Open(song);
        using (session) Assert.DoesNotContain(session.Info.Warnings, w => w.StartsWith("line ", StringComparison.Ordinal));
    }
}
