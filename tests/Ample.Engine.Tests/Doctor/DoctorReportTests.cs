using Ample.Engine.Doctor;

namespace Ample.Engine.Tests.Doctor;

/// <summary>The shared parts of the Doctor: the project findings as checks and the report text.</summary>
public sealed class DoctorReportTests
{
    [Fact]
    public void The_findings_of_the_project_doctor_become_checks()
    {
        Assert.Equal(DoctorState.Ok, DoctorReport.Project([]).Single().State);
        IReadOnlyList<DoctorCheck> found = DoctorReport.Project([("AMP1", "error", "broken", "fix it"), ("AMP2", "warning", "odd", null)]);
        Assert.Equal([DoctorState.Missing, DoctorState.Warn], found.Select(c => c.State));
        Assert.Equal(string.Empty, found[1].Hint);
    }

    [Fact]
    public void The_report_lists_every_check_with_its_hint()
    {
        string report = DoctorReport.Text([new DoctorCheck("a", DoctorState.Ok, "fine", string.Empty), new DoctorCheck("b", DoctorState.Missing, "gone", "install it")]);
        Assert.Contains("Ok      a: fine", report);
        Assert.Contains("-> install it", report);
    }
}
