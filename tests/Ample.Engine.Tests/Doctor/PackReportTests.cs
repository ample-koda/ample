using Ample.Engine.Doctor;

namespace Ample.Engine.Tests.Doctor;

/// <summary>M8: what the sound pack report says.</summary>
public sealed class PackReportTests
{
    [Fact]
    public void A_found_soundfont_is_fine_and_a_missing_one_says_how_to_install_it()
    {
        IReadOnlyList<DoctorCheck> found = PackReport.Checks(["a"], _ => true, "a/x.sf2");
        Assert.Equal(DoctorState.Ok, found[0].State);
        Assert.Contains("x.sf2", found[0].Detail);
        IReadOnlyList<DoctorCheck> missing = PackReport.Checks(["a"], _ => false, null);
        Assert.Equal(DoctorState.Warn, missing[0].State);
        Assert.Contains(PackReport.InstallCommand, missing[0].Hint);
    }

    [Fact]
    public void Every_folder_is_listed_in_order_and_a_missing_one_is_not_a_problem()
    {
        IReadOnlyList<DoctorCheck> checks = PackReport.Checks(["one", "two"], f => f == "one", "one/x");
        Assert.Equal(3, checks.Count);
        Assert.Equal("one", checks[1].Detail);
        Assert.Contains("does not exist yet", checks[2].Detail);
        Assert.All(checks.Skip(1), c => Assert.Equal(DoctorState.Ok, c.State));
    }
}
