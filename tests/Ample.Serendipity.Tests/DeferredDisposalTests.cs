namespace Ample.Serendipity.Tests;

/// <summary>Protects in-flight and queued builds from a session disposed during project switching.</summary>
public sealed class DeferredDisposalTests
{
    private sealed class Resource : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    [Fact]
    public void A_closed_session_releases_its_resource_after_the_last_build()
    {
        Resource resource = new();
        DeferredDisposal lifetime = new(resource);
        IDisposable first = lifetime.Acquire(), second = lifetime.Acquire();
        lifetime.Dispose();
        Assert.Equal(0, resource.Disposals);
        first.Dispose();
        first.Dispose();
        Assert.Equal(0, resource.Disposals);
        second.Dispose();
        Assert.Equal(1, resource.Disposals);
        lifetime.Dispose();
        Assert.Equal(1, resource.Disposals);
    }

    [Fact]
    public void No_new_build_can_enter_a_closed_session()
    {
        DeferredDisposal lifetime = new(new Resource());
        lifetime.Dispose();
        Assert.Throws<ObjectDisposedException>(() => { using IDisposable lease = lifetime.Acquire(); });
    }
}
