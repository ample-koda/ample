namespace Ample.Serendipity.Tests;

/// <summary>
/// A test that puts windows on the screen and takes the keyboard: Skipped with the reason unless AMPLE_STUDIO_VISIBLE_TESTS is 1. For a test machine, never for the PC of a person who
/// works on it.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class VisibleWindowsFactAttribute : FactAttribute
{
    public override string? Skip
    {
        get => base.Skip ?? (Environment.GetEnvironmentVariable("AMPLE_STUDIO_VISIBLE_TESTS") == "1" ? null : "AMPLE_STUDIO_VISIBLE_TESTS is not 1: no windows on this screen");
        set => base.Skip = value;
    }
}
