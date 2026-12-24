using P = Ample.Core.Tests.PulseSegmentPlannerTests;

namespace Ample.Core.Tests;

/// <summary>
/// A test that says it is another engine says it for itself. The stamp was one value for the whole process: a song that another test opened at that moment looked for its
/// states under another name, found none and made every bar again (seen on a busy server, where the moment lasted long).
/// </summary>
public sealed class EngineStampFlowTests
{
    private const string Song = "midi-clip chords at 1 for 2 {\n  chords Am F\n}\npiano lead at 1 for 2 {\n  from chords.notes -> notes\n}\nmaster master {\n  from lead.audio -> audio\n}\n";

    private static string Scope() =>
        new Planner(EngineRig.Spec, EngineRig.Parse(P.Header() + Song), new Dictionary<string, byte[]>(StringComparer.Ordinal), 2, P.FromStart, Start.Sequential).DiskScope;

    [Fact]
    public async Task Another_engine_in_one_test_is_not_another_engine_in_a_test_beside_it()
    {
        string own = Scope();
        TaskCompletionSource said = new(TaskCreationOptions.RunContinuationsAsynchronously), looked = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<string> beside = Task.Run(async () =>
        {
            Planner.EngineStampOverride = "another engine";
            try
            {
                said.SetResult();
                await looked.Task;
                return await Task.Run(Scope);   // also on the threads that this flow starts
            }
            finally
            {
                Planner.EngineStampOverride = null;
            }
        });
        await said.Task;
        string during = Scope();
        looked.SetResult();
        Assert.NotEqual(own, await beside);   // the stamp is part of the scope
        Assert.Equal(own, during);
        Assert.Equal(own, Scope());
    }
}
