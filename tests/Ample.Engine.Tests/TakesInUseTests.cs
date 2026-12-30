using Ample.Language;

namespace Ample.Core.Tests;

/// <summary>Clear the takes of this song removes current takes, so no build of the engine runs while it does.</summary>
public sealed class TakesInUseTests
{
    [Fact]
    public async Task A_build_waits_while_takes_are_removed_and_a_second_removal_is_refused()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument song = EngineRig.Parse(EngineRig.Hello);
        IDisposable? removing = await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(removing);
        Assert.Null(await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None));

        using CancellationTokenSource stop = new(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rig.Engine.BuildAsync(song, null, stop.Token));
        removing.Dispose();

        await rig.Engine.BuildAsync(song);
        using IDisposable? again = await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(again);   // the build gave the takes back
    }
}
