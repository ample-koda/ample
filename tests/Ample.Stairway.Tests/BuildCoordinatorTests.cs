namespace Ample.Stairway.Tests;

/// <summary>Protects manual builds from live-preview cancellation and obsolete playback results.</summary>
public sealed class BuildCoordinatorTests
{
    [Fact]
    public void A_manual_build_does_not_cancel_live_but_owns_the_newer_result()
    {
        BuildCoordinator builds = new();
        BuildTicket live = builds.Start(BuildKind.Live, new object())!;
        BuildTicket manual = builds.Start(BuildKind.Manual, new object())!;
        Assert.False(live.Token.IsCancellationRequested);
        Assert.False(builds.Owns(live));
        Assert.True(builds.Owns(manual));
        builds.Finish(live);
        builds.Finish(manual);
    }

    [Fact]
    public void Live_does_not_start_while_a_manual_build_is_active()
    {
        BuildCoordinator builds = new();
        BuildTicket manual = builds.Start(BuildKind.Manual, new object())!;
        Assert.Null(builds.Start(BuildKind.Live, new object()));
        Assert.True(builds.Owns(manual));
        builds.Finish(manual);
    }

    [Fact]
    public void Finishing_a_superseded_build_does_not_clear_the_new_one()
    {
        BuildCoordinator builds = new();
        BuildTicket older = builds.Start(BuildKind.Manual, new object())!;
        BuildTicket newer = builds.Start(BuildKind.Manual, new object())!;
        Assert.True(older.Token.IsCancellationRequested);
        builds.Finish(older);
        Assert.True(builds.ManualBusy);
        Assert.True(builds.Owns(newer));
        builds.Finish(newer);
    }

    [Fact]
    public void Closing_one_song_does_not_cancel_another_songs_build()
    {
        BuildCoordinator builds = new();
        object first = new(), second = new();
        BuildTicket live = builds.Start(BuildKind.Live, first)!;
        BuildTicket manual = builds.Start(BuildKind.Manual, second)!;
        builds.CancelFor(first);
        Assert.True(live.Token.IsCancellationRequested);
        Assert.False(manual.Token.IsCancellationRequested);
        Assert.True(builds.Owns(manual));
        builds.Finish(live);
        builds.Finish(manual);
    }
}