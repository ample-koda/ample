using System.IO;
using System.Text.RegularExpressions;
using Ample.Engine.Engine;
using Ample.Language;

namespace Ample.Serendipity.Tests;

/// <summary>
/// The build gate of a session (plan/pulse/architecture.md 13.5): builds and dry runs run side by side, a clean-up of the takebank runs alone, the Pulse
/// pass and a save do not wait for a running build, two builds of the same plan render it once, and a session closed while builds run lets them end.
/// </summary>
public sealed partial class BuildGateTests
{
    [Fact]
    public async Task Builds_share_the_gate_and_a_clean_up_waits_for_them_and_holds_the_builds_behind_it()
    {
        using BuildGate gate = new();
        IDisposable first = await gate.SharedAsync(CancellationToken.None);
        IDisposable second = await gate.SharedAsync(CancellationToken.None);   // a second build does not wait
        Task<IDisposable> clean = gate.ExclusiveAsync(CancellationToken.None);
        Task<IDisposable> later = gate.SharedAsync(CancellationToken.None);   // came after the clean-up: waits for it
        Assert.False(clean.IsCompleted);
        Assert.False(later.IsCompleted);
        Assert.Null(gate.TrySharedWhenIdle());
        first.Dispose();
        Assert.False(clean.IsCompleted);
        second.Dispose();
        IDisposable alone = await clean.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(later.IsCompleted);
        alone.Dispose();
        (await later.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        Assert.False(gate.Busy);
        IDisposable? idle = gate.TrySharedWhenIdle();
        Assert.NotNull(idle);
        idle.Dispose();
    }

    [Fact]
    public async Task A_clean_up_that_gives_up_lets_the_builds_behind_it_in()
    {
        using BuildGate gate = new();
        IDisposable build = await gate.SharedAsync(CancellationToken.None);
        using CancellationTokenSource stop = new();
        Task<IDisposable> clean = gate.ExclusiveAsync(stop.Token);
        Task<IDisposable> later = gate.SharedAsync(CancellationToken.None);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => clean);
        (await later.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        build.Dispose();
        (await gate.ExclusiveAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
    }

    [Fact]
    public async Task A_plan_is_claimed_by_one_build_at_a_time_and_other_plans_run_on()
    {
        PlanClaims claims = new();
        IDisposable a = await claims.ClaimAsync("plan-a", CancellationToken.None);
        Task<IDisposable> again = claims.ClaimAsync("plan-a", CancellationToken.None).AsTask();
        IDisposable b = await claims.ClaimAsync("plan-b", CancellationToken.None).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(again.IsCompleted);
        a.Dispose();
        a.Dispose();   // twice is once
        (await again.WaitAsync(TimeSpan.FromSeconds(5))).Dispose();
        b.Dispose();
        Assert.Equal(0, claims.Count);
        using CancellationTokenSource stop = new();
        IDisposable held = await claims.ClaimAsync("plan-c", CancellationToken.None);
        Task<IDisposable> waiting = claims.ClaimAsync("plan-c", stop.Token).AsTask();
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting);
        held.Dispose();
        Assert.Equal(0, claims.Count);
    }

    [Fact]
    public async Task The_Pulse_pass_and_a_save_do_not_wait_for_a_running_build()
    {
        string folder = Folder();
        try
        {
            using StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string heavy = PulseGateBenchmarkTests.Song(8, 64, 5);
            AmpleDocument parsed = session.Parse(heavy);
            BlockBuildStates states = new();
            Task<BuildOutcome> building = Task.Run(() => session.BuildAsync(session.FirstSong, heavy, states: states.Start(string.Empty)));
            Assert.True(SpinWait.SpinUntil(() => states.Version > 1 || building.IsCompleted, 60_000), "the build did not start");
            PulsePass? pass = await session.PulsePassAsync(session.FirstSong, heavy, FuseChainHost.NotesOf(parsed));
            bool passBeforeBuild = !building.IsCompleted;
            await session.SaveFileAsync(Path.Combine(session.ProjectRoot, "other.amplet"), "composition \"other\" { ample 1 }\n");
            bool saveBeforeBuild = !building.IsCompleted;
            BuildOutcome built = await building;
            built.Audio?.Dispose();
            Assert.NotNull(pass);
            Assert.Equal(8, pass.Notes.Count);
            Assert.True(passBeforeBuild, "the Pulse pass waited for the build to end");
            Assert.True(saveBeforeBuild, "the save waited for the build to end");
            Assert.True(built.Audio is not null, built.Message);
        }
        finally
        {
            Remove(folder);
        }
    }

    [Fact]
    public async Task Two_builds_at_once_on_the_same_and_on_other_blocks_render_each_plan_once_and_give_the_takes_of_a_build_alone()
    {
        string folder = Folder();
        try
        {
            string song = PulseGateBenchmarkTests.Song(3, 8, 9);
            string[] asked = ["r1", "r1", "r2", "r3", "mix"];
            (WaveSource? Sound, string Message)[] together;
            using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "together"), RepoRoot()))
            {
                together = await Task.WhenAll(asked.Select(b => Task.Run(() => session.BuildBlockAsync(session.FirstSong, song, b))));
            }

            Dictionary<string, string> alone = new(StringComparer.Ordinal);
            using (StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "alone"), RepoRoot()))
            {
                foreach (string b in asked.Distinct())
                {
                    (WaveSource? sound, string message) = await session.BuildBlockAsync(session.FirstSong, song, b);
                    Assert.True(sound is not null, message);
                    alone[b] = sound.DataId;
                }
            }

            for (int i = 0; i < asked.Length; i++)
            {
                Assert.True(together[i].Sound is not null, together[i].Message);   // no AMP5204, no failure
                Assert.Equal(alone[asked[i]], together[i].Sound!.DataId);   // content addressed: the same bytes as a build alone
            }

            // the song has 3 clips, 3 synths, 3 reverbs and the mixer: 10 plans, each rendered by one of the builds only
            int rendered = together.Sum(t => int.Parse(Rendered().Match(t.Message).Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture));
            Assert.True(rendered == 10, $"{rendered} rendered: " + string.Join(" | ", asked.Zip(together, (b, t) => b + " " + t.Message)));
        }
        finally
        {
            Remove(folder);
        }
    }

    // the journal has one writer at a time: a session that is closed writes its last steps after that, so the folder is in use until they are written
    [Fact]
    public async Task A_closed_session_still_writes_its_last_steps_and_a_flush_waits_for_them()
    {
        string folder = Folder();
        StudioSession session = await StudioSession.OpenAsync(folder, RepoRoot());
        using (await session.LockProjectAsync(CancellationToken.None))
        {
            session.RecordProject("Closed the project");
            session.Dispose();
            Assert.False(session.FlushRedux(TimeSpan.FromMilliseconds(300)));   // another writer has the project: they wait
        }

        Assert.True(session.FlushRedux(TimeSpan.FromSeconds(60)));
        Directory.Delete(folder, recursive: true);   // nothing holds a file any more
    }

    [Fact]
    public async Task A_session_closed_while_builds_run_lets_them_end_and_takes_no_new_one()
    {
        string folder = Folder();
        try
        {
            StudioSession session = await StudioSession.OpenAsync(Path.Combine(folder, "project"), RepoRoot());
            string song = PulseGateBenchmarkTests.Song(4, 32, 3);
            BlockBuildStates states = new();
            // called here and not on the pool: a build counts as running from its call on, and on a busy machine a pool thread came after the close
            Task<(WaveSource?, string)> block = session.BuildBlockAsync(session.FirstSong, song, "r2");
            Task<BuildOutcome> full = Task.Run(() => session.BuildAsync(session.FirstSong, song, states: states.Start(string.Empty)));
            Assert.True(SpinWait.SpinUntil(() => states.Version > 1 || full.IsCompleted, 60_000), "the build did not start");
            session.Dispose();
            await Assert.ThrowsAsync<ObjectDisposedException>(() => session.BuildBlockAsync(session.FirstSong, song, "r1"));
            BuildOutcome outcome = await full;
            Assert.True(outcome.Audio is not null, outcome.Message);
            outcome.Audio!.Dispose();
            (WaveSource? sound, string message) = await block;
            Assert.True(sound is not null, message);
        }
        finally
        {
            Remove(folder);
        }
    }

    [Fact]
    public async Task A_closed_session_keeps_no_input_of_its_builds()
    {
        string folder = Folder();
        try
        {
            string song = PulseGateBenchmarkTests.Song(3, 8, 9), open = Path.Combine(folder, "open"), closed = Path.Combine(folder, "closed");
            using StudioSession stays = await StudioSession.OpenAsync(open, RepoRoot());
            (await stays.BuildAsync(stays.FirstSong, song)).Audio?.Dispose();
            using (StudioSession goes = await StudioSession.OpenAsync(closed, RepoRoot())) (await goes.BuildAsync(goes.FirstSong, song)).Audio?.Dispose();
            Assert.Equal(0, BuildEngine.DropProjectInputs(closed));
            Assert.True(BuildEngine.DropProjectInputs(open) > 0, "the session that is still open kept nothing: the check above says nothing");
        }
        finally
        {
            Remove(folder);
        }
    }

    [GeneratedRegex(@"(\d+) rendered")]
    private static partial Regex Rendered();

    private static string Folder() => Path.Combine(Path.GetTempPath(), "ample-buildgate-" + Guid.NewGuid().ToString("N"));

    private static void Remove(string folder)
    {
        try
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
        }
        catch (IOException)
        {
        }
    }

    private static string RepoRoot()
    {
        return global::Ample.Testing.RepoRoot.Folder;
    }
}
