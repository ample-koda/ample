using System.IO;

namespace Ample.Serendipity.Tests;

/// <summary>R2: the lasting permissions are opt-in, per project and per folder, and can be taken back.</summary>
public sealed class AssistantGrantsTests
{
    private static string Profile => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    [Fact]
    public void Folders_that_can_never_be_given()
    {
        string drive = Path.GetPathRoot(Profile)!;
        string[] refused =
        [
            "", "music", drive, Profile, Path.GetDirectoryName(Profile)!, Path.Combine(Profile, ".codex"), Path.Combine(Profile, ".ssh"),
            Path.Combine(Profile, "Music", "..", ".ssh"), Path.Combine(Profile, "Music", "x."), Path.Combine(Profile, "APPDAT~1"), Path.Combine(Profile, "Music") + ":stream",
            @"\\server\share\folder", Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData).ToUpperInvariant(),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        ];
        Assert.All(refused, folder => Assert.False(AssistantGrants.MayBeGranted(folder), folder));
        Assert.True(AssistantGrants.MayBeGranted(Path.Combine(Profile, "Music", "exports")));
    }

    [Fact]
    public void A_permission_counts_for_its_project_and_folder_until_it_is_taken_back()
    {
        List<AssistantGrant> kept = [];
        bool never = false;
        AssistantGrants grants = new(() => never, () => kept, kept.Add);
        string project = Path.Combine(Profile, "songs", "a"), folder = Path.Combine(Profile, "Music", "exports");

        Assert.False(grants.Allows(project, folder));   // opt-in: nothing at first
        grants.Grant(project, folder);
        Assert.True(grants.Allows(project, folder));
        Assert.True(grants.Allows(project, Path.Combine(folder, "stems")));
        Assert.False(grants.Allows(project, folder + "-other"));
        Assert.False(grants.Allows(project, Path.GetDirectoryName(folder)!));
        Assert.False(grants.Allows(Path.Combine(Profile, "songs", "b"), folder));

        never = true;
        Assert.False(grants.Allows(project, folder));
        never = false;
        kept.Clear();
        Assert.False(grants.Allows(project, folder));
    }

    [Fact]
    public void A_settings_file_cannot_bring_a_folder_that_may_not_be_given()
    {
        AssistantSettings settings = new()
        {
            WriteOutside = "always",
            Grants = [new() { Project = Profile, Folder = Profile }, new() { Project = Profile, Folder = Path.Combine(Profile, "Music") }],
        };
        settings.Normalize();
        Assert.Equal(AssistantSettings.OutsideAsk, settings.WriteOutside);
        Assert.Equal(Path.Combine(Profile, "Music"), Assert.Single(settings.Grants).Folder);
    }
}
