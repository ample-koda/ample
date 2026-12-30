using System.IO;
using Ample.Language;

namespace Ample.Serendipity;

/// <summary>The sound of a merge before it is written: every version is built beside the project (<see cref="StudioSession.BuildBesideAsync"/>), as in Look only.</summary>
public partial class MainWindow
{
    // the player of one merge window; the caller disposes it when the window closes
    private MergePlayer PlayerOfMerge(StudioSession mine)
    {
        Dictionary<string, (string Take, ProjectInfo? Project)> made = new(StringComparer.Ordinal);   // a version that was built is not built again
        MergePlayer? player = null;
        player = new MergePlayer(async (version, song, files, stop) =>
        {
            if (made.TryGetValue(version, out (string Take, ProjectInfo? Project) known) && await Task.Run(() => mine.OpenMaster(known.Take), stop) is { } again)
            {
                TakeOver(player!, song);
                return new MergeSound(again, known.Project, string.Empty);
            }

            if (builds.Start(BuildKind.Manual, player!) is not { } ticket) return new MergeSound(null, null, "A Debug build is running; stop it first.");
            using CancellationTokenSource either = CancellationTokenSource.CreateLinkedTokenSource(ticket.Token, stop);
            string name = Path.GetFileName(song);
            BuildRun run = buildLog.Begin(name, "Merge", DateTimeOffset.Now);
            buildLogSong = SongAt(mine, song);
            buildLogTimer.Start();
            PullBuildLog();
            ShowBuildBusy();
            try
            {
                (BuildOutcome outcome, ProjectInfo? project) = await Task.Run(() => mine.BuildBesideAsync(song, files, exactly: true, either.Token, run), either.Token);
                // fire-and-forget-ok: KeepTakesUnderLimitAsync catches and shows its own failure in the status line
                _ = KeepTakesUnderLimitAsync(mine);
                if (outcome.Audio is not null)
                {
                    if (outcome.MasterTakeId is { } take) made[version] = (take, project);
                    if (!either.IsCancellationRequested) TakeOver(player!, song);
                }

                return new MergeSound(outcome.Audio, project, outcome.Message);
            }
            catch (OperationCanceledException)
            {
                run.Fail("Build stopped.", stopped: true);
                throw;
            }
            catch (Exception ex)
            {
                run.Fail("Build failed: " + ex.Message);
                throw;
            }
            finally
            {
                builds.Finish(ticket);
                if (!windowClosed) ShowBuildBusy();
            }
        })
        {
            OpenSong = ActiveSong is { } open && mine.InProject(open.Path) is not null ? mine.RelativePath(open.Path) : null,
        };
        return player;
    }

    private SongDocument? SongAt(StudioSession mine, string song) =>
        OpenDocuments().OfType<SongDocument>().FirstOrDefault(d => mine.InProject(d.Path) is not null && mine.RelativePath(d.Path) == song);

    // the first version goes on at the bar where the song of the window was, which stops
    private void TakeOver(MergePlayer player, string song)
    {
        if (player.Heard is not null || session is not { } mine) return;
        if (TransportLoaded && playingSong is { } playing && ReferenceEquals(playing, SongAt(mine, song))) player.StartBar = Math.Max(1, PlaceHeard());
        StopAudio(keepPosition: true);
    }

    private double PlaceHeard() => FuseChainHost.Shared is { Playing: true } fuse
        ? SongPlaces.BarsAt(fuse.PlayingSong?.Parsed?.Project, fuse.PositionSeconds)
        : SongPlaces.BarsAt(soundingProject, audio.Position.TotalSeconds);
}
