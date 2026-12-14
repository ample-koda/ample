namespace Ample.Core.Tests;

/// <summary>
/// A test that needs a junction (Windows) to a second fixed volume with a readable folder, next to the volume of the temporary folder: Skipped with the
/// reason where there is none (#2523), never passed without running.
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class SecondVolumeFactAttribute : FactAttribute
{
    /// <summary>Initializes the attribute and sets the skip reason when the machine has no second volume.</summary>
    public SecondVolumeFactAttribute()
    {
        if (!OperatingSystem.IsWindows()) Skip = "Windows only: junctions and the volume call";
        else if (Find() is null) Skip = "this machine has no second fixed volume with a readable folder: nothing to tell apart";
    }

    /// <summary>The volume of the temporary folder, a second fixed volume and a folder on it, or null when there is none.</summary>
    /// <returns>The two volumes and the folder.</returns>
    public static (DriveInfo Here, DriveInfo There, string Target)? Find()
    {
        string temp = Path.GetFullPath(Path.GetTempPath());
        DriveInfo? here = DriveInfo.GetDrives().FirstOrDefault(d => temp.StartsWith(d.Name, StringComparison.OrdinalIgnoreCase));
        if (here is null) return null;
        DriveInfo? there = DriveInfo.GetDrives().FirstOrDefault(d => d.IsReady && d.DriveType == DriveType.Fixed && d.Name != here.Name);
        string? target = there is null ? null : Directory.EnumerateDirectories(there.Name).FirstOrDefault(d => !d.Contains('$'));
        return there is null || target is null ? null : (here, there, target);
    }
}
