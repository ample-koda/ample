using Ample.Audio.IO;

namespace Ample.Audio.Tests;

/// <summary>Two spellings of a path that differ in capitals: one file on a disk that does not tell capitals apart, two where the folder lists both names.</summary>
public sealed class AreTwoOnDiskTests
{
    private static string Full(params string[] parts) => Path.Combine([Path.GetFullPath(Path.DirectorySeparatorChar.ToString()), "p", .. parts]);

    // a disk of a Mac as it comes: "samples" and "Samples" open one folder, which the disk lists once
    [Theory]
    [InlineData("Samples", "a.wav", "samples", "a.wav", false)]
    [InlineData("Samples", "a.wav", "Samples", "A.wav", false)]
    [InlineData("Samples", "a.wav", "samples", "A.wav", false)]
    [InlineData("Samples", "a.wav", "Samples", "a.wav", false)]
    public void On_a_disk_that_lists_one_name_two_spellings_are_one_file(string folder, string file, string otherFolder, string otherFile, bool two)
    {
        static IEnumerable<string?> OneOfEach(string at) => at.TrimEnd(Path.DirectorySeparatorChar).EndsWith('p') ? ["Samples"] : ["a.wav"];
        Assert.Equal(two, ProjectPath.AreTwoOnDisk(Full(folder, file), Full(otherFolder, otherFile), OneOfEach));
    }

    [Theory]
    [InlineData("Samples", "a.wav", "samples", "a.wav")]
    [InlineData("Samples", "a.wav", "Samples", "A.wav")]
    public void On_a_disk_that_lists_both_names_they_are_two(string folder, string file, string otherFolder, string otherFile)
    {
        static IEnumerable<string?> Both(string at) => ["Samples", "samples", "a.wav", "A.wav"];
        Assert.True(ProjectPath.AreTwoOnDisk(Full(folder, file), Full(otherFolder, otherFile), Both));
    }

    [Fact]
    public void The_disk_of_this_machine_is_asked_when_no_names_are_given()
    {
        string root = Directory.CreateTempSubdirectory("ample-two-").FullName;
        try
        {
            string lower = Path.Combine(root, "hit.wav"), upper = Path.Combine(root, "HIT.wav");
            File.WriteAllText(lower, "a");
            File.WriteAllText(upper, "b");
            // where the second write went to the same file the folder holds one, elsewhere two
            Assert.Equal(Directory.GetFiles(root).Length == 2, ProjectPath.AreTwoOnDisk(lower, upper));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
