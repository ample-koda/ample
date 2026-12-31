using Ample.Core.Abstractions;
using Ample.Engine.Engine;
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

    // Pins: the gate belonged to one engine object. A second engine on the same project (the web Studio beside the Windows Studio, a session that was opened again,
    // a build of the command line) built on while the first one removed takes in use.
    [Fact]
    public async Task A_build_of_another_engine_on_the_same_project_waits_while_takes_are_removed()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        AmpleDocument song = EngineRig.Parse(EngineRig.Hello);
        BuildEngine other = new(rig.Bank, EngineRig.Spec, rig.ProjectId, rig.ProjectRoot);
        IDisposable? removing = await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(removing);
        Assert.Null(await other.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None));   // nor does a second one remove beside it

        using CancellationTokenSource stop = new(TimeSpan.FromMilliseconds(300));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => other.BuildAsync(song, null, stop.Token));
        removing.Dispose();
        await other.BuildAsync(song);
    }

    // The other way round, with the user of the takes outside this engine (another program holds them as a build does).
    [Fact]
    public async Task Takes_are_not_removed_while_another_program_uses_them()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        using (Ample.Storage.Takes.TakeUse.TryShare(rig.ProjectRoot) ?? throw new InvalidOperationException("no hold"))
        {
            Assert.Null(await rig.Engine.TryRemoveTakesAsync(TimeSpan.FromMilliseconds(120), CancellationToken.None));
        }

        using IDisposable? alone = await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None);
        Assert.NotNull(alone);
        Assert.Null(Ample.Storage.Takes.TakeUse.TryShare(rig.ProjectRoot));   // and a user that comes now is told to wait
    }

    // Pins: every error of the lock file read as "somebody removes takes", so a project whose lock file could not be made for another reason never built again,
    // and said nothing.
    [Fact]
    public async Task A_lock_file_that_cannot_be_made_does_not_stop_a_build_and_lets_no_removal_through()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        string locks = Path.Combine(rig.ProjectRoot, ".ample", "locks");
        if (Directory.Exists(locks)) Directory.Delete(locks, recursive: true);
        await File.WriteAllTextAsync(locks, "a file where the folder of the locks belongs");

        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(20));
        await rig.Engine.BuildAsync(EngineRig.Parse(EngineRig.Hello), null, stop.Token);
        Assert.Null(await rig.Engine.TryRemoveTakesAsync(TimeSpan.Zero, CancellationToken.None));   // without the hold nothing in use is removed
    }

    [Fact]
    public async Task A_build_that_waits_too_long_for_a_removal_of_another_program_ends_and_says_why()
    {
        using EngineRig rig = await EngineRig.CreateAsync();
        rig.Engine.TakesWait = TimeSpan.FromMilliseconds(200);
        using IDisposable other = Ample.Storage.Takes.TakeUse.TryAlone(rig.ProjectRoot) ?? throw new InvalidOperationException("no hold");
        using CancellationTokenSource stop = new(TimeSpan.FromSeconds(20));
        AmpleException refused = await Assert.ThrowsAsync<AmpleException>(() => rig.Engine.BuildAsync(EngineRig.Parse(EngineRig.Hello), null, stop.Token));
        Assert.Equal("AMP5602", refused.DiagnosticCode);
    }
}
