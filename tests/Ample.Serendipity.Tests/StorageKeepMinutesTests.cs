using System.IO;
using Ample.Storage.Takes;

namespace Ample.Serendipity.Tests;

/// <summary>The storage window's "Protect takes of the last" setting.</summary>
public sealed class StorageKeepMinutesTests
{
    [Fact]
    public void The_choices_are_0_15_60_and_240_minutes_and_a_value_from_the_file_is_added()
    {
        Assert.Equal([0, 15, 60, 240], StorageReport.KeepChoices(15));
        Assert.Equal([0, 15, 30, 60, 240], StorageReport.KeepChoices(30));
        Assert.Equal("15 min", StorageReport.KeepLabel(15));
    }

    [Fact]
    public void Saving_the_protection_time_keeps_the_other_options()
    {
        string root = Path.Combine(Path.GetTempPath(), "ample-keepwin-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, ".ample"));
        try
        {
            StorageSettings own = StorageSettings.Default with { SoftLimitGb = 3, KeepSuperseded = 2, Intermediates = "wav" };
            own.Save(root);
            StorageReport.SaveKeepMinutes(root, 240);
            StorageSettings read = StorageSettings.Load(root);
            Assert.Equal(240, read.KeepMinutes);
            Assert.Equal(own.ExtraRoots, read.ExtraRoots);   // two lists are equal by what they hold, two records by the list itself
            Assert.Equal(own.MovingFrom, read.MovingFrom);
            Assert.Equal(own with { KeepMinutes = 240, ExtraRoots = read.ExtraRoots, MovingFrom = read.MovingFrom }, read);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
