using Ample.Audio.IO;
using Ample.Engine.Control;

namespace Ample.Core.Tests;

/// <summary>The control store a build reads (<see cref="ControlService.ForBuild"/>): the same reads as the full store, without the journal of the project.</summary>
[Trait("Category", "Control")]
public sealed class ControlForBuildTests
{
    [Fact]
    public async Task A_control_store_for_a_build_reads_what_the_full_store_wrote_and_its_commands_throw()
    {
        using ControlRig r = await ControlRig.CreateAsync();
        await r.Control.UnlockSeedAsync("drums", "seed");
        await r.Control.SetSeedAsync("drums", "seed", 5, "another take");
        await r.Control.LockSeedAsync("drums", "seed");

        ControlService reader = ControlService.ForBuild(new SystemClock(), r.Root, r.Bank, r.Engine, 7);
        Assert.Equal(5UL, reader.SeedFor("drums"));
        Assert.Equal(r.Control.GetSeed("drums", "seed").Value, reader.GetSeed("drums", "seed").Value);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.UnlockSeedAsync("drums", "seed"));
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await reader.SelectTakeAsync("drums", "no-take"));
    }
}
