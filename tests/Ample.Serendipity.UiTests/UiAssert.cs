namespace Ample.Serendipity.UiTests;

/// <summary>Assert.True and Assert.False that add the dump of the running Studio to the failure (a bare "Expected: True" says nothing about the window).</summary>
internal static class UiAssert
{
    public static void True(bool condition, string? message = null)
    {
        if (!condition) throw new Xunit.Sdk.XunitException((message ?? "expected true") + (StudioApp.Active?.Dump() ?? string.Empty));
    }

    public static void False(bool condition, string? message = null) => True(!condition, message ?? "expected false");
}
