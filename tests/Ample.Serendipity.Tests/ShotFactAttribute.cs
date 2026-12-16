namespace Ample.Serendipity.Tests;

/// <summary>A test that draws pictures: Skipped with the reason when AMPLE_SHOTS_DIR is not set, so an empty run never counts as passed.</summary>
[AttributeUsage(AttributeTargets.Method)]
internal sealed class ShotFactAttribute : FactAttribute
{
    public override string? Skip
    {
        get => base.Skip ?? (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("AMPLE_SHOTS_DIR")) ? "AMPLE_SHOTS_DIR is not set: no folder for the pictures" : null);
        set => base.Skip = value;
    }
}
