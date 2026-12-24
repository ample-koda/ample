using Ample.Engine.Engine;
using Xunit.Abstractions;

namespace Ample.Core.Tests;

/// <summary>
/// The clean-up of memory lets go of the takes that builds kept as input, also of a project that stays open; the next build reads what it needs again and gives the same bytes.
/// In the collection that runs alone: the cache and its counter are of the whole process.
/// </summary>
[Trait("Category", "Engine")]
[Collection("Scratch pool (one static pool)")]
public sealed class ReleaseInputsTests(ITestOutputHelper output)
{
    private const long Mb = 1024L * 1024;

    // the gain of two is never -6, the default: with it the synths sound the same, their takes are one take, and it is read once
    private static string Song(int gain) => $$"""
        composition "inputs" { ample 1  tempo 120  master-seed 7 }
        midi-clip tune at 1 for 2 {
          notes 1:0:2:60:100 2:0:2:64:100
        }
        synth one {
          from tune.notes -> notes
        }
        synth two {
          gain {{gain}}
          from tune.notes -> notes
        }
        mixer blend {
          inputs 2
          from one.audio -> audio1
          from two.audio -> audio2
        }
        master final {
          from blend.audio -> audio
        }
        """;

    private sealed class Memory : IReliefMemory
    {
        public long PrivateBytes => 4096 * Mb;

        public long HeapBytes => 4096 * Mb;

        public void Collect(bool giveBack)
        {
        }
    }

    // the clean-up as the Studio does it, with a memory that is always over the limit
    private static ReliefReport CleanUp(ReliefRule rule) => new MemoryRelief(new Memory(), TimeProvider.System).CollectWhenLarge(rule)!.Value;

    private static string Sound(EngineRig rig, BuildReport report)
    {
        foreach (BlockResult bad in report.Blocks.Where(b => b.TakeId is null)) Assert.Fail($"{bad.Block}: {bad.Status} {bad.Message}");
        return string.Join(' ', rig.Bank.GetTake(report.MasterTakeId!).Data.Select(d => d.Role + "=" + d.DataId));
    }

    private static async Task<(string Sound, int Reads)> BuildAsync(EngineRig rig, int gain)
    {
        int before = BuildEngine.SharedInputs.LoadsMade;
        BuildReport report = await rig.Engine.BuildAsync(EngineRig.Parse(Song(gain)));
        return (Sound(rig, report), BuildEngine.SharedInputs.LoadsMade - before);
    }

    [Fact]
    public async Task After_the_clean_up_an_open_project_keeps_no_input_and_its_next_build_is_the_same()
    {
        BuildEngine.SharedInputs.Clear();
        using EngineRig rig = await EngineRig.CreateAsync();
        (string first, int cold) = await BuildAsync(rig, -9);
        long held = BuildEngine.SharedInputs.HeldBytes;
        Assert.True(held > 0, "the build kept nothing: this test says nothing");

        // the notes of tune (once, for both synths), the sound of one and of two for the mixer, the sound of blend for the master
        Assert.Equal(4, cold);

        // the rule of the server lets them stay
        Assert.Equal(0, CleanUp(ReliefRule.ServerAfterWork).InputsFreed);
        Assert.Equal(held, BuildEngine.SharedInputs.HeldBytes);

        Assert.Equal(held, CleanUp(ReliefRule.StudioAfterBuild).InputsFreed);
        Assert.Equal(0, BuildEngine.SharedInputs.HeldBytes);
        Assert.Equal(0, BuildEngine.DropProjectInputs(rig.ProjectRoot));

        // an unchanged song renders nothing, so it reads nothing again
        (string unchanged, int reads) = await BuildAsync(rig, -9);
        Assert.Equal((first, 0), (unchanged, reads));

        // one change, in two: it needs the notes again, the mixer needs one and the new two, the master the new blend. The same four as a cold build, no input twice
        (string changed, int after) = await BuildAsync(rig, -3);
        using EngineRig fresh = await EngineRig.CreateAsync();
        Assert.Equal((await BuildAsync(fresh, -3)).Sound, changed);
        Assert.NotEqual(first, changed);

        // the same change without a clean-up before it
        using EngineRig keeps = await EngineRig.CreateAsync();
        await BuildAsync(keeps, -9);
        int kept = (await BuildAsync(keeps, -3)).Reads;
        output.WriteLine($"inputs read: cold {cold}, unchanged after the clean-up {reads}, one change after the clean-up {after}, one change without a clean-up {kept}; held {held} bytes");
        Assert.Equal(cold, after);
        Assert.Equal(2, kept);   // tune and one were still there: only the new two and the new blend are read
    }

    [Fact]
    public async Task A_block_that_reads_an_input_keeps_it_and_a_load_that_runs_goes_on()
    {
        InputBlobs blobs = new(1024);
        byte[] read = await blobs.GetAsync("a", () => Task.FromResult<byte[]>([1, 2, 3]));
        TaskCompletionSource<byte[]> disk = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<byte[]> running = blobs.GetAsync("b", () => disk.Task), waits = blobs.GetAsync("b", () => Task.FromResult<byte[]>([9]));

        Assert.Equal(3, blobs.Release());
        Assert.Equal([1, 2, 3], read);
        Assert.Equal(0, blobs.HeldBytes);
        disk.SetResult([4, 5]);
        Assert.Equal([4, 5], await running);
        Assert.Same(await running, await waits);
        Assert.Equal(2, blobs.HeldBytes);   // read after the clean-up: kept as before

        // what was let go is read again, once
        Assert.Equal([6], await blobs.GetAsync("a", () => Task.FromResult<byte[]>([6])));
        Assert.Equal(3, blobs.LoadsMade);
        Assert.Equal(3, blobs.Release());
        Assert.Equal(0, blobs.Release());
    }
}
