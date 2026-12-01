using System.IO;
using Ample.Storage.Backup;

namespace Ample.Stairway.Tests;

/// <summary>M6 and M1: where backups may go and how the age of the last one reads.</summary>
public sealed class BackupRulesTests
{
    private static readonly string Project = Path.Combine(Path.GetTempPath(), "ample-rules", "song");

    [Theory]
    [InlineData("")]
    [InlineData("relative\\folder")]
    public void A_folder_must_be_chosen_as_a_whole_path(string target) => Assert.NotNull(BackupRules.TargetError(Project, target));

    [Fact]
    public void A_backup_never_goes_inside_its_project_however_the_path_is_spelled()
    {
        string[] inside =
        [
            Project,
            Project + Path.DirectorySeparatorChar,
            Path.Combine(Project, "backups"),
            Path.Combine(Project, ".ample", "x"),
            Path.Combine(Project, "..", "song", "b"),
            Project.ToUpperInvariant() + Path.DirectorySeparatorChar + "b",
        ];
        Assert.All(inside, t => Assert.NotNull(BackupRules.TargetError(Project, t)));
        Assert.Null(BackupRules.TargetError(Project, Project + "-backups"));
        Assert.Null(BackupRules.TargetError(Project, Path.Combine(Project, "..", "..", "elsewhere")));
    }

    [Fact]
    public void The_age_of_the_last_backup_warns_when_there_is_none_or_it_is_old()
    {
        static BackupStatus Made(double days) => new("D:\\b", "id1", DateTimeOffset.UnixEpoch, days, false);
        Assert.Equal(DoctorState.Warn, BackupRules.Age(null).State);
        Assert.Equal(DoctorState.Ok, BackupRules.Age(Made(0.2)).State);
        Assert.Contains("today", BackupRules.Age(Made(0.2)).Detail);
        Assert.Equal(DoctorState.Warn, BackupRules.Age(Made(9)).State);
        Assert.Contains("9 day(s) ago", BackupRules.Age(Made(9)).Detail);
    }
}
