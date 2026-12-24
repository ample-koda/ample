using Ample.Engine.Engine;

namespace Ample.Server;

/// <summary>When the server gives memory back: after a build or an analysis, and once a minute while the managed heap is large. What is done then is <see cref="MemoryRelief"/>.</summary>
internal static class ServerMemory
{
    private static readonly Timer Watch = new(_ => MemoryRelief.Shared.CollectWhenLarge(ReliefRule.ServerWatch), null, TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(1));

    /// <summary>Collects when the managed heap is large and the last collection was a while ago.</summary>
    public static void AfterWork()
    {
        _ = Watch;
        MemoryRelief.Shared.CollectWhenLarge(ReliefRule.ServerAfterWork);
    }
}
